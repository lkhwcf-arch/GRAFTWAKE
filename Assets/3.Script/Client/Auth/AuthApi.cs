using System;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using N3.Client.Network;
using N3.Protocol.V1;
using UnityEngine;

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
    /// 서버에 신원을 알리는 것은 액세스 토큰(MainServerClient)이며, 아이디를 요청에 넣지 않습니다.
    /// 전역(static)인 이유: 로그인은 Login 씬에서, 쓰는 곳은 Lobby·전투 씬이라 씬을 넘어 남아야 합니다.
    /// 로그아웃(SignOut)과 Play 시작 때 비웁니다.
    /// </summary>
    public static class PlayerSession
    {
        public static string PlayerId { get; private set; }

        /// <summary>로그인 성공 시 (인자: 아이디)</summary>
        public static event Action<string> LoggedIn;

        // 에디터는 Play마다 스크립트를 다시 읽지 않으므로, 이전 Play의 아이디·구독자를 직접 버립니다.
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics()
        {
            PlayerId = null;
            LoggedIn = null;
        }

        internal static void SetLoggedIn(string playerId, string accessToken)
        {
            MainServerClient.SetAccessToken(accessToken);
            PlayerId = playerId;
            LoggedIn?.Invoke(playerId);
        }

        /// <summary>로그아웃: 아이디와 토큰을 지웁니다. 이후 요청은 토큰 없이 나가 서버가 401로 막습니다.</summary>
        public static void SignOut()
        {
            MainServerClient.SetAccessToken(null);
            PlayerId = null;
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
                if (ok) PlayerSession.SetLoggedIn(id, res.AccessToken);
                return new AuthResult(ok, AuthText.Of(res.Error));
            }
            catch (Exception e)
            {
                return Failure(e);
            }
        }

        /// <summary>메인 서버 없이 아이디만 정합니다 (같은 공유기 방용). 계정을 확인하지 않고 토큰도 없습니다.</summary>
        public static AuthResult LoginOffline(string id)
        {
            id = id.Trim();
            if (!IdPattern.IsMatch(id)) return new AuthResult(false, AuthText.InvalidId, true);
            PlayerSession.SetLoggedIn(id, null);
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
            catch (Exception e)
            {
                return Failure(e);
            }
        }

        // 전송 실패(MainServerException)는 문구로 바꾸고, 그 밖의 예외(설정 오류 등)도 화면이 멈추지 않게 실패로 돌려줍니다.
        static AuthResult Failure(Exception e)
        {
            if (e is MainServerException server) return new AuthResult(false, NetworkText.Of(server), server.IsConnectionFailure);
            Debug.LogException(e);
            return new AuthResult(false, NetworkText.Unexpected);
        }

        // 서버와 같이 글자 수(코드 포인트) 기준 8~64자
        static bool IsValidPassword(string password)
        {
            var length = new System.Globalization.StringInfo(password).LengthInTextElements;
            return length >= 8 && length <= 64;
        }
    }
}
