using System.Threading.Tasks;
using N3.Client.Flow;
using UnityEngine.Events;
using static N3.Client.UI.Panels;

namespace N3.Client.Auth
{
    /// <summary>
    /// 로그인 프리팹 (Assets/2.Model/Prefabs/UI/LoginPanel.prefab).
    /// [회원가입] 버튼을 누르면 이 패널을 끄고 RegisterPanel을 켭니다.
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

        protected override Task<AuthResult> Send() => AuthApi.LoginAsync(id.text, password.text);

        protected override void OnSuccess(AuthResult result)
        {
            onLoggedIn.Invoke(PlayerSession.PlayerId);
            Show<Title.TitleMenu>(this);
            gameObject.SetActive(false);
        }

        protected override void OnSwitch() => Open<RegisterPanel>();

        /// <summary>회원가입 직후: 가입한 아이디를 채우고 결과 문구를 보여 줍니다.</summary>
        public void Prefill(string playerId, string notice)
        {
            id.text = playerId;
            message.text = notice;
        }
    }
}
