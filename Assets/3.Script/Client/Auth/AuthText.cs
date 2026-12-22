using System;
using N3.Client.Localization;
using N3.Client.Network;
using N3.Protocol.V1;

namespace N3.Client.Auth
{
    /// <summary>
    /// 로그인·회원가입 문구를 찾는 곳. 문구 자체는 Content/n3.v1.TextTable/&lt;언어&gt;.json 에 있고 여기는 키만 압니다.
    /// 서버 결과 코드 키는 "auth.login_result.&lt;enum 이름&gt;" 형식이라 서버에 코드가 추가되면 JSON에 문구만 넣으면 됩니다.
    /// </summary>
    public static class AuthText
    {
        public static string Id => Texts.Get("auth.id");
        public static string Password => Texts.Get("auth.password");
        public static string PasswordConfirm => Texts.Get("auth.password_confirm");
        public static string Login => Texts.Get("auth.login");
        public static string Register => Texts.Get("auth.register");
        public static string ToLogin => Texts.Get("auth.to_login");
        public static string Sending => Texts.Get("auth.sending");
        public static string EmptyId => Texts.Get("auth.empty_id");
        public static string EmptyPassword => Texts.Get("auth.empty_password");
        public static string InvalidId => Texts.Get("auth.invalid_id");
        public static string InvalidPassword => Texts.Get("auth.invalid_password");
        public static string OfflineLogin => Texts.Get("auth.offline_login");
        public static string OfflineRegister => Texts.Get("auth.offline_register");
        public static string PasswordMismatch => Texts.Get("auth.password_mismatch");
        public static string Quit => Texts.Get("auth.quit");
        public static string RegisterDone => Texts.Get("auth.register_done");
        /// <summary>회원가입 실패 팝업 문구 (첫 줄 "실패했습니다", 둘째 줄 이유)</summary>
        public static string RegisterFailed(string reason) => Texts.Get("auth.register_failed", reason);

        public static string Of(LoginError result) => Result("auth.login_result", result);
        public static string Of(RegisterError result) => Result("auth.register_result", result);

        // 문구표에 없는 결과 코드는 <prefix>.Unknown 문구에 코드를 넣어 보여 줍니다.
        static string Result(string prefix, Enum result)
        {
            var key = $"{prefix}.{result}";
            return Texts.Has(key) ? Texts.Get(key) : Texts.Get(prefix + ".Unknown", result);
        }
    }
}
