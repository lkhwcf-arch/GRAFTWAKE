#if UNITY_EDITOR
using N3.Shared.Config;
using UnityEngine;

namespace N3.Client.Battle
{
    /// <summary>
    /// 에디터 전용 전투 접속 테스트 창. 빌드에는 들어가지 않습니다 (빌드에서는 로비의 방으로만 전투에 들어감).
    /// N3_Server에서 npm run dev:room 으로 시작된 방을 만들고, 출력된 room_id와 플레이어 ID(p1/p2)를 넣어 접속합니다.
    /// F1로 숨기기/보이기.
    /// 로그인 여부와 무관하게 숨긴 채 시작합니다. 사용자가 F1을 눌러야만 테스트 창과 연결 기능이 활성화됩니다.
    /// </summary>
    public sealed class BattleConnectTester : MonoBehaviour
    {
        string _roomId = "";
        string _playerId = "p1";
        bool _visible;
        string _address;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Create()
        {
            if (AppBuild.Info.NetworkProfile == NetworkProfiles.Cloud) return;
            var gameObject = new GameObject("N3 BattleConnectTester");
            DontDestroyOnLoad(gameObject);
            gameObject.AddComponent<BattleConnectTester>();
        }

        void Awake() => _visible = useGUILayout = false; // 닫혀 있는 동안 매 프레임 배치 단계 생략

        void LoadAddress()
        {
            try
            {
                var profile = NetworkProfiles.LoadActive();
                _address = $"{AppBuild.Info.NetworkProfile} · 메인 {profile.MainServerUrl} · 전투 {profile.BattleServerHost}:{profile.BattleServerPort}";
            }
            catch (System.Exception e)
            {
                _address = "접속 설정 오류: " + e.Message;
            }
        }

        void OnGUI()
        {
            if (Event.current.type == EventType.KeyDown && Event.current.keyCode == KeyCode.F1)
            {
                SetVisible(!_visible);
                Event.current.Use();
                return; // 켠 프레임에는 배치 단계가 없었음: 다음 프레임부터 그림
            }
            if (!_visible) return;

            GUILayout.BeginArea(new Rect(10, 10, 520, 260), "전투 접속 테스트 (임시, F1)", GUI.skin.window);
            GUILayout.Label(_address);
            GUILayout.BeginHorizontal();
            GUILayout.Label("room_id", GUILayout.Width(70));
            _roomId = GUILayout.TextField(_roomId.Trim());
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            GUILayout.Label("player_id", GUILayout.Width(70));
            _playerId = GUILayout.TextField(_playerId.Trim());
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            GUI.enabled = !BattleClient.IsActive && _roomId.Length > 0 && _playerId.Length > 0;
            if (GUILayout.Button("접속")) BattleClient.Connect(_roomId, _playerId);
            GUI.enabled = BattleClient.IsActive;
            if (GUILayout.Button("끊기")) BattleClient.Disconnect();
            GUI.enabled = true;
            GUILayout.EndHorizontal();
            GUILayout.Label("상태: " + BattleClient.Status);
            GUILayout.Label("서버 전투 진행: " + (BattleClient.IsBattleActive ? "예" : "아니오"));
            var start = BattleClient.LatestBattleStart;
            GUILayout.Label("BattleStart 참가자: " + (start == null ? "-" : string.Join(", ", start.PlayerIds) + (BattleClient.LatestMap == null ? " (맵 없음/확인 실패)" : $" (맵 {BattleClient.LatestMap.MapId}, 해시 확인)")));
            var end = BattleClient.LatestBattleEnd;
            GUILayout.Label("BattleEnd 승자: " + (end == null ? "-" : string.Join(", ", end.WinnerIds)));
            GUILayout.EndArea();
        }

        void SetVisible(bool visible)
        {
            _visible = useGUILayout = visible;
            if (_visible && string.IsNullOrEmpty(_address))
                LoadAddress();
            if (!_visible && BattleClient.IsActive)
                BattleClient.Disconnect();
        }
    }
}
#endif
