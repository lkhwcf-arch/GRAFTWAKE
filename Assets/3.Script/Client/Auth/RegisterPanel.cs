using System.Threading.Tasks;
using N3.Client.Lan;
using static N3.Client.UI.Panels;

namespace N3.Client.Auth
{
    /// <summary>
    /// 회원가입 프리팹 (Assets/2.Model/Prefabs/UI/RegisterPanel.prefab).
    /// 가입에 성공하면 이 패널을 끄고 LoginPanel만 다시 켠 뒤 가입한 아이디를 채웁니다.
    /// [로그인으로] 버튼은 가입하지 않고 LoginPanel로 돌아갑니다.
    /// </summary>
    public sealed class RegisterPanel : AuthPanelBase
    {
        protected override string SwitchButtonName => "BackToLoginButton";

        protected override void ApplyTexts()
        {
            SetPlaceholder(id, AuthText.Id);
            SetPlaceholder(password, AuthText.Password);
            SetLabel(submit, AuthText.Register);
            SetLabel(switchPanel, AuthText.ToLogin);
        }

        protected override async Task<AuthResult> Send()
        {
            var result = await AuthApi.RegisterAsync(id.text, password.text);
            return result.Offline && LanRooms.Enabled ? new AuthResult(false, AuthText.OfflineRegister, true) : result;
        }

        protected override void OnSuccess(AuthResult result)
        {
            var playerId = id.text.Trim();
            id.text = "";
            var login = Open<LoginPanel>();
            if (login != null) login.Prefill(playerId, result.Message);
        }

        protected override void OnSwitch() => Open<LoginPanel>();
    }
}
