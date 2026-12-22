using System.Threading.Tasks;
using N3.Client.Lan;
using static N3.Client.UI.Panels;

namespace N3.Client.Auth
{
    /// <summary>
    /// 회원가입 프리팹 (Assets/2.Model/Prefabs/UI/RegisterPanel.prefab).
    /// 결과는 공용 팝업(MessagePopup)으로 알립니다.
    /// - 성공: "회원가입에 성공하였습니다." → 확인하면 LoginPanel로 돌아가 가입한 아이디를 채웁니다.
    /// - 실패: "회원가입에 실패했습니다." + 이유 → 확인하면 이 화면에 남아 고쳐서 다시 보낼 수 있습니다.
    /// 팝업이 떠 있는 동안에는 가입 버튼·Enter를 막습니다 (AuthPanelBase.ShowPopup).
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
            ShowPopup(AuthText.RegisterDone, () =>
            {
                id.text = "";
                var login = Open<LoginPanel>();
                if (login != null) login.Prefill(playerId, "");
            });
        }

        // 입력 규칙 위반·아이디 중복·서버 연결 실패 모두 같은 팝업으로 알립니다. 확인하면 비밀번호 칸으로 돌아갑니다.
        protected override void OnFailure(AuthResult result) =>
            ShowPopup(AuthText.RegisterFailed(result.Message), () => password.ActivateInputField());

        protected override void OnSwitch() => Open<LoginPanel>();
    }
}
