using System;
using System.Collections.Generic;
using System.Linq;
using N3.Client.Auth;
using N3.Client.Lan;
using N3.Protocol.V1;
using N3.Shared.Content;
using UnityEngine;
using LanKind = N3.Client.Lan.MonsterKind;
using ServerKind = N3.Protocol.V1.MonsterKind;

namespace N3.Client.Battle
{
    /// <summary>
    /// 전용 전투 서버 전투 화면. 그리기·입력·HUD·VFX 는 LAN 전투 화면(LanWorld)을 그대로 쓰고, 여기서는 서버 계약(battle.proto)과 LanWorld 형식을 서로 바꿉니다.
    /// - 서버 BattleSnapshot·BattleEvents → LanSnapshot·LanEvents. player_id 는 BattleStart 명단 순서대로 1, 2 번호로 바꿉니다.
    /// - LanWorld 입력 → PlayerInput. BattleClient.SendInput 이 seq 를 붙여 보내고, 전투가 비활성이면 보내지 않습니다.
    /// - 판정은 하지 않습니다. 위치·HP·탄·몬스터·웨이브는 모두 서버 값입니다.
    /// SceneFlow가 전투 씬을 불러온 뒤 만듭니다.
    /// </summary>
    public sealed class BattleWorld : MonoBehaviour
    {
        readonly List<string> _roster = new List<string>();
        LanWorld _world;
        LanInput _last; // 마지막으로 보낸 입력 (멈춤 입력에 누름 횟수를 그대로 싣기 위해)
        internal Action<PlayerInput> Output = BattleClient.SendInput; // 테스트가 바꿔 끼움

        /// <summary>전투 화면(LanWorld) 초기화를 마침. 아니면 SceneFlow 가 씬 준비 실패로 처리함 (Awake 예외는 AddComponent 밖으로 나오지 않음).</summary>
        internal bool Initialized => _world && _world.Initialized;

        internal void Awake()
        {
            _world = gameObject.AddComponent<LanWorld>();
            _world.Send = Send;
        }

        // 꺼져 있는 동안은 화면·입력(LanWorld)도 멈추고 서버 콜백을 받지 않음. 다시 켜지면 마지막 스냅샷부터
        internal void OnEnable()
        {
            _world.enabled = true;
            BattleClient.SnapshotReceived += OnSnapshot;
            BattleClient.EventsReceived += OnEvents;
            SetRoster(BattleClient.LatestBattleStart);
            var latest = BattleClient.LatestSnapshot;
            if (latest != null) OnSnapshot(latest);
        }

        internal void OnDisable()
        {
            BattleClient.SnapshotReceived -= OnSnapshot;
            BattleClient.EventsReceived -= OnEvents;
            if (_world) _world.enabled = false;
            // 멈춤. 누름 횟수는 그대로 보내야 서버가 누름으로 보지 않음 (비신뢰라 도착 보장 없음, 서버는 끊기면 따로 멈춤)
            var stop = _last;
            stop.MoveX = stop.MoveZ = 0f;
            stop.Fire = stop.Interact = false;
            Send(stop);
        }

        void SetRoster(BattleStart start)
        {
            if (start == null) return;
            _roster.Clear();
            _roster.AddRange(start.PlayerIds);
            _world.LocalId = Id(PlayerSession.PlayerId);
        }

        /// <summary>명단 순서 번호 (1부터). 명단에 없거나 비어 있으면 0 (몬스터 탄 등).</summary>
        byte Id(string playerId) => (byte)(string.IsNullOrEmpty(playerId) ? 0 : _roster.IndexOf(playerId) + 1);

        static Vector3 V(Vec3 v) => v == null ? Vector3.zero : new Vector3(v.X, v.Y, v.Z);

        // BattlePhase 는 0 = 정보 없음(예전 서버) 다음부터 LanPhase 와 같은 순서
        static LanPhase Phase(BattlePhase phase) => phase == BattlePhase.Unspecified ? LanPhase.Waiting : (LanPhase)((int)phase - 1);

        void Send(LanInput input)
        {
            _last = input;
            Output(new PlayerInput
            {
                MoveX = input.MoveX,
                MoveZ = input.MoveZ,
                AimYaw = input.AimYaw,
                Fire = input.Fire,
                Interact = input.Interact,
                WeaponSlot = input.WeaponSlot,
                FireCount = input.FireCount,
                ReloadCount = input.ReloadCount,
                DashCount = input.DashCount,
                UltimateCount = input.UltimateCount,
            });
        }

