using System;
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
        /// <summary>메인 서버에 연결하지 못함</summary>
        public readonly bool Offline;

        public AuthResult(bool ok, string message, bool offline = false)
        {
            Ok = ok;
            Message = message;
            Offline = offline;
        }
    }

    /// <summary>
    /// 로그인한 플레이어 아이디 (화면 표시, 내 캐릭터 구분용).
    /// 서버에 신원을 알리는 것은 액세스 토큰(MainServerClient.AccessToken)이며, 아이디를 요청에 넣지 않습니다.
    /// </summary>
    public static class PlayerSession
    {
        public static string PlayerId { get; private set; }

        /// <summary>로그인 성공 시 (인자: 아이디)</summary>
        public static event Action<string> LoggedIn;

        internal static void SetLoggedIn(string playerId)
        {
            PlayerId = playerId;
            LoggedIn?.Invoke(playerId);
        }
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
            // 로그인은 빈칸만 확인하고 판단(없는 아이디·틀린 비밀번호)은 서버에 맡깁니다.
            // 가입 규칙으로 막으면 "없는 아이디" 대신 형식 오류가 나와 원인을 알 수 없게 됩니다.
            id = id.Trim();
            if (id.Length == 0) return new AuthResult(false, AuthText.EmptyId);
            if (password.Length == 0) return new AuthResult(false, AuthText.EmptyPassword);
            try
            {
                var res = await MainServerClient.PostAsync<LoginResponse>("auth/login", new LoginRequest { Id = id, Password = password });
                var ok = res.Error == LoginError.Unspecified;
                if (ok)
                {
                    MainServerClient.AccessToken = res.AccessToken;
                    PlayerSession.SetLoggedIn(id);
                }
                return new AuthResult(ok, AuthText.Of(res.Error));
            }
            catch (MainServerException e)
            {
                return new AuthResult(false, AuthText.Of(e), e.IsConnectionFailure);
            }
        }

        /// <summary>메인 서버 없이 아이디만 정합니다 (같은 공유기 방용). 계정을 확인하지 않고 토큰도 없습니다.</summary>
        public static AuthResult LoginOffline(string id)
        {
            id = id.Trim();
            if (!IdPattern.IsMatch(id)) return new AuthResult(false, AuthText.InvalidId, true);
            MainServerClient.AccessToken = null;
            PlayerSession.SetLoggedIn(id);
            return new AuthResult(true, AuthText.OfflineLogin, true);
        }

        public static async Task<AuthResult> RegisterAsync(string id, string password)
        {
            id = id.Trim();
            if (!IdPattern.IsMatch(id)) return new AuthResult(false, AuthText.InvalidId);
            if (!IsValidPassword(password)) return new AuthResult(false, AuthText.InvalidPassword);
            try
            {
                var res = await MainServerClient.PostAsync<RegisterResponse>("auth/register", new RegisterRequest { Id = id, Password = password });
                return new AuthResult(res.Error == RegisterError.Unspecified, AuthText.Of(res.Error));
            }
            catch (MainServerException e)
            {
                return new AuthResult(false, AuthText.Of(e), e.IsConnectionFailure);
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
