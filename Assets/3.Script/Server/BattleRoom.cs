using System.Collections.Generic;
using System.Linq;
using Mirror;
using N3.Protocol.V1;
using UnityEngine.SceneManagement;

namespace N3.Server
{
    public enum BattleRoomState { WaitingPlayers, InBattle, Finished }

    /// <summary>방 하나의 전투 상태. 방마다 씬(물리 포함)을 따로 가지며 방 사이에 상태를 공유하지 않습니다. 설계 3.3</summary>
    public sealed class BattleRoom
    {
        public sealed class PlayerSlot
        {
            public readonly string PlayerId;
            public NetworkConnectionToClient Connection;
            public bool EverConnected;
            public int Reconnects;
            public float DisconnectedAt;
            public bool Left;
            /// <summary>서버가 계산한 위치 (전투 구역 기준점 기준). 클라이언트는 입력만 보냄</summary>
            public UnityEngine.Vector3 Position;
            /// <summary>마지막으로 받은 이동 입력 (길이 1 이하). 끊기면 0</summary>
            public UnityEngine.Vector2 Move;

            public PlayerSlot(string playerId) => PlayerId = playerId;

            public bool Connected => Connection != null;
        }

        /// <summary>한 방의 인원 (2인 플레이 확정). 메인 서버 명단이 정확히 이 인원이어야 방을 만듭니다.</summary>
        public const int Capacity = 2;

        /// <summary>메인 서버 명단이 2인 방으로 쓸 수 있는지: 정확히 Capacity명, 빈 아이디·중복 없음</summary>
        public static bool IsValidRoster(BattleSetup setup) =>
            setup.PlayerIds.Count == Capacity
            && setup.PlayerIds.All(id => !string.IsNullOrEmpty(id))
            && setup.PlayerIds.Distinct().Count() == Capacity;

        public readonly BattleSetup Setup;
        public readonly Scene Scene;
        public readonly Dictionary<string, PlayerSlot> Players;
        public BattleRoomState State = BattleRoomState.WaitingPlayers;

        public BattleRoom(BattleSetup setup, Scene scene)
        {
            Setup = setup;
            Scene = scene;
            Players = setup.PlayerIds.ToDictionary(id => id, id => new PlayerSlot(id));
            // 임시 스폰: 기준점에서 X축으로 2m 간격 (스테이지 데이터 확정 전)
            var index = 0;
            foreach (var slot in Players.Values) slot.Position = new UnityEngine.Vector3((index++ - (Players.Count - 1) / 2f) * 2f, 0f, 0f);
        }

        public uint Tick;

        /// <summary>입력대로 위치를 옮깁니다 (충돌 없음: 서버에 스테이지 지형이 아직 없음).</summary>
        public void Simulate(float deltaSeconds, float moveSpeed)
        {
            foreach (var slot in Players.Values)
            {
                if (!slot.Connected) slot.Move = UnityEngine.Vector2.zero;
                slot.Position += new UnityEngine.Vector3(slot.Move.x, 0f, slot.Move.y) * (moveSpeed * deltaSeconds);
            }
        }

        public BattleSnapshot CreateSnapshot()
        {
            var snapshot = new BattleSnapshot { Tick = ++Tick };
            foreach (var slot in Players.Values)
            {
                snapshot.Players.Add(new PlayerState
                {
                    PlayerId = slot.PlayerId,
                    Position = new Vec3 { X = slot.Position.x, Y = slot.Position.y, Z = slot.Position.z },
                });
            }
            return snapshot;
        }

        public string RoomId => Setup.RoomId;

        public bool AllConnected => Players.Values.All(slot => slot.Connected);

        public bool AllLeft => Players.Values.All(slot => slot.Left);

        public IEnumerable<NetworkConnectionToClient> Connections =>
            Players.Values.Where(slot => slot.Connected).Select(slot => slot.Connection);

        /// <summary>클라이언트에 보낼 전투 시작 정보. 맵은 전투 서버가 보내도 되는 부분만 담습니다 (규칙 2).</summary>
        public BattleStart CreateBattleStart()
        {
            var start = new BattleStart { Map = Setup.Map?.Clone() ?? new MapInfo() };
            start.PlayerIds.AddRange(Setup.PlayerIds);
            return start;
        }
    }
}
