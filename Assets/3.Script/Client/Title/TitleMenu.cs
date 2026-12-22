using N3.Client.Auth;
using N3.Client.Flow;
using N3.Client.UI;
using N3.Client.Settings;
using UnityEngine;
using UnityEngine.UI;

namespace N3.Client.Title
{
    /// <summary>
    /// 타이틀 메뉴 (Assets/2.Model/Prefabs/UI/TitlePanel.prefab, Login 씬). 로그인에 성공하면 LoginPanel이 켭니다.
    /// [작전 시작] → Lobby 씬, [로그아웃] → LoginPanel. 튜토리얼·설정 버튼(TutorialButton, SettingButton)은 기능이 정해지면 연결합니다.
    /// 버튼에 마우스를 올리거나 선택하면 표시가 켜지는 것은 각 버튼의 ButtonHighlight(공용)가 합니다.
    /// </summary>
    public sealed class TitleMenu : UiPanel
    {
        Button _start, _settings, _logout;
        SettingsPages _settingsPages;

        void Awake()
        {
            _start = Find<Button>("StartButton");
            _settings = Find<Button>("SettingButton");
            _logout = Find<Button>("LogoutButton");
            _start.onClick.AddListener(OnStart);
            _settings.onClick.AddListener(OnSettings);
            _logout.onClick.AddListener(OnLogout);

            _settingsPages = FindAnyObjectByType<SettingsPages>(FindObjectsInactive.Include);
            if (_settingsPages == null) Debug.LogError("[Title] 씬에 SettingsPanels(SettingsPages)가 없습니다.", this);
        }

        void OnDestroy()
        {
            if (_start != null) _start.onClick.RemoveListener(OnStart);
            if (_settings != null) _settings.onClick.RemoveListener(OnSettings);
            if (_logout != null) _logout.onClick.RemoveListener(OnLogout);
        }

        // 로비 패널은 Lobby 씬에 있으므로 패널 전환이 아니라 씬을 옮깁니다.
        void OnStart() => SceneFlow.ToLobby();

        // 아이디·토큰을 지운 뒤 로그인 화면으로 (지우지 않으면 다른 아이디로 들어가도 이전 계정 토큰이 남음)
        void OnLogout()
        {
            PlayerSession.SignOut();
            Open<LoginPanel>();
        }

        void OnSettings()
        {
            if (_settingsPages != null) _settingsPages.Open();
        }
    }
}
