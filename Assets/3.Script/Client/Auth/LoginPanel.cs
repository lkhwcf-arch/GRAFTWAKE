using System.Threading.Tasks;
using N3.Client.Flow;
using N3.Client.Lan;
using UnityEngine.Events;
using UnityEngine.UI;
using static N3.Client.UI.Panels;

namespace N3.Client.Auth
{
    /// <summary>
    /// 로그인 프리팹 (Assets/2.Model/Prefabs/UI/LoginPanel.prefab).
    /// [회원가입] 버튼을 누르면 이 패널을 끄고 RegisterPanel을 켭니다. [게임 종료](QuitButton)는 게임을 끕니다.
    /// 두 글자 버튼은 마우스를 올리면 글자 밑줄이 켜집니다 (각 버튼의 ButtonHighlight, 입력칸 선택은 그대로 둠).
    /// 로그인에 성공하면 onLoggedIn(아이디)을 부른 뒤 같은 씬의 TitlePanel을 켭니다 (작전 시작 → 로비 씬).
    /// </summary>
    public sealed class LoginPanel : AuthPanelBase
    {
        public UnityEvent<string> onLoggedIn = new UnityEvent<string>();

        protected override string SwitchButtonName => "RegisterButton";

        protected override void ApplyTexts()
        {
            SetPlaceholder(id, AuthText.Id);
            SetPlaceholder(password, AuthText.Password);
            SetLabel(submit, AuthText.Login);
            SetLabel(switchPanel, AuthText.Register);
        }

        // [게임 종료] 버튼 (QuitButton). 로그인 화면에만 있습니다.
        Button _quit;

        protected override void OnAwake()
        {
            // 입력칸이 있는 화면의 글자 버튼 두 개: 마우스를 올려도 입력칸 선택을 뺏지 않고, 표시는 글자 밑줄
            switchPanel.GetComponent<UI.ButtonHighlight>().UseAsTextLink();
            _quit = Find<Button>("QuitButton");
            if (_quit == null) return;
            _quit.GetComponent<UI.ButtonHighlight>().UseAsTextLink();
            SetLabel(_quit, AuthText.Quit);
            _quit.onClick.AddListener(SceneFlow.QuitGame);
        }

        protected override void OnDestroy()
        {
            if (_quit != null) _quit.onClick.RemoveListener(SceneFlow.QuitGame);
            base.OnDestroy();
        }

        const int OfflineAfterMs = 3000;

        protected override async Task<AuthResult> Send()
        {
            var login = AuthApi.LoginAsync(id.text, password.text);
            if (!LanRooms.Enabled) return await login;
            // LAN 방은 서버가 필요 없으므로, 서버가 꺼져 있으면 아이디만으로 들어감 (늦게 성공해도 같은 아이디라 문제없음)
            var answered = await Task.WhenAny(login, Task.Delay(OfflineAfterMs)) == login;
            return answered && !login.Result.Offline ? login.Result : AuthApi.LoginOffline(id.text);
        }

        protected override void OnSuccess(AuthResult result)
        {
            onLoggedIn.Invoke(PlayerSession.PlayerId);
            // 오프라인 안내는 타이틀 → [작전 시작]으로 로비에 들어갈 때 보여 줌
            if (result.Offline) SceneFlow.SetNotice(result.Message);
            Open<Title.TitleMenu>();
        }

        protected override void OnSwitch() => Open<RegisterPanel>();

        /// <summary>회원가입 직후: 가입한 아이디를 채우고 안내 문구(비우면 지움)를 보여 줍니다. 비밀번호 칸으로 바로 넘어갑니다.</summary>
        public void Prefill(string playerId, string notice)
        {
            id.text = playerId;
            message.text = notice ?? "";
            password.ActivateInputField();
        }
    }
}
