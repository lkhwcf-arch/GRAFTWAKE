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

            public PlayerSlot(string playerId) => PlayerId = playerId;

            public bool Connected => Connection != null;
        }

        public readonly BattleSetup Setup;
        public readonly Scene Scene;
        public readonly Dictionary<string, PlayerSlot> Players;
        public BattleRoomState State = BattleRoomState.WaitingPlayers;

        public BattleRoom(BattleSetup setup, Scene scene)
        {
            Setup = setup;
            Scene = scene;
            Players = setup.PlayerIds.ToDictionary(id => id, id => new PlayerSlot(id));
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
