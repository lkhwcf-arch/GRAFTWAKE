using System.Threading.Tasks;
using N3.Client.Flow;
using N3.Client.Lan;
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
