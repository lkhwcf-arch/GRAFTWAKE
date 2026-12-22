using N3.Client.Localization;

namespace N3.Client.Network
{
    /// <summary>
    /// 메인 서버 호출 실패를 화면 문구로 바꿉니다. 로그인·회원가입(AuthText)과 방(RoomText)이 같이 씁니다.
    /// 화면마다 다른 문구(예: 방이 가득 참 409)는 각 화면 쪽이 먼저 고르고, 나머지 공통 실패만 여기로 넘깁니다.
    /// </summary>
    public static class NetworkText
    {
        public static string Of(MainServerException e) => Of(e.Kind, e.StatusCode);

        public static string Of(MainServerErrorKind kind, int statusCode)
        {
            switch (kind)
            {
                case MainServerErrorKind.Connection: return Texts.Get("network.connection_failed");
                case MainServerErrorKind.InvalidResponse: return Texts.Get("network.invalid_response");
            }
            if (statusCode == 401) return Texts.Get("network.unauthorized");
            if (statusCode == 429) return Texts.Get("network.too_many_requests");
            return Texts.Get("network.server_error", statusCode);
        }

        /// <summary>예상하지 못한 예외 (설정 오류 등). 원인은 로그로 남기고 화면에는 이 문구만 보여 줍니다.</summary>
        public static string Unexpected => Texts.Get("network.unexpected_error");
    }
}
