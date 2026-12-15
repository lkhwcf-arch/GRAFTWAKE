using System.Linq;
using N3.Protocol.V1;

namespace N3.Client.Lobby
{
    /// <summary>UI가 서버 Protobuf 구조에 의존하지 않도록 변환한 방 상태.</summary>
    public sealed class RoomSnapshot
    {
        public string RoomId { get; }
        public uint RoomNo { get; }
        public string Title { get; }
        public string HostId { get; }
        public RoomMemberSnapshot Host { get; }
        public RoomMemberSnapshot Mate { get; }
        public RoomState State { get; }
        public bool CanStart { get; }
        public bool IsLocalHost { get; }
        public bool IsLocalReady { get; }
        public bool HasMate => Mate != null;

        RoomSnapshot(Room room, string localPlayerId)
        {
            RoomId = room.RoomId;
            RoomNo = room.RoomNo;
            Title = room.Title;
            HostId = room.HostId;
            Host = ToMember(room.Members.FirstOrDefault(m => m.PlayerId == room.HostId));
            Mate = ToMember(room.Members.FirstOrDefault(m => m.PlayerId != room.HostId));
            State = room.State;
            CanStart = room.CanStart;
            IsLocalHost = room.HostId == localPlayerId;
            IsLocalReady = room.Members.Any(m => m.PlayerId == localPlayerId && m.Ready);
        }

        public static RoomSnapshot From(Room room, string localPlayerId)
        {
            return room == null ? null : new RoomSnapshot(room, localPlayerId ?? "");
        }

        static RoomMemberSnapshot ToMember(RoomMember member)
        {
            return member == null ? null : new RoomMemberSnapshot(member.PlayerId, member.Ready);
        }
    }

    public sealed class RoomMemberSnapshot
    {
        public string PlayerId { get; }
        public bool Ready { get; }

        public RoomMemberSnapshot(string playerId, bool ready)
        {
            PlayerId = playerId;
            Ready = ready;
        }
    }
}
