using System;
using System.Threading.Tasks;
using N3.Client.Auth;
using N3.Client.Battle;
using N3.Client.Lobby;
using N3.Protocol.V1;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace N3.Client.Flow
{
    /// <summary>
    /// 클라이언트 화면 흐름: 로그인 → 로비 → (방 시작) 전투 서버 접속 → BattleStart(맵 확인) → 맵에 맞는 전투 씬 → (전투 종료·끊김) 로비.
    /// 전투 씬은 BattleStart로 맵을 받은 뒤 고릅니다 (접속 전에는 어떤 맵인지 모름). 재접속으로 BattleStart가 다시 와도 씬은 다시 불러오지 않습니다.
    /// 실패는 모두 "연결 닫기 → BattleClient.Closed → 로비"로 끝납니다 (맵 확인 실패는 BattleClient, 씬 로드 실패는 여기서 닫음).
    /// 씬 경로는 여기서만 관리합니다. 빌드에 넣을 씬 목록은 Content/n3.v1.BuildScenes/client.json.
    /// </summary>
    public static class SceneFlow
    {
        public const string LoginScene = "Assets/1.Scene/Login.unity";
        public const string LobbyScene = "Assets/1.Scene/Lobby.unity";
        /// <summary>맵에 씬 값이 아직 없을 때 쓰는 전투 씬 (1-1 맵의 sceneFile 이 정해지면 그 값을 씀)</summary>
        public const string DefaultBattleScene = "Assets/1.Scene/Stage1_Casting_Cathedral.unity";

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

        /// <summary>로비에 보여 줄 알림 (전투 종료 사유 등). 한 번 읽으면 비워집니다.</summary>
        public static string TakeNotice()
        {
            var notice = _notice;
            _notice = null;
            return notice;
        }

        public static async void ToLobby(string notice = null)
        {
            _notice = notice;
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
                if (End()) ToLobby(RoomText.BattleClosed(e.Message));
            }
        }

        // 확인을 통과한 BattleStart만 옵니다 (실패면 BattleClient가 연결을 닫음).
        static void OnBattleStarted(BattleStart start)
        {
            if (!_active || _loading || _sceneReady) return; // 재접속 BattleStart: BattleWorld가 표시를 다시 만듦
            LoadBattleScene(BattleSceneFor(BattleClient.LatestMap));
        }

        static async void LoadBattleScene(string path)
        {
            _loading = true;
            try
            {
                await Load(path);
            }
            catch (Exception e)
            {
                Debug.LogException(e);
                if (!_active) return;
                _failure = "전투 씬을 불러오지 못함: " + e.Message;
                BattleClient.Disconnect(); // Closed → 로비 (사유는 _failure)
                return;
            }
            finally
            {
                _loading = false;
            }
            if (!_active) return; // 불러오는 동안 연결이 닫힘: 로비로 가는 중
            Debug.Log($"[SceneFlow] 전투 씬 불러옴: {path} (맵 {BattleClient.LatestMap?.MapId})");
            _sceneReady = true;
            new GameObject("N3 BattleWorld").AddComponent<BattleWorld>(); // 켜질 때 마지막 스냅샷으로 표시를 만들고, 입력을 보냄
        }

        /// <summary>
        /// 맵에 맞는 전투 씬 경로 (MapId → 씬은 여기서만 정합니다).
        /// 맵의 씬 값(guideReview.mapMetadata.sceneFile, 예: Assets/1.Scene/Stage1_Casting_Cathedral.unity)이 있으면 그 값,
        /// 아직 비어 있으면 기본 씬. 값이 있는데 씬이 없으면 불러오기에 실패해 로비로 돌아갑니다 (다른 씬으로 대신하지 않음).
        /// </summary>
        static string BattleSceneFor(MapDefinition map)
        {
            var scene = map?.GuideReview?.MapMetadata?.SceneFile?.Value?.Trim();
            if (!string.IsNullOrEmpty(scene)) return scene;
            Debug.Log($"[SceneFlow] 맵 {map?.MapId}에 씬 값이 아직 없어 기본 전투 씬을 씁니다: {DefaultBattleScene}");
            return DefaultBattleScene;
        }

        static void OnBattleClosed(string reason)
        {
            var failure = _failure;
            if (End()) ToLobby(RoomText.BattleClosed(failure ?? reason));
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
        static async Task Load(string path)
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
