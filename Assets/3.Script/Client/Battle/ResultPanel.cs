using N3.Client.Flow;
using N3.Client.UI;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.UI;
using UnityEngine.UI;

namespace N3.Client.Battle
{
    /// <summary>아트 ResultPanel 프리팹을 서버 기록으로 채웁니다. 없는 구조 통계는 —로 표시합니다.</summary>
    public sealed class ResultPanel : MonoBehaviour
    {
        Button _back;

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
            if (EventSystem.current == null)
                new GameObject("N3 Result EventSystem", typeof(EventSystem), typeof(InputSystemUIInputModule));
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
            return true;
        }

        internal void Display(BattleResult result)
        {
            if (!_back)
            {
                _back = Panels.Child<Button>(this, "ReturnButton");
                _back.onClick.AddListener(Return);
            }
            GetComponent<Canvas>().sortingOrder = 1000;
            Set("Progress", result.Cleared ? "현재 구역을 클리어했습니다." :
                string.IsNullOrEmpty(result.Reason) ? "팀이 전투에 실패했습니다." : result.Reason);
            Set("ClearTime", "플레이 시간 " + result.TimeText);
            Set("TotalKillCount", "팀 총 처치: " + result.TeamKills);
            Row("Host", result.Players.Length > 0 ? result.Players[0] : null);
            Row("Mate", result.Players.Length > 1 ? result.Players[1] : null);
        }

        void Row(string prefix, BattleResult.Player player)
        {
            Set(prefix + "Name", player?.Id ?? "—");
            Set(prefix + "KillCount", player?.Kills?.ToString() ?? "—");
            Set(prefix + "RescueCount", "동료 구조 —");
        }

        void Set(string name, string value) => Panels.Child<Text>(this, name).text = value;
        void Return() { Destroy(gameObject); SceneFlow.ToLobby(); }
        void OnDestroy() { if (_back) _back.onClick.RemoveListener(Return); }
    }
}
