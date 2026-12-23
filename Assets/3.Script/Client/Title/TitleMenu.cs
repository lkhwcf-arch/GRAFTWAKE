using N3.Client.Auth;
using N3.Client.Flow;
using N3.Client.Settings;
using N3.Client.UI;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace N3.Client.Title
{
    /// <summary>
    /// 타이틀 메뉴 (Assets/2.Model/Prefabs/UI/TitlePanel.prefab, Login 씬). 로그인에 성공하면 LoginPanel이 켭니다.
    /// [작전 시작] → Lobby 씬, [세팅] → 설정 창, [로그아웃] → LoginPanel. 튜토리얼 버튼(TutorialButton)은 기능이 정해지면 연결합니다.
    /// [세팅]: 배경·로고는 그대로 두고 메뉴 버튼만 숨긴 뒤 이 화면 Canvas 위에 설정 창을 띄웁니다. 창이 닫히면 메뉴를 다시 보이고 [세팅]을 선택합니다.
    /// 버튼에 마우스를 올리거나 선택하면 표시가 켜지는 것은 각 버튼의 ButtonHighlight(공용)가 합니다.
    /// </summary>
    public sealed class TitleMenu : UiPanel
    {
        Button _start, _tutorial, _setting, _logout;
        SettingsWindow _settings; // 열려 있는 설정 창 (닫히면 null)

        void Awake()
        {
            _start = Find<Button>("StartButton");
            _tutorial = Find<Button>("TutorialButton");
            _setting = Find<Button>("SettingButton");
            _logout = Find<Button>("LogoutButton");
            _start.onClick.AddListener(OnStart);
            _setting.onClick.AddListener(OnSetting);
            _logout.onClick.AddListener(OnLogout);
        }

        void OnDestroy()
        {
            if (_start != null) _start.onClick.RemoveListener(OnStart);
            if (_setting != null) _setting.onClick.RemoveListener(OnSetting);
            if (_logout != null) _logout.onClick.RemoveListener(OnLogout);
            if (_settings != null)
            {
                _settings.Closed -= OnSettingsClosed;
                Destroy(_settings.gameObject);
            }
        }

        // 로비 패널은 Lobby 씬에 있으므로 패널 전환이 아니라 씬을 옮깁니다.
        void OnStart() => SceneFlow.ToLobby();

        void OnSetting()
        {
            if (_settings != null) return;
            _settings = SettingsWindow.Open(transform);
            if (_settings == null) return;
            _settings.Closed += OnSettingsClosed;
            ShowMenu(false);
        }

        void OnSettingsClosed()
        {
            _settings = null;
            ShowMenu(true);
            if (EventSystem.current != null) EventSystem.current.SetSelectedGameObject(_setting.gameObject);
        }

        // 설정 창이 떠 있는 동안 뒤 메뉴를 누르지 못하게 숨깁니다
        void ShowMenu(bool shown)
        {
            foreach (var button in new[] { _start, _tutorial, _setting, _logout })
                if (button != null) button.gameObject.SetActive(shown);
        }

        // 아이디·토큰을 지운 뒤 로그인 화면으로 (지우지 않으면 다른 아이디로 들어가도 이전 계정 토큰이 남음)
        void OnLogout()
        {
            PlayerSession.SignOut();
            Open<LoginPanel>();
        }
    }
}
