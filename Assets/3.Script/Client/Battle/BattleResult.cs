using System;
using System.Linq;
using N3.Protocol.V1;
using N3.Shared.Network;

namespace N3.Client.Battle
{
    /// <summary>종료 직전 서버 상태의 사본. 연결 정리가 원본 상태를 비워도 결과 화면은 이 기록을 유지합니다.</summary>
    public sealed class BattleResult
    {
        public sealed class Player
        {
            public string Id { get; }
            public uint? Kills { get; }
            internal Player(string id, uint? kills) { Id = id; Kills = kills; }
        }

        public Player[] Players { get; }
        public uint TeamKills { get; }
        public bool Cleared { get; }
        public string Reason { get; }
        public double Seconds { get; }
        public string TimeText => TimeLabel(Seconds);

        /// <summary>판정 스텝 번호를 지난 시간으로 (HUD 와 결과 화면이 같은 값을 보이게).</summary>
        internal static string TimeLabel(uint tick) => TimeLabel(tick / (double)BattleNetwork.SimulationHz);
        static string TimeLabel(double seconds) => TimeSpan.FromSeconds(seconds).ToString(seconds >= 3600 ? @"h\:mm\:ss" : @"mm\:ss");

        BattleResult(BattleStart start, BattleSnapshot state, BattleEnd end)
        {
            Players = start.PlayerIds.Select(id => new Player(id,
                state.Players.FirstOrDefault(p => p.PlayerId == id)?.Kills)).ToArray();
            TeamKills = state.TeamKills;
            Cleared = state.Phase == BattlePhase.Complete;
            Reason = string.IsNullOrEmpty(state.FailReason) ? end.Reason : state.FailReason;
            Seconds = state.Tick / (double)BattleNetwork.SimulationHz;
        }

        internal static BattleResult Create(BattleStart start, BattleSnapshot state, BattleEnd end) =>
            start == null || state == null || end == null ? null : new BattleResult(start, state, end);
    }
}
