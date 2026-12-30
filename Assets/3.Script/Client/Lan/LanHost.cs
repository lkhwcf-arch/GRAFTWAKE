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
        float _clock, _rideLeft = float.NaN;
        uint _tick;

        internal LanBattle Battle => _battle;

        void Start()
        {
            var map = MapDesignJson.Load();
            var players = BalanceJson.LoadPlayer();
            var monsters = BalanceJson.LoadMonsters();
            var second = Stage.StageTwo.Is(gameObject.scene);
            // 1-1 → 1-2 이어 하기는 전용 서버(BattleRoom)와 같은 조건
            var next = !second && map.mapId == "stage_01_01" ? StageMapJson.Load("stage_01_02") : null;
            var rooms = second ? StageMapJson.LoadStageTwo() : null;
            _battle = new LanBattle(map, players, monsters, second ? LanStage.StageTwo(gameObject.scene) : LanStage.Find(gameObject.scene, map.GimmickKind), new System.Random(), next, rooms);
            Debug.Log($"[LAN] 전투 준비: {(second ? $"2스테이지 방 {rooms.Length}개" : map.mapId + (next == null ? "" : " → " + next.map.mapId))}, {players.sourceRevision}, {monsters.sourceRevision}");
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
            GoStageTwo();
        }

        // 1-2 를 끝내고 모두 승강기에 타면: 두 화면이 내려가는 연출을 마칠 시간 뒤 한 번만 두 PC 를 2스테이지로
        void GoStageTwo()
        {
            if (_battle.Phase != LanPhase.Complete || _battle.Room != 2) return;
            if (float.IsNaN(_rideLeft)) _rideLeft = Stage.LiftRide.Seconds + 0.3f; // 참가자는 스냅샷 지연(약 0.1초)만큼 늦게 출발함
            if (_rideLeft <= 0f || (_rideLeft -= Time.unscaledDeltaTime) > 0f) return;
            LanSession.ToStageTwo();
        }

        void Step()
        {
            int wave = _battle.Wave, room = _battle.Room;
            var phase = _battle.Phase;
            _battle.Step(++_tick);
            if (_battle.Phase != phase || _battle.Wave != wave || _battle.Room != room)
                Debug.Log($"[LAN] {_battle.Now:0.0}초 방 {_battle.Room} {_battle.Phase}" + (_battle.Phase == LanPhase.Waves ? $" {_battle.Wave + 1}" : "") + $", 팀 처치 {_battle.TeamKills} {_battle.FailReason}");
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
