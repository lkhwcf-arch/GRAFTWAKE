using System;
using System.Threading.Tasks;
using N3.Client.Auth;
using N3.Client.Battle;
using N3.Client.Lobby;
using N3.Protocol.V1;
using N3.Shared.Maps;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace N3.Client.Flow
{
    /// <summary>
    /// 클라이언트 화면 흐름: 로그인 → 로비 → (방 시작) 전투 서버 접속 → BattleStart(맵 확인) → 맵에 맞는 전투 씬 → (전투 종료·끊김) 로비.
    /// 전투 씬은 BattleStart로 맵을 받은 뒤 고릅니다 (접속 전에는 어떤 맵인지 모름).
    /// 씬 준비는 실패하면 LoadRetrySeconds 동안 다시 시도하고, 결과(성공·실패)를 BattleClient.ReportReady로 서버에 알립니다.
    /// 서버는 두 사람 모두 성공해야 전투를 시작하고, 실패면 방을 닫아 BattleEnd → Closed → 로비로 끝납니다 (맵 데이터 오류는 BattleClient가 바로 실패를 알림).
    /// 씬 경로는 여기서만 관리합니다. 빌드에 넣을 씬 목록은 Content/n3.v1.BuildScenes/client.json.
    /// </summary>
    public static class SceneFlow
    {
        public const string LoginScene = "Assets/1.Scene/Login.unity";
        public const string LobbyScene = "Assets/1.Scene/Lobby.unity";
        /// <summary>맵에 씬 값이 아직 없을 때 쓰는 전투 씬. 전투 서버도 같은 값을 씁니다 (BattleScene)</summary>
        public const string DefaultBattleScene = BattleScene.Default;
        /// <summary>전투 씬 준비가 실패하면 이 시간 동안 다시 시도합니다</summary>
        const float LoadRetrySeconds = 5f;
        const int LoadRetryDelayMs = 1000;

        static string _notice;
        static bool _active;      // EnterBattle ~ Closed: 이번 전투 흐름이 살아 있음
        static bool _loading;     // 전투 씬을 불러오는 중
        static bool _sceneReady;  // 이번 전투에서 전투 씬과 BattleWorld를 만들었음
        static string _failure;   // 씬 로드 실패 사유. 연결 종료 사유 대신 로비에 보여 줌

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics()
        {
            _notice = null;
            _active = _loading = _sceneReady = false;
            _failure = null;
        }

        /// <summary>
        /// 창이 포커스를 잃어도(알트탭, 다른 창 클릭) 게임을 멈추지 않습니다. 멈추면 방 생존 신호(rooms/mine, 10초)와
        /// 전투 서버 연결(KCP)이 끊겨 방에서 나가지거나 전투에서 이탈 처리됩니다.
        /// Player Settings(runInBackground)도 켜 두었지만, 에디터가 설정 파일을 덮어써도 빌드에서 꺼지지 않도록 코드로도 켭니다.
        /// </summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void KeepRunningInBackground() => Application.runInBackground = true;

        /// <summary>게임을 끕니다. 에디터에서는 Play를 멈춥니다 (Application.Quit은 에디터에서 아무 일도 하지 않음).</summary>
        public static void QuitGame()
        {
#if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false;
#else
            Application.Quit();
#endif
        }

        /// <summary>로비에 보여 줄 알림 (전투 종료 사유 등). 한 번 읽으면 비워집니다.</summary>
        public static string TakeNotice()
        {
            var notice = _notice;
            _notice = null;
            return notice;
        }

        /// <summary>다음 로비 진입 때 보여 줄 알림을 미리 둡니다 (로그인 → 타이틀 → 로비).</summary>
        public static void SetNotice(string notice) => _notice = notice;

        public static async void ToLobby(string notice = null)
        {
            if (notice != null) _notice = notice; // 알림 없이 부르면 미리 둔 알림을 유지
            try
            {
                await Load(LobbyScene);
            }
            catch (Exception e)
            {
                Debug.LogException(e);
            }
        }

        /// <summary>
        /// room_id로 전투 서버에 접속합니다. 지금 화면(방 화면)에서 기다리다가 BattleStart를 받으면 맵에 맞는 전투 씬으로 넘어갑니다.
        /// 연결이 닫히면 로비로 돌아갑니다.
        /// </summary>
        public static void EnterBattle(string roomId)
        {
            if (_active) return;
            _active = true;
            _loading = _sceneReady = false;
            _failure = null;
            BattleClient.Closed -= OnBattleClosed;
            BattleClient.Closed += OnBattleClosed;
            BattleClient.BattleStarted -= OnBattleStarted;
            BattleClient.BattleStarted += OnBattleStarted;
            try
            {
                BattleClient.Connect(roomId, PlayerSession.PlayerId);
            }
            catch (Exception e)
            {
                Debug.LogException(e);
                // 접속 시작 중 Closed가 이미 왔으면 로비로 가는 중이므로 두 번 보내지 않습니다
                if (!End()) return;
                BattleSyncPopup.ShowFailure(e.Message);
                ToLobby(RoomText.BattleClosed(e.Message));
            }
        }

        // 확인을 통과한 BattleStart만 옵니다 (맵 데이터 오류면 BattleClient가 실패를 알림).
        static void OnBattleStarted(BattleStart start)
        {
            if (!_active || _loading) return;
            var nextStage = start.FirstRoom > 1; // 승강기로 다음 스테이지에 도착: 씬을 바꿔 다시 준비
            if (_sceneReady && !nextStage) return; // 전투 시작은 한 번만
            _sceneReady = false;
            LoadBattleScene(BattleSceneFor(BattleClient.LatestMap));
        }

        /// <summary>전투 씬과 BattleWorld를 준비합니다. 실패하면 LoadRetrySeconds 동안 다시 시도하고, 결과를 서버에 알립니다.</summary>
        static async void LoadBattleScene(string path)
        {
            _loading = true;
            var deadline = Time.realtimeSinceStartup + LoadRetrySeconds;
            string error = null;
            try
            {
                for (var attempt = 1; ; attempt++)
                {
                    try
                    {
                        await Load(path);
                        if (!_active) return; // 불러오는 동안 연결이 닫힘: 로비로 가는 중
                        var scene = SceneManager.GetActiveScene();
                        if (Stage.StageTwo.Is(scene)) Stage.StageTwo.Install(scene, BattleClient.LatestBattleStart.PlayerIds.IndexOf(PlayerSession.PlayerId) + 1);
                        var world = new GameObject("N3 BattleWorld").AddComponent<BattleWorld>(); // 켜질 때 마지막 스냅샷으로 표시를 만들고, 입력을 보냄
                        if (!world.Initialized) // 플레이어·카메라 등 필수 참조 누락: 준비 성공으로 알리지 않음
                        {
                            UnityEngine.Object.Destroy(world.gameObject);
                            throw new InvalidOperationException("전투 화면 초기화 실패 (플레이어·카메라 등 필수 참조, 로그 확인)");
                        }
                        error = null;
                        break;
                    }
                    catch (Exception e)
                    {
                        error = e.Message;
                        Debug.LogWarning($"[SceneFlow] 전투 씬 준비 실패 ({attempt}회): {path}, {e.Message}");
                    }
                    if (!_active) return;
                    if (Time.realtimeSinceStartup >= deadline) break; // 5초가 지날 때까지 다시 시도 (마지막 시도는 5초 시점)
                    await Task.Delay(LoadRetryDelayMs);
                    if (!_active) return;
                }
            }
            finally
            {
                _loading = false;
            }

            if (error != null)
            {
                Debug.LogError($"[SceneFlow] 전투 씬을 {LoadRetrySeconds}초 동안 준비하지 못했습니다: {path}, {error}");
                _failure = "전투 씬을 불러오지 못함: " + error;
                BattleClient.ReportReady(false, $"전투 씬 준비 실패 ({path}): {error}"); // 서버가 방을 닫음 → Closed → 로비 (사유는 _failure)
                return;
            }
            Debug.Log($"[SceneFlow] 전투 씬 불러옴: {path} (맵 {BattleClient.LatestMap?.MapId})");
            _sceneReady = true;
            BattleClient.ReportReady(true);
        }

        /// <summary>
        /// 맵에 맞는 전투 씬 경로 (MapId → 씬은 여기서만 정합니다).
        /// 맵의 씬 값(guideReview.mapMetadata.sceneFile, 예: Assets/1.Scene/Stage1_Casting_Cathedral.unity)이 있으면 그 값,
        /// 아직 비어 있으면 기본 씬. 값이 있는데 씬이 없으면 불러오기에 실패해 로비로 돌아갑니다 (다른 씬으로 대신하지 않음).
        /// </summary>
        static string BattleSceneFor(MapDefinition map)
        {
            var scene = BattleScene.FromMap(map);
            if (scene != null) return scene;
            Debug.Log($"[SceneFlow] 맵 {map?.MapId}에 씬 값이 아직 없어 기본 전투 씬을 씁니다: {DefaultBattleScene}");
            return DefaultBattleScene;
        }

        static void OnBattleClosed(string reason)
        {
            var failure = _failure;
            var result = _sceneReady ? BattleClient.FinalResult : null;
            if (!End()) return;
            if (result != null)
            {
                var world = UnityEngine.Object.FindAnyObjectByType<BattleWorld>();
                if (world) world.enabled = false;
                if (ResultPanel.Show(result)) return;
            }
            if (BattleClient.ClosedByFailure) BattleSyncPopup.ShowFailure(failure ?? reason);
            ToLobby(RoomText.BattleClosed(failure ?? reason));
        }

        /// <summary>이번 전투 흐름을 끝냅니다. 이미 끝났으면 false.</summary>
        static bool End()
        {
            BattleClient.Closed -= OnBattleClosed;
            BattleClient.BattleStarted -= OnBattleStarted;
            if (!_active) return false;
            _active = _sceneReady = false;
            _failure = null;
            return true;
        }

        // 에디터에서는 Build Profiles 씬 목록(git 제외)에 없어도 열리도록 경로로 불러옵니다.
        internal static async Task Load(string path)
        {
#if UNITY_EDITOR
            if (!System.IO.File.Exists(path))
                throw new InvalidOperationException($"씬이 없습니다: {path}. 저장소에서 씬 파일을 받았는지 확인하세요.");
            var op = UnityEditor.SceneManagement.EditorSceneManager.LoadSceneAsyncInPlayMode(path, new LoadSceneParameters(LoadSceneMode.Single));
#else
            var op = SceneManager.LoadSceneAsync(path);
#endif
            if (op == null) throw new InvalidOperationException("씬을 불러올 수 없습니다: " + path);
            while (!op.isDone) await Task.Yield();
        }
    }
}
