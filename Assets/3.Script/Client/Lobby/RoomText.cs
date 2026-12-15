using N3.Client.Localization;

namespace N3.Client.Lobby
{
    /// <summary>
    /// 로비·방 문구 키. 문구 자체는 Content/n3.v1.TextTable/&lt;언어&gt;.json 에 있습니다.
    /// 서버 오류는 "room.&lt;요청&gt;_error.&lt;HTTP 상태&gt;" 키로 찾고, 없으면 공통 서버 오류 문구를 씁니다.
    /// </summary>
    public static class RoomText
    {
        public static string Create => Texts.Get("lobby.create");
        public static string Empty => Texts.Get("lobby.empty");
        public static string TitlePlaceholder => Texts.Get("lobby.title_placeholder");
        public static string Title(string title, string hostId) => string.IsNullOrEmpty(title) ? Texts.Get("lobby.default_title", hostId) : title;
        public static string RoomHost(string hostId) => Texts.Get("lobby.room_host", hostId);
        public static string RoomCount(int members, int size) => Texts.Get("lobby.room_count", members, size);
        public static string RoomWaiting => Texts.Get("lobby.room_waiting");
        public static string Prev => Texts.Get("lobby.prev");
        public static string Next => Texts.Get("lobby.next");
        public static string Page(int page, int pages) => Texts.Get("lobby.page", page, pages);
        public static string RoomHeader(uint roomNo, string title) => Texts.Get("room.header", roomNo, title);
        public static string Ready => Texts.Get("room.ready");
        public static string Unready => Texts.Get("room.unready");
        public static string Start => Texts.Get("room.start");
        public static string Leave => Texts.Get("room.leave");
        public static string Host(string playerId) => Texts.Get("room.member_host", playerId);
        public static string Member(string playerId, bool ready) => Texts.Get(ready ? "room.member_ready" : "room.member_waiting", playerId);
        public static string EnteringBattle => Texts.Get("room.entering_battle");
        public static string BattleClosed(string reason) => Texts.Get("battle.closed", reason);

        public static string Error(RoomApiError error)
        {
            if (error == null) return "";
            if (error.IsConnectionFailure) return Texts.Get("network.connection_failed");
            if (error.Kind == RoomApiErrorKind.InvalidResponse || error.Kind == RoomApiErrorKind.Unexpected)
            {
                var kindKey = error.Kind == RoomApiErrorKind.InvalidResponse ? "network.invalid_response" : "network.unexpected_error";
                return Texts.Has(kindKey) ? Texts.Get(kindKey) : Texts.Get("network.server_error", error.StatusCode);
            }
            if (error.StatusCode == 401) return Texts.Get("network.unauthorized");
            if (error.StatusCode == 429) return Texts.Get("network.too_many_requests");
            var key = $"room.{error.Action}_error.{error.StatusCode}";
            return Texts.Has(key) ? Texts.Get(key) : Texts.Get("network.server_error", error.StatusCode);
        }
    }
}