        // BattleClient가 검사·순서 확인을 마친 스냅샷만 옵니다.
        // 배열은 재생 버퍼(SnapshotPlayback)가 보관하므로 스냅샷마다 새로 만들되, LINQ 열거자·람다 할당 없이 채움 (초당 20회)
        void OnSnapshot(BattleSnapshot snapshot)
        {
            var players = new LanPlayerState[snapshot.Players.Count];
            for (int i = 0; i < players.Length; i++) players[i] = Player(snapshot.Players[i]);
            var monsters = new LanMonsterState[snapshot.Monsters.Count];
            for (int i = 0; i < monsters.Length; i++) monsters[i] = Monster(snapshot.Monsters[i]);
            _world.Receive(new LanSnapshot
            {
                Tick = snapshot.Tick,
                Players = players,
                Monsters = monsters,
                Phase = Phase(snapshot.Phase),
                PhaseSecondsLeft = snapshot.PhaseSecondsLeft,
                TeamKills = snapshot.TeamKills,
                UltimatePoints = snapshot.UltimatePoints,
                UltimateSecondsLeft = snapshot.UltimateSecondsLeft,
                FailReason = snapshot.FailReason,
                Room = (byte)System.Math.Min(snapshot.Room, byte.MaxValue),
            });
        }

        LanPlayerState Player(PlayerState p) => new LanPlayerState
        {
            Id = Id(p.PlayerId),
            Position = V(p.Position),
            Yaw = p.Yaw,
            Hp = p.Hp,
            Stamina = p.Stamina,
            WeaponSlot = (byte)System.Math.Min(p.WeaponSlot, byte.MaxValue),
            Ammo = (ushort)System.Math.Min(p.Ammo, ushort.MaxValue),
            Reloading = p.Reloading,
            AttackCount = p.AttackCount,
            Kills = p.Kills,
            ReviveSecondsLeft = p.Hp > 0f ? 0f : p.ReviveSecondsLeft,
            ReviveSecondsDone = p.Hp > 0f ? 0f : p.ReviveSecondsDone,
            // 서 있는 동안은 같은 두 값이 포획형에게 붙잡힌 상태 (ServerPlayer.ToState)
            BoundSecondsLeft = p.Hp > 0f ? p.ReviveSecondsLeft : 0f,
            EscapePresses = (byte)(p.Hp > 0f ? Mathf.Clamp(p.ReviveSecondsDone, 0f, byte.MaxValue) : 0f),
            Rage = p.Rage,
        };

        static LanMonsterState Monster(MonsterState m) => new LanMonsterState
        {
            Id = m.Id,
            Kind = m.Kind switch
            {
                ServerKind.Ranged => LanKind.Ranged,
                ServerKind.Laser => LanKind.Laser,
                MonsterKinds.Charger => LanKind.Charger,
                MonsterKinds.Grabber => LanKind.Grabber,
                _ => LanKind.Melee,
            },
            X = LanMonsterState.Pack(m.Position.X),
            Y = LanMonsterState.Pack(m.Position.Y),
            Z = LanMonsterState.Pack(m.Position.Z),
            Yaw = (ushort)(Mathf.RoundToInt(Mathf.Repeat(m.Yaw, 360f)) % 360),
            Hp = (ushort)Mathf.Clamp(Mathf.CeilToInt(m.Hp), 0, ushort.MaxValue),
            Emerged = m.Emerged,
            AttackCount = m.AttackCount,
        };

        void OnEvents(BattleEvents received)
        {
            var events = LanEvents.Empty();
            events.Tick = received.Tick;
            foreach (var shot in received.Shots)
                events.Shots.Add(new LanShot
                {
                    FirstId = shot.FirstId, PlayerId = Id(shot.PlayerId), MonsterId = shot.MonsterId,
                    Origin = V(shot.Origin), Yaws = shot.Yaws.ToArray(), Speed = shot.Speed, Range = shot.Range,
                });
            foreach (var end in received.ShotEnds)
                events.ShotEnds.Add(new LanShotEnd { ShotId = end.ShotId, Position = V(end.Position), Guarded = end.Guarded });
            foreach (var flesh in received.Flesh)
                events.Flesh.Add(new LanFlesh { PlayerId = Id(flesh.PlayerId), Position = V(flesh.Position), Count = (byte)System.Math.Min(flesh.Count, byte.MaxValue) });
            foreach (var beam in received.Beams)
                events.Beams.Add(new LanBeam { MonsterId = beam.MonsterId, Origin = V(beam.Origin), End = V(beam.End) });
            _world.Receive(events);
        }
    }
}
