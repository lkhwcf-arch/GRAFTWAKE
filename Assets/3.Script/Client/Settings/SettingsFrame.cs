using System;
using UnityEngine;
using UnityEngine.UI;
using N3.Client.UI;
using static N3.Client.UI.Panels;

namespace N3.Client.Settings
{
    public enum SettingsPage { Screen, Sound }

    /// <summary>설정 탭 공통 틀. 혼자 있어도(인게임 소리 탭) 동작하고, SettingsPages가 있으면 탭 전환 버튼을 켭니다.</summary>
    public sealed class SettingsFrame : MonoBehaviour
    {
        public event Action<SettingsPage> PageRequested;
        public event Action Closed;

        internal SettingsPage Page { get; private set; }
        internal bool HasSiblings { get; set; }    // SettingsPages가 설정. 없으면 탭 버튼을 숨김

        Toggle _toScreen, _toSound;

        void Awake()
        {
            Page = GetComponent<ISettingsPage>().Page; // Variant에 붙은 내용 컴포넌트가 알려 줌: 인스펙터 값 없음
            _toScreen = Child<Toggle>(this, "ToScreen");
            _toSound = Child<Toggle>(this, "ToSound");
            _toScreen.onValueChanged.AddListener(on => { if (on) PageRequested?.Invoke(SettingsPage.Screen); });
            _toSound.onValueChanged.AddListener(on => { if (on) PageRequested?.Invoke(SettingsPage.Sound); });
            Child<Button>(this, "ApplyChanges").onClick.AddListener(GameSettings.ApplyEdit);
            Child<Button>(this, "ClosePanelButton").onClick.AddListener(Close);
        }

        void OnEnable()
        {
            GameSettings.BeginEdit();
            InputBlock.Add(this);
            _toScreen.gameObject.SetActive(HasSiblings);
            _toSound.gameObject.SetActive(HasSiblings);
            _toScreen.SetIsOnWithoutNotify(Page == SettingsPage.Screen); // 자기 탭이 켜진 모양
            _toSound.SetIsOnWithoutNotify(Page == SettingsPage.Sound);
        }

        void OnDisable() => InputBlock.Remove(this);

        public void Close()
        {
            GameSettings.CancelEdit();
            gameObject.SetActive(false);
            Closed?.Invoke();
        }
    }
}
