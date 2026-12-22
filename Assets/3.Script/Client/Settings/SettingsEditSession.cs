using UnityEngine;

namespace N3.Client.Settings
{
    /// <summary>
    /// 설정창을 한 번 열고 닫는 동안의 편집. 열 때 값을 찍어 두고, 적용하면 저장, 취소하면 되돌립니다.
    /// 탭이 여러 개면 SettingsPages가 하나를 만들어 탭들이 함께 쓰고, 탭 하나만 쓰면(인게임) 그 탭이 직접 만듭니다.
    /// 세션은 만든 쪽 오브젝트와 함께 사라지므로, 씬이 바뀌어도 이전 편집이 남지 않습니다.
    /// </summary>
    public sealed class SettingsEditSession
    {
        string _snapshot;

        public bool IsEditing => _snapshot != null;

        /// <summary>편집 시작. 이미 편집 중이면(탭 전환) 처음 연 시점을 기준으로 유지</summary>
        public void Begin() => _snapshot ??= JsonUtility.ToJson(GameSettings.Current);

        /// <summary>저장하고, 지금 값을 새 기준으로</summary>
        public void Apply()
        {
            GameSettings.Save();
            _snapshot = JsonUtility.ToJson(GameSettings.Current);
        }

        /// <summary>적용하지 않은 변경을 되돌리고 편집 종료. 편집 중이 아니면 아무것도 하지 않음</summary>
        public void Cancel()
        {
            if (_snapshot == null) return;
            JsonUtility.FromJsonOverwrite(_snapshot, GameSettings.Current);
            _snapshot = null;
            GameSettings.NotifyChanged();
        }
    }
}
