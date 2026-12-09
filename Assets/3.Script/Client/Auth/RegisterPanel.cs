using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.UI;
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
        [SerializeField] InputField id;
        [SerializeField] InputField password;

        protected override InputField[] Fields => new[] { id, password };

        protected override void Awake()
        {
            base.Awake();

            // 이전 프리팹에 남아 있는 확인 입력은 새 회원가입 계약(id + password)과 맞지 않으므로
            // 씬을 다시 만들지 않아도 런타임에서 제거합니다.
            var legacyConfirmation = transform.Find("Window/PasswordConfirm");
            if (legacyConfirmation != null)
                legacyConfirmation.gameObject.SetActive(false);
        }

        protected internal override void ApplyTexts()
        {
            SetPlaceholder(id, AuthText.Id);
            SetPlaceholder(password, AuthText.Password);
            SetLabel(submit, AuthText.Register);
            SetLabel(switchPanel, AuthText.ToLogin);
        }

        protected override Task<AuthResult> Send() => AuthApi.RegisterAsync(id.text, password.text);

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
