using System;
using System.Threading.Tasks;
using N3.Client.Auth;
using N3.Client.Battle;
using N3.Client.Lobby;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace N3.Client.Flow
{
    /// <summary>
    /// 클라이언트 화면 흐름: 로그인 → 로비 → (방 시작) 전투 씬 + 전투 서버 접속 → (전투 종료·끊김) 로비.
    /// 씬 경로는 여기서만 관리합니다. 빌드에 넣을 씬 목록은 Content/n3.v1.BuildScenes/client.json.
    /// </summary>
    public static class SceneFlow
    {
        public const string LoginScene = "Assets/1.Scene/Login.unity";
        public const string LobbyScene = "Assets/1.Scene/Lobby.unity";
        public const string BattleScene = "Assets/1.Scene/Stage1_Casting_Cathedral.unity";

        static string _notice;
        static bool _entering;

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

        /// <summary>전투 씬을 불러온 뒤 room_id로 전투 서버에 접속합니다. 연결이 닫히면 로비로 돌아갑니다.</summary>
        public static async void EnterBattle(string roomId)
        {
            if (_entering) return;
            _entering = true;
            try
            {
                await Load(BattleScene);
                new GameObject("N3 BattleWorld").AddComponent<BattleWorld>(); // 서버 스냅샷으로 플레이어 표시, 입력 전송
                BattleClient.Closed -= OnBattleClosed;
                BattleClient.Closed += OnBattleClosed;
                BattleClient.Connect(roomId, PlayerSession.PlayerId);
            }
            catch (Exception e)
            {
                Debug.LogException(e);
                BattleClient.Closed -= OnBattleClosed;
                ToLobby(RoomText.BattleClosed(e.Message));
            }
            finally
            {
                _entering = false;
            }
        }

        static void OnBattleClosed(string reason)
        {
            BattleClient.Closed -= OnBattleClosed;
            ToLobby(RoomText.BattleClosed(reason));
        }

        // 에디터에서는 Build Profiles 씬 목록(git 제외)에 없어도 열리도록 경로로 불러옵니다.
        static async Task Load(string path)
        {
#if UNITY_EDITOR
            if (!System.IO.File.Exists(path))
                throw new InvalidOperationException($"씬이 없습니다: {path}. N3 > UI 메뉴에서 씬 생성을 먼저 실행하세요.");
            var op = UnityEditor.SceneManagement.EditorSceneManager.LoadSceneAsyncInPlayMode(path, new LoadSceneParameters(LoadSceneMode.Single));
#else
            var op = SceneManager.LoadSceneAsync(path);
#endif
            if (op == null) throw new InvalidOperationException("씬을 불러올 수 없습니다: " + path);
            while (!op.isDone) await Task.Yield();
        }
    }
}
