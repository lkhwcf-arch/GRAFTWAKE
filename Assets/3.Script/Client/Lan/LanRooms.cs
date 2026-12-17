using System;
using System.Linq;
using System.Threading.Tasks;
using N3.Client.Auth;
using N3.Client.Lobby;
using N3.Protocol.V1;
using N3.Shared.Config;

namespace N3.Client.Lan
{
    /// <summary>
    /// 로비·방 화면이 쓰는 LAN 방. 메인 서버의 방 API(RoomApi)와 같은 모양으로 답해 화면 코드는 그대로 씁니다.
    /// 방 상태는 방을 만든 PC(LanSession)가 가지고, 들어온 PC 는 받은 상태를 보여 줍니다.
    /// </summary>
    public sealed class LanRooms : IRoomGateway
    {
        const int MaxText = 20; // 로비 제목·아이디 최대 길이와 같게
        const float JoinTimeoutSeconds = 5f;

        /// <summary>
        /// 로비의 방을 메인 서버 대신 LAN 으로 만듭니다. 기본은 메인 서버 방 → 전투 서버(7777).
        /// LAN 은 고른 때만: 빌드는 실행 인자 "-lan"(host / 방의 IP / lobby), 에디터는 메뉴 N3 > 에디터 접속 > LAN 방. cloud 빌드는 항상 끔.
        /// </summary>
        public static bool Enabled => Chosen(AppBuild.Info.NetworkProfile, Environment.GetCommandLineArgs(), EditorLan);

        internal static bool Chosen(string networkProfile, string[] args, bool editorLan) =>
            networkProfile != NetworkProfiles.Cloud && (editorLan || Array.IndexOf(args, "-lan") >= 0);

#if UNITY_EDITOR
        const string EditorLanKey = "N3.EditorLan"; // 작업자 PC마다 따로 저장 (EditorPrefs)
        const string EditorLanMenu = "N3/에디터 접속/LAN 방 (같은 공유기, 서버 없이)";
        static bool EditorLan => UnityEditor.EditorPrefs.GetBool(EditorLanKey, false);

        [UnityEditor.MenuItem(EditorLanMenu, false, 40)]
        static void ToggleEditorLan() => UnityEditor.EditorPrefs.SetBool(EditorLanKey, !EditorLan);

        [UnityEditor.MenuItem(EditorLanMenu, true)]
        static bool ShowEditorLan()
        {
            UnityEditor.Menu.SetChecked(EditorLanMenu, EditorLan);
            return !UnityEditor.EditorApplication.isPlaying;
        }
#else
        const bool EditorLan = false;
#endif

        public static Task<RoomResult<RoomList>> List()
        {
            var list = new RoomList();
            foreach (var found in LanSession.FindRooms().Where(r => r.Open).OrderBy(r => r.Room.No))
                list.Rooms.Add(ToRoom(found.Room, null, found.Id.ToString()));
            return Task.FromResult(new RoomResult<RoomList>(list, null, 200));
        }

        public static Task<RoomResult<Room>> Create(string title)
        {
            if (LanSession.IsActive) return Fail("create", 400);
            return LanSession.Host(Clean(title), MyName()) ? Current("create") : Fail("create", 409);
        }

        public static async Task<RoomResult<Room>> Join(string roomId)
        {
            if (LanSession.IsActive) return await Fail("join", 400);
            var found = LanSession.FindRooms().FirstOrDefault(r => r.Id.ToString() == roomId);
            if (found.Address == null) return await Fail("join", 404);
            LanSession.Join(found.Address, found.Port, MyName());
            var deadline = UnityEngine.Time.realtimeSinceStartup + JoinTimeoutSeconds;
            while (LanSession.IsActive && !LanSession.Joined && UnityEngine.Time.realtimeSinceStartup < deadline) await Task.Yield();
            if (LanSession.IsActive && LanSession.Joined) return await Current("join");
            LanSession.Leave();
            return await Fail("join", 404);
        }

        public Task<RoomResult<Room>> Mine() => Current("mine");

        public Task<RoomResult<Room>> SetReady(bool ready)
        {
            LanSession.SetReady(ready);
            return Current("ready");
        }

        public Task<RoomResult<Room>> Start() => LanSession.StartBattle() ? Current("start") : Fail("start", 409);

        public Task<RoomResult<bool>> Leave()
        {
            LanSession.Leave();
            return Task.FromResult(new RoomResult<bool>(true, null, 200));
        }

        static Task<RoomResult<Room>> Current(string action) => LanSession.IsActive
            ? Task.FromResult(new RoomResult<Room>(ToRoom(LanSession.Room, MyName(), "lan", LanSession.IsHost), null, 200))
            : Fail(action, 404);

        static Task<RoomResult<Room>> Fail(string action, int status) =>
            Task.FromResult(new RoomResult<Room>(null, new RoomApiError(action, status, false), status));

        /// <summary>me 는 이 PC 의 아이디. 두 사람이 같은 아이디를 쓰면 화면이 나를 구분하지 못하므로 상대 이름에 표시를 붙입니다.</summary>
        internal static Room ToRoom(LanRoom state, string me, string roomId, bool isHost = false)
        {
            var host = state.Host ?? "";
            var guest = state.Guest ?? "";
            if (me != null && host == guest)
            {
                if (isHost) guest += " (2P)";
                else host += " (1P)";
            }
            var room = new Room
            {
                RoomId = roomId, RoomNo = state.No, Title = state.Title ?? "", HostId = host,
                State = state.Started ? RoomState.Started : RoomState.Waiting, CanStart = state.CanStart,
            };
            room.Members.Add(new RoomMember { PlayerId = host, Ready = true });
            if (!string.IsNullOrEmpty(state.Guest)) room.Members.Add(new RoomMember { PlayerId = guest, Ready = state.GuestReady });
            return room;
        }

        // 로비 씬을 바로 실행하면 로그인한 아이디가 없음
        static string MyName()
        {
            if (string.IsNullOrEmpty(PlayerSession.PlayerId)) PlayerSession.SetLoggedIn("player");
            return PlayerSession.PlayerId;
        }

        internal static string Clean(string text)
        {
            text = (text ?? "").Trim();
            return text.Length > MaxText ? text.Substring(0, MaxText) : text;
        }
    }
}
