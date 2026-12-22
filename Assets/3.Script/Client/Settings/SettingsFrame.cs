using System;
using UnityEngine;
using UnityEngine.UI;
using N3.Client.UI;

namespace N3.Client.Settings
{
    /// <summary>
    /// 설정 탭 공통 틀. 혼자 있어도(인게임 소리 탭) 동작하고, SettingsPages가 있으면 탭 전환 버튼을 켭니다.
    /// 혼자일 때는 편집 세션을 직접 만들고, 꺼지면(X, ESC로 끄기, 씬 전환) 적용하지 않은 값을 되돌립니다.
    /// </summary>
    public sealed class SettingsFrame : UiPanel
    {
        public event Action<SettingsPage> PageRequested;
        public event Action Closed;

        public SettingsPage Page { get; private set; }

        SettingsEditSession _session;
        bool _ownsSession = true; // SettingsPages가 공유 세션을 넣으면 false
        bool _hasSiblings;
        Toggle _toScreen, _toSound;
        Button _apply, _close;

        /// <summary>SettingsPages가 탭들이 함께 쓸 세션을 넣음. 탭 전환으로 꺼져도 취소하지 않음</summary>
        internal void JoinPages(SettingsEditSession shared)
        {
            _session = shared;
            _ownsSession = false;
            _hasSiblings = true;
        }

        void Awake()
        {
            _session ??= new SettingsEditSession();
            Page = GetComponent<ISettingsPage>().Page;

            _toScreen = Find<Toggle>("ToScreen");
            _toSound = Find<Toggle>("ToSound");
            _apply = Find<Button>("ApplyChanges");
            _close = Find<Button>("ClosePanelButton");

            _toScreen.onValueChanged.AddListener(OnToScreen);
            _toSound.onValueChanged.AddListener(OnToSound);
            _apply.onClick.AddListener(OnApply);
            _close.onClick.AddListener(Close);
        }

        void OnDestroy()
        {
            if (_toScreen != null) _toScreen.onValueChanged.RemoveListener(OnToScreen);
            if (_toSound != null) _toSound.onValueChanged.RemoveListener(OnToSound);
            if (_apply != null) _apply.onClick.RemoveListener(OnApply);
            if (_close != null) _close.onClick.RemoveListener(Close);
        }

        void OnEnable()
        {
            _session.Begin();
            InputBlock.Add(this);

            _toScreen.gameObject.SetActive(_hasSiblings);
            _toSound.gameObject.SetActive(_hasSiblings);
            // 자기 탭 버튼만 켜진 모양. WithoutNotify: 탭 전환 요청이 다시 나가지 않게
            _toScreen.SetIsOnWithoutNotify(Page == SettingsPage.Screen);
            _toSound.SetIsOnWithoutNotify(Page == SettingsPage.Sound);
        }

        void OnDisable()
        {
            InputBlock.Remove(this);
            if (_ownsSession) _session.Cancel(); // 혼자일 때는 꺼지는 것이 곧 닫힘
        }

        public void Close()
        {
            _session.Cancel();
            gameObject.SetActive(false);
            Closed?.Invoke();
        }

        void OnToScreen(bool on) { if (on) PageRequested?.Invoke(SettingsPage.Screen); }
        void OnToSound(bool on) { if (on) PageRequested?.Invoke(SettingsPage.Sound); }
        void OnApply() => _session.Apply();
    }
}
