using System.Text.RegularExpressions;
using System.Threading.Tasks;
using N3.Client.Network;
using N3.Protocol.V1;

namespace N3.Client.Auth
{
    /// <summary>요청 결과. Message는 화면에 그대로 보여 줄 문구입니다 (AuthText).</summary>
    public readonly struct AuthResult
    {
        public readonly bool Ok;
        public readonly string Message;

        public AuthResult(bool ok, string message)
        {
            Ok = ok;
            Message = message;
        }
    }

    /// <summary>로그인한 플레이어 아이디. 토큰이 생기기 전까지 방·초대·전투 서버 입장에 player_id로 씁니다.</summary>
    public static class PlayerSession
    {
        public static string PlayerId { get; internal set; }
    }

    /// <summary>
    /// 회원가입·로그인 (N3_Server proto/n3/v1/auth.proto). 입력 검사 → 요청 → 결과 문구 변환까지 여기서 끝냅니다.
    /// 입력 규칙은 서버(src/session/users.ts)와 같고, 최종 판단은 서버가 합니다.
    /// </summary>
    public static class AuthApi
    {
        static readonly Regex IdPattern = new Regex("^[A-Za-z0-9_]{4,20}$");

        public static async Task<AuthResult> LoginAsync(string id, string password)
        {
            id = id.Trim();
            if (!IdPattern.IsMatch(id)) return new AuthResult(false, AuthText.InvalidId);
            if (!IsValidPassword(password)) return new AuthResult(false, AuthText.InvalidPassword);
            try
            {
                var res = await MainServerClient.PostAsync<LoginResponse>("auth/login", new LoginRequest { Id = id, Password = password });
                var ok = res.Error == LoginError.Unspecified;
                if (ok) PlayerSession.PlayerId = id;
                return new AuthResult(ok, AuthText.Of(res.Error));
            }
            catch (MainServerException e)
            {
                return new AuthResult(false, AuthText.Of(e));
            }
        }

        public static async Task<AuthResult> RegisterAsync(string id, string password, string passwordConfirm)
        {
            id = id.Trim();
            if (!IdPattern.IsMatch(id)) return new AuthResult(false, AuthText.InvalidId);
            if (!IsValidPassword(password)) return new AuthResult(false, AuthText.InvalidPassword);
            if (password != passwordConfirm) return new AuthResult(false, AuthText.PasswordMismatch);
            try
            {
                var res = await MainServerClient.PostAsync<RegisterResponse>("auth/register", new RegisterRequest { Id = id, Password = password });
                return new AuthResult(res.Error == RegisterError.Unspecified, AuthText.Of(res.Error));
            }
            catch (MainServerException e)
            {
                return new AuthResult(false, AuthText.Of(e));
            }
        }

        // 서버와 같이 글자 수(코드 포인트) 기준 8~64자
        static bool IsValidPassword(string password)
        {
            var length = new System.Globalization.StringInfo(password).LengthInTextElements;
            return length >= 8 && length <= 64;
        }
    }
}
