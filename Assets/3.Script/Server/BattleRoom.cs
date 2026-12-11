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

        /// <summary>메인 서버가 보낸 원본 (확인을 마친 것). 방 번호 RoomNo, 시드 Seed, 맵 바이트 MapData·MapSha256</summary>
        public readonly BattleSetup Setup;
        /// <summary>이번 판의 맵 (Setup.MapData를 읽은 것). 전투 담당은 이 데이터로 맵 구성·웨이브 진행을 합니다</summary>
        public readonly MapDefinition Map;
        /// <summary>이번 판의 난수. Setup.Seed로 시작하므로 같은 시드면 같은 순서로 나옵니다 (스폰 종류 뽑기 등은 이것만 쓰세요)</summary>
        public readonly System.Random Random;
        public readonly Scene Scene;
        public readonly Dictionary<string, PlayerSlot> Players;
        public BattleRoomState State = BattleRoomState.WaitingPlayers;

        public BattleRoom(BattleSetup setup, MapDefinition map, Scene scene)
        {
            Setup = setup;
            Map = map;
            Random = new System.Random(unchecked((int)setup.Seed));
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

        public uint RoomNo => Setup.RoomNo;

        /// <summary>아직 아무도 들어오지 않았는지 (메인 서버가 다시 보낸 전투 정보로 바꿔도 되는지)</summary>
        public bool NobodyJoined => State == BattleRoomState.WaitingPlayers && Players.Values.All(slot => !slot.EverConnected);

        public bool AllConnected => Players.Values.All(slot => slot.Connected);

        public bool AllLeft => Players.Values.All(slot => slot.Left);

        public IEnumerable<NetworkConnectionToClient> Connections =>
            Players.Values.Where(slot => slot.Connected).Select(slot => slot.Connection);

        /// <summary>클라이언트에 보낼 전투 시작 정보. 맵은 메인 서버가 보낸 바이트·해시 그대로 (클라이언트가 해시로 확인)</summary>
        public BattleStart CreateBattleStart()
        {
            var start = new BattleStart { MapData = Setup.MapData, MapSha256 = Setup.MapSha256, RoomNo = Setup.RoomNo };
            start.PlayerIds.AddRange(Setup.PlayerIds);
            return start;
        }
    }
}
