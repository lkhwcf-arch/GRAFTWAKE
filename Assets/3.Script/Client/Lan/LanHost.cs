using Mirror;
using N3.Shared.Content;
using UnityEngine;

namespace N3.Client.Lan
{
    /// <summary>방을 만든 PC 에서만 켜집니다. 판정(LanBattle)을 고정 스텝으로 돌리고 결과를 두 PC 에 보냅니다.</summary>
    sealed class LanHost : MonoBehaviour
    {
        const int ManyMonsters = 50; // 이보다 많으면 스냅샷이 비신뢰 패킷 하나(약 1.2KB)를 넘을 수 있음

        LanBattle _battle;
        float _clock;
        uint _tick;

        internal LanBattle Battle => _battle;

        void Start()
        {
            var map = MapDesignJson.Load();
            var players = BalanceJson.LoadPlayer();
            var monsters = BalanceJson.LoadMonsters();
            _battle = new LanBattle(map, players, monsters, LanStage.Find(gameObject.scene, map.GimmickKind), new System.Random());
            Debug.Log($"[LAN] 전투 준비: {map.mapId}, {players.sourceRevision}, {monsters.sourceRevision}");
        }

        internal void Receive(int playerId, LanInput input) => _battle?.Find(playerId)?.Receive(input);

        void Update()
        {
            if (_battle == null || !NetworkServer.active) return;
            for (int id = 1; id <= LanSession.MaxPlayers; id++)
            {
                var inBattle = _battle.Find(id) != null;
                if (LanSession.Ready.Contains(id) && !inBattle) _battle.AddPlayer(id);
                else if (!LanSession.Ready.Contains(id) && inBattle) _battle.RemovePlayer(id);
            }
            _clock = Mathf.Min(_clock + Time.unscaledDeltaTime, 0.25f); // 오래 멈췄다 돌아오면 밀린 시간은 버림
            while (_clock >= LanBattle.StepSeconds)
            {
                _clock -= LanBattle.StepSeconds;
                Step();
            }
        }

        void Step()
        {
            int wave = _battle.Wave;
            var phase = _battle.Phase;
            _battle.Step(++_tick);
            if (_battle.Phase != phase || _battle.Wave != wave)
                Debug.Log($"[LAN] {_battle.Now:0.0}초 {_battle.Phase}" + (_battle.Phase == LanPhase.Waves ? $" {_battle.Wave + 1}" : "") + $", 팀 처치 {_battle.TeamKills} {_battle.FailReason}");
            while (_battle.TryTakeEvents(out var events)) SendToReady(events, Channels.Reliable);
            if (_tick % 3 == 0) return; // 30스텝 중 20번
            var snapshot = _battle.Snapshot(_tick);
            SendToReady(snapshot, snapshot.Monsters.Length > ManyMonsters ? Channels.Reliable : Channels.Unreliable);
        }

        static void SendToReady<T>(T message, int channel) where T : struct, NetworkMessage
        {
            foreach (var connection in NetworkServer.connections.Values)
                if (LanSession.Ready.Contains(LanSession.PlayerId(connection))) connection.Send(message, channel);
        }
    }
}
