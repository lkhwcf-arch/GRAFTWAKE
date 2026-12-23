using N3.Client.Flow;
using N3.Client.Localization;
using N3.Client.UI;
using UnityEngine;
using UnityEngine.UI;

namespace N3.Client.Battle
{
    /// <summary>
    /// 결과 화면 (Assets/2.Model/Prefabs/UI/ResultPanel.prefab, BattleAssets.resultPanel). 서버 기록으로 글자만 채웁니다.
    /// 문구는 문구표 result.* 항목. 서버에 없는 구조 횟수는 —로 표시합니다.
    /// [돌아가기]를 누르면 화면을 지우고 로비로 갑니다.
    /// 수명: 전투 씬에 만들어 [돌아가기] 또는 씬 전환으로 지워집니다. 이 화면이 만든 EventSystem도 함께 지웁니다.
    /// </summary>
    public sealed class ResultPanel : UiPanel
    {
        const string Missing = "—";

        GameObject _eventSystem; // 전투 씬에는 EventSystem이 없어 이 화면이 만든 것

        /// <summary>전투 씬 위에 결과 화면을 띄웁니다. 프리팹이 연결되지 않았으면 false (호출한 쪽이 바로 로비로 감).</summary>
        public static bool Show(BattleResult result)
        {
            var prefab = BattleAssets.Get ? BattleAssets.Get.resultPanel : null;
            if (!prefab)
            {
                Debug.LogError("[Result] BattleAssets에 ResultPanel 프리팹이 연결되지 않았습니다.");
                return false;
            }
            var root = Instantiate(prefab);
            root.name = "ResultPanel";
            root.transform.localScale = Vector3.one;
            var panel = root.GetComponent<ResultPanel>() ?? root.AddComponent<ResultPanel>();
            panel.Display(result);
            panel._eventSystem = Panels.EnsureEventSystem();
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
            return true;
        }

        protected override void OnPrepare() => Bind("ReturnButton", Return);

        internal void Display(BattleResult result)
        {
            Prepare(); // 보통은 만들며 켜질 때 이미 준비됨 (아무것도 안 함)
            GetComponent<Canvas>().sortingOrder = 1000;
            Set("Progress", result.Cleared ? Texts.Get("result.cleared")
                : string.IsNullOrEmpty(result.Reason) ? Texts.Get("result.failed") : result.Reason);
            Set("ClearTime", Texts.Get("result.time", result.TimeText));
            Set("TotalKillCount", Texts.Get("result.team_kills", result.TeamKills));
            Row("Host", result.Players.Length > 0 ? result.Players[0] : null);
            Row("Mate", result.Players.Length > 1 ? result.Players[1] : null);
        }

        // 한 사람 줄: <prefix>Name, <prefix>KillCount, <prefix>RescueCount
        void Row(string prefix, BattleResult.Player player)
        {
            Set(prefix + "Name", player?.Id ?? Missing);
            Set(prefix + "KillCount", player?.Kills?.ToString() ?? Missing);
            Set(prefix + "RescueCount", Texts.Get("result.rescues", Missing));
        }

        void Set(string name, string value)
        {
            var text = Find<Text>(name);
            if (text != null) text.text = value;
        }

        void Return()
        {
            Destroy(gameObject);
            SceneFlow.ToLobby();
        }

        // 수명: 이 화면이 만든 EventSystem을 지웁니다 (버튼 연결은 UiPanel이 끊음)
        protected override void OnRelease()
        {
            if (_eventSystem != null) Destroy(_eventSystem);
            _eventSystem = null;
        }
    }
}
