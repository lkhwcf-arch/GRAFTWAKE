using System.Threading.Tasks;
using UnityEngine.Events;
using UnityEngine;
using UnityEngine.UI;

namespace N3.Client.Auth
{
    /// <summary>
    /// 로그인 프리팹 (Assets/2.Model/Prefabs/UI/LoginPanel.prefab).
    /// [회원가입] 버튼을 누르면 이 패널을 끄고 RegisterPanel을 켭니다.
    /// 로그인 성공 시 onLoggedIn(아이디)을 부르니 다음 화면 전환은 여기에 연결하세요.
    /// </summary>
    public sealed class LoginPanel : AuthPanelBase
    {
        [SerializeField] InputField id;
        [SerializeField] InputField password;

        public UnityEvent<string> onLoggedIn = new UnityEvent<string>();

        protected override InputField[] Fields => new[] { id, password };

        protected internal override void ApplyTexts()
        {
            SetPlaceholder(id, AuthText.Id);
            SetPlaceholder(password, AuthText.Password);
            SetLabel(submit, AuthText.Login);
            SetLabel(switchPanel, AuthText.Register);
        }

        protected override Task<AuthResult> Send() => AuthApi.LoginAsync(id.text, password.text);

        protected override void OnSuccess(AuthResult result) => onLoggedIn.Invoke(PlayerSession.PlayerId);

        protected override void OnSwitch() => Open<RegisterPanel>();

        /// <summary>회원가입 직후: 가입한 아이디를 채우고 결과 문구를 보여 줍니다.</summary>
        public void Prefill(string playerId, string notice)
        {
            id.text = playerId;
            message.text = notice;
        }
    }
}
