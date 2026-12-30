using System;
using System.Collections.Generic;
using N3.Client.Battle;
using N3.Shared.Content;
using N3.Shared.Network;
using UnityEngine;
using Object = UnityEngine.Object;

namespace N3.Client.Lan
{
    /// <summary>
    /// LAN 전투의 판정. 방을 만든 사람의 PC 에서만 돌고(LanHost), 참가자는 결과만 받습니다. 고정 스텝(BattleNetwork.SimulationHz)으로 진행합니다.
    /// 규칙은 전용 서버(ServerBattle)와 같습니다. 한쪽을 고치면 다른 쪽도 맞춥니다.
    /// 흐름(맵 JSON 순서): 생존 플레이어가 아레나에 들어옴 → startDelaySeconds → 일반 웨이브 → 목표 제한 시간과 압박 스폰 → 문 기믹 해결(통로 열림) → 다음 방(1-2)에 들어가면 성공.
    /// 1-2 데이터(방 JSON)가 있으면 서버의 1-1 과 같이 마지막 웨이브 뒤 문이 바로 열리고, 1-2 에 들어가 1-2 웨이브를 이어 합니다. 다 깨면 출구가 열리고, 서 있는 사람이 모두 승강기에 타면 성공 → 2스테이지(LanHost).
    /// 2스테이지(LanStage.FirstRoom 3, rooms): 2-1 → 2-2 → 2-3 웨이브를 차례로 하고, 마지막 방을 다 깨면 성공 (전용 서버와 같음).
    /// 실패: 전원 쓰러짐, 소생 제한 시간 초과, 목표 시간 초과.
    /// </summary>
    public sealed class LanBattle
    {
        internal const float StepSeconds = BattleNetwork.SimulationStepSeconds;
        const float InteractRange = 4f;   // 문 기믹 (미터)
        const float SeparateSpeed = 6f;   // 겹친 몬스터가 떨어지는 속도
        const float FallLimit = 10f;      // 아레나보다 이만큼 아래면 맵 밖으로 떨어진 것
        const float Tiny = 0.0001f;
        const float AnchorSpread = 2f; // 스폰 앵커 둘레 반지름 (미터, 데이터에 없음)
        internal const float ShotgunKnockback = 1.2f; // 산탄 한 발의 펠릿이 다 맞았을 때 밀리는 거리 합 (ServerBattle 과 같음). 펠릿 하나는 이 값 / 펠릿 수
        // 플레이어 탄 비행 한도 (미터, ServerBattle 과 같음). rangeUnits 는 피해 감쇠 기준만이고, 탄은 첫 벽·적까지 감. 최소값은 스테이지 전체를 덮는 유한 거리, 여유는 움직이는 벽·문 몫
        internal const float ShotFlightMin = 300f, ShotFlightMargin = 50f;

        sealed class WaveEntry
        {
            public MonsterKind Kind;
            public int Left;
            public string Anchor; // null 이면 아레나 안 아무 곳
        }

        sealed class Shot
        {
            public uint Id;
            public Vector3 Position, Direction;
            public float Speed, Radius, Range, Travelled, Damage;
            public bool Blockable;
            public LanPlayer Owner; // null 이면 몬스터 탄
            public PlayerBalance.Weapon Weapon;
        }

        readonly MapDesignJson _map;
        readonly StageMapJson _next;
        readonly StageMapJson[] _rooms; // 2스테이지의 방 (방 번호 3부터)
        readonly List<WaveEntry> _left = new List<WaveEntry>();
        readonly PlayerBalance _playerData;
        readonly MonsterBalance _monsterData;
        readonly LanStage _stage;
        readonly PhysicsScene _physics;
        readonly System.Random _random;
        readonly int _coverMask; // 맵만 막음. 캐릭터·몬스터는 같은 레이어라 따로 계산
        readonly List<LanPlayer> _players = new List<LanPlayer>();
        readonly List<LanMonster> _monsters = new List<LanMonster>();
        readonly List<Shot> _shots = new List<Shot>();
        readonly List<(LanPlayer owner, float at)> _flesh = new List<(LanPlayer, float)>();
        readonly Queue<LanEvents> _pending = new Queue<LanEvents>();
        LanEvents _events = LanEvents.Empty();
        uint _steps, _nextMonster = 1, _nextShot = 1, _teamKills;
        int _wave, _room, _tier = -1, _nextTier = -1;
        float _phaseUntil, _spawnAt, _pressureAt, _ultimatePoints, _ultimateUntil, _tierSince;
        float _noSpotSince = -1f; // 포획형이 나올 자리를 못 찾기 시작한 시각 (음수 = 아님)
        readonly List<Vector3> _spots = new List<Vector3>(), _standing = new List<Vector3>(); // SpotFor 가 매번 다시 채움

        public LanBattle(MapDesignJson map, PlayerBalance players, MonsterBalance monsters, LanStage stage, System.Random random, StageMapJson next = null, StageMapJson[] rooms = null)
        {
            _map = map;
            _next = next;
            _rooms = rooms ?? new StageMapJson[0];
            _room = stage.FirstRoom;
            _playerData = players;
            _monsterData = monsters;
            _stage = stage;
            _physics = PhysicsSceneExtensions.GetPhysicsScene(stage.Root.gameObject.scene);
            _random = random;
            _coverMask = ~(LayerMask.GetMask("Character") | Physics.IgnoreRaycastLayer);
        }

        /// <summary>전투 시작 뒤 지난 시간(초). 스텝 수로 계산해 오차가 쌓이지 않습니다.</summary>
        public float Now { get; private set; }
        public LanPhase Phase { get; private set; }
        /// <summary>성공이나 실패로 끝나 판정을 멈춘 상태.</summary>
        public bool Finished => Phase == LanPhase.Complete || Phase == LanPhase.Failed;
        public string FailReason { get; private set; } = "";
        public int Wave => _wave;
        /// <summary>지금 방 (1 = 1-1, 2 = 1-2, 3 = 2-1, 4 = 2-2, 5 = 2-3).</summary>
        public int Room => _room;
        public uint TeamKills => _teamKills;
        public IReadOnlyList<LanPlayer> Players => _players;
        public IReadOnlyList<LanMonster> Monsters => _monsters;
        internal float ReviveWindowSeconds => _map.downedPolicy.reviveWindow.durationSeconds;
        bool UltimateActive => Now < _ultimateUntil;

        public LanPlayer Find(int playerId) => _players.Find(p => p.Id == playerId);

        /// <summary>참가자를 시작방에 세웁니다. 전투 중에 들어와도 됩니다.</summary>
        public LanPlayer AddPlayer(int playerId)
        {
            var player = new LanPlayer(playerId, this, _playerData, _stage.PlayerStart(playerId));
            _players.Add(player);
            return player;
        }

        internal bool Has(LanPlayer player) => _players.Contains(player);

        /// <summary>이탈한 플레이어를 전투에서 뺍니다. 남은 사람은 계속합니다.</summary>
        public void RemovePlayer(int playerId)
        {
            var player = Find(playerId);
            if (player == null) return;
            _players.Remove(player);
            _shots.RemoveAll(s => s.Owner == player);
            _flesh.RemoveAll(f => f.owner == player);
            player.Remove();
        }

        public void Step(uint tick)
        {
            if (Finished) return;
            Now = ++_steps * StepSeconds;
            foreach (var player in _players)
            {
                player.Step(StepSeconds);
                if (Fell(player.Position)) player.Place(_room == 1 || _room == FirstStageTwoRoom ? _stage.PlayerStart(player.Id) : RoomArena.center + Vector3.right * (player.Id == 1 ? -1.5f : 1.5f));
            }
            StepMonsters();
            for (int i = _shots.Count - 1; i >= 0; i--)
                if (!Advance(_shots[i])) _shots.RemoveAt(i);
            foreach (var monster in _monsters) monster.ApplyKnock(); // 이번 스텝 펠릿 판정이 다 끝난 뒤 한 번에
            foreach (var monster in _monsters)
                if (monster.Dead) monster.Remove();
            _monsters.RemoveAll(m => m.Dead);
            CollectFlesh();
            UpdateTeamDistance();
            UpdateRage();
            UpdateRevive();
            RageDeath();
            if (!Finished) UpdatePhase();
            if (_events.Shots.Count + _events.ShotEnds.Count + _events.Flesh.Count + _events.Beams.Count == 0) return;
            _events.Tick = tick;
            _pending.Enqueue(_events);
            _events = LanEvents.Empty();
        }

        public bool TryTakeEvents(out LanEvents events) => _pending.TryDequeue(out events);

        /// <summary>지금 상태. 배열은 매번 새로 만들어 보낸·보관 중인 이전 스냅샷과 공유하지 않습니다.</summary>
        public LanSnapshot Snapshot(uint tick)
        {
            var players = new LanPlayerState[_players.Count];
            for (int i = 0; i < players.Length; i++) players[i] = _players[i].ToState();
            var monsters = new LanMonsterState[_monsters.Count];
            for (int i = 0; i < monsters.Length; i++) monsters[i] = _monsters[i].ToState();
            return new LanSnapshot
            {
                Tick = tick,
                Players = players,
                Monsters = monsters,
                Phase = Phase,
                PhaseSecondsLeft = (Phase == LanPhase.StartDelay || Phase == LanPhase.Objective) && !float.IsInfinity(_phaseUntil) ? Mathf.Max(0f, _phaseUntil - Now) : 0f,
                TeamKills = _teamKills,
                UltimatePoints = _ultimatePoints,
                UltimateSecondsLeft = Mathf.Max(0f, _ultimateUntil - Now),
                FailReason = FailReason,
                Room = (byte)_room,
            };
        }

        // ── 진행 ──

        void UpdatePhase()
        {
            if (_players.Count > 0 && _players.TrueForAll(p => p.Downed))
            {
                Fail("전원 쓰러짐");
                return;
            }
            switch (Phase)
            {
                case LanPhase.Waiting:
                    if (WaveCount == 0 || !_players.Exists(p => !p.Downed && _stage.InRoom(_room, p.Position))) return;
                    Phase = LanPhase.StartDelay;
                    _phaseUntil = Now + _map.startDelaySeconds;
                    break;
                case LanPhase.StartDelay:
                    if (Now >= _phaseUntil) BeginWave(0);
                    break;
                case LanPhase.Waves:
                    UpdateWave();
                    break;
                case LanPhase.Objective:
                    UpdateObjective();
                    break;
                case LanPhase.Cleared:
                    if (_room == 2)
                    {
                        // 한 사람만 타고 내려가지 않게 둘 다 서서 타야 함 (쓰러진 사람은 소생하거나 시간 초과로 실패)
                        if (_players.Count > 0 && _players.TrueForAll(p => !p.Downed && _stage.OnLift(p.Position))) Phase = LanPhase.Complete;
                    }
                    else if (_room >= FirstStageTwoRoom)
                    {
                        if (!_players.Exists(p => !p.Downed && _stage.InRoom(_room + 1, p.Position))) break;
                        _room++;
                        Phase = LanPhase.Waiting;
                    }
                    else if (_next == null)
                    {
                        if (_players.Exists(p => !p.Downed && _stage.InNextRoom(p.Position))) Phase = LanPhase.Complete;
                    }
                    else if (_players.Exists(p => !p.Downed && _stage.InRoom(2, p.Position)))
                    {
                        _room = 2; // 다음 스텝부터 1-2 시작 대기
                        Phase = LanPhase.Waiting;
                    }
                    break;
            }
        }

        void Fail(string reason)
        {
            Phase = LanPhase.Failed;
            FailReason = reason;
        }

        const int FirstStageTwoRoom = N3.Shared.Maps.StageTwoLayout.Room;
        /// <summary>1-1 이 아닌 방의 데이터. 2스테이지 데이터가 없으면 null.</summary>
        StageMapJson RoomJson => _room == 2 ? _next : _room - FirstStageTwoRoom < _rooms.Length ? _rooms[_room - FirstStageTwoRoom] : null;
        int WaveCount => _room == 1 ? _map.spawnPolicy.waves.Length : RoomJson?.map.waves.Length ?? 0;
        Bounds RoomArena => _stage.RoomArena(_room);
        // shortcut: 1-2 부터의 방 JSON 에 스폰 간격·동시 수가 없어 1-1 의 같은 번호 웨이브 값(없으면 마지막)을 씀 (ServerBattle.Pace 와 같음), 값이 오면 그 값
        MapDesignJson.Wave Pace => _map.spawnPolicy.waves[Mathf.Min(_wave, _map.spawnPolicy.waves.Length - 1)];

        void BeginWave(int index)
        {
            _wave = index;
            _noSpotSince = -1f;
            _left.Clear();
            if (_room == 1)
            {
                var wave = _map.spawnPolicy.waves[index];
                var ranged = Mathf.RoundToInt(wave.totalCount * _map.RangedShare);
                _left.Add(new WaveEntry { Kind = MonsterKind.Melee, Left = wave.totalCount - ranged });
                _left.Add(new WaveEntry { Kind = MonsterKind.Ranged, Left = ranged });
            }
            else
                foreach (var spawn in RoomJson.map.waves[index].monsters)
                    _left.Add(new WaveEntry { Kind = LanMonster.KindOf(spawn.monsterType), Left = spawn.spawnCount, Anchor = spawn.anchorName });
            _spawnAt = Now;
            _phaseUntil = float.PositiveInfinity;
            Phase = LanPhase.Waves;
        }

        void UpdateWave()
        {
            var wave = Pace;
            int alive = 0, ranged = 0, grabbers = 0;
            foreach (var monster in _monsters)
            {
                if (monster.Pressure) continue;
                alive++;
                if (monster.Ranged) ranged++;
                if (monster.Kind == MonsterKind.Grabber) grabbers++;
            }
            if (_left.Exists(e => e.Left > 0))
            {
                // 막혀 있는 동안 밀린 횟수를 쌓지 않음: 자리가 나면 바로 하나 스폰한 뒤 간격을 다시 셈 (onCapacityReleased)
                if (Now < _spawnAt || alive >= wave.maxConcurrentMonsters) return;
                // 포획형은 한 번에 한 마리이고 나올 자리가 있을 때만. 막혀 있으면 다른 종류를 먼저 (grabber_rules.json)
                var grabber = grabbers > 0 ? null : _left.Find(e => e.Left > 0 && e.Kind == MonsterKind.Grabber);
                Vector3 spot = default;
                LanPlayer prey = null;
                if (grabber != null && !SpotFor(grabber.Anchor, out spot, out prey)) grabber = null;
                var open = _left.FindAll(e => e.Left > 0 && (e.Kind != MonsterKind.Ranged || ranged < wave.maxConcurrentRanged) && (e.Kind != MonsterKind.Grabber || grabber != null));
                if (open.Count == 0) return;
                // 남은 수에 비례해 고르되 상한에 걸린 종류는 뺌 (selectEntry: weighted_remaining_count_excluding_capped_types). 레이저는 동시 수 상한이 데이터에 없음
                var pick = open[0];
                if (open.Count > 1)
                {
                    var total = 0;
                    foreach (var entry in open) total += entry.Left;
                    var roll = _random.Next(total);
                    foreach (var entry in open)
                    {
                        pick = entry;
                        if ((roll -= entry.Left) < 0) break;
                    }
                }
                pick.Left--;
                if (pick.Kind == MonsterKind.Grabber)
                {
                    Spawn(spot, pick.Kind, false).Aim(prey);
                    _noSpotSince = -1f;
                }
                else Spawn(pick.Anchor == null ? WaveSpawnPoint() : AnchorPoint(pick.Anchor), pick.Kind, false);
                // 스텝 간격 때문에 느려지지 않게 예정 시각에서 이어 셈
                _spawnAt = Mathf.Max(_spawnAt, Now - StepSeconds) + wave.globalSpawnIntervalSeconds;
                return;
            }
            if (alive > 0) return;
            var last = _wave + 1 >= WaveCount;
            if (float.IsInfinity(_phaseUntil)) _phaseUntil = Now + (last ? 0f : _map.interWaveDelaySeconds);
            if (Now < _phaseUntil) return;
            if (!last) BeginWave(_wave + 1);
            else if (_room >= FirstStageTwoRoom)
            {
                if (_room - FirstStageTwoRoom + 1 >= _rooms.Length) Phase = LanPhase.Complete; // shortcut: 3스테이지가 없어 마지막 방을 깨면 성공 (ServerBattle 과 같음)
                else
                {
                    Phase = LanPhase.Cleared;
                    _stage.OpenHallExit(_room);
                }
            }
            else if (_next != null) Phase = LanPhase.Cleared; // 1-1: 서버의 1-1 자동 개방과 같음, 1-2: 방 JSON 에 기믹이 없어 웨이브를 다 깨면 바로 출구를 엶
            else BeginObjective();
        }

        void BeginObjective()
        {
            var pressure = _map.objectivePressure;
            Phase = LanPhase.Objective;
            _phaseUntil = pressure.enabled ? Now + pressure.durationSeconds : float.PositiveInfinity;
            _pressureAt = Now; // firstTick: immediate_at_state_entry
        }

        void UpdateObjective()
        {
            // 제한 시간과 같은 스텝에 해결하면 성공이 먼저
            if (_players.Exists(p => !p.Downed && p.Interacting && BattleMath.Flat(p.Position - _stage.Gimmick).magnitude <= InteractRange))
            {
                Phase = LanPhase.Cleared; // 남은 압박 몬스터는 계속 쫓아옴
                return;
            }
            if (Now >= _phaseUntil)
            {
                Fail("목표 시간 초과");
                return;
            }
            var pressure = _map.objectivePressure;
            if (!pressure.enabled || Now < _pressureAt) return;
            _pressureAt += Mathf.Max(0.1f, pressure.spawnIntervalSecondsPerPoint);
            var arena = _stage.Arena;
            var e = arena.extents * 0.6f; // 모서리가 깎인 바닥이라 더 크면 투명 벽 밖에 스폰됨
            for (int point = 0; point < pressure.spawnPointCount; point++)
            {
                // PressureSpawn_01~ 좌표가 JSON 에 없어 아레나 네 모서리 쪽을 차례로 씀
                var corner = arena.center + new Vector3((point & 1) == 0 ? -e.x : e.x, 0f, (point & 2) == 0 ? -e.z : e.z);
                for (int i = 0; i < Mathf.Max(1, pressure.spawnCountPerPointPerTick); i++)
                    Spawn(corner + BattleMath.Forward(RandomValue() * 360f) * (RandomValue() * 3f), PickPressure(pressure), true);
            }
        }

        MonsterKind PickPressure(MapDesignJson.ObjectivePressure pressure)
        {
            float melee = 0f, ranged = 0f;
            foreach (var entry in pressure.monsterPool)
            {
                if (entry.monsterType == "melee") melee += entry.weight;
                else if (entry.monsterType == "ranged") ranged += entry.weight;
            }
            return RandomValue() * (melee + ranged) < ranged ? MonsterKind.Ranged : MonsterKind.Melee;
        }

        Vector3 WaveSpawnPoint()
        {
            var arena = _stage.Arena;
            return arena.center + BattleMath.Forward(RandomValue() * 360f) * (Mathf.Min(arena.extents.x, arena.extents.z) * Mathf.Lerp(0.4f, 0.7f, RandomValue()));
        }

        Vector3 AnchorPoint(string anchor) => _stage.Anchor(_room, anchor) + BattleMath.Forward(RandomValue() * 360f) * (RandomValue() * AnchorSpread);

        /// <summary>포획형이 나올 자리와 노릴 사람 (GrabHold.PickSpot). 3초 동안 없으면 지정 앵커에 그냥 나와 다가감. 아직이면 false.</summary>
        bool SpotFor(string anchor, out Vector3 spot, out LanPlayer prey)
        {
            _spots.Clear();
            _stage.AnchorsIn(_room, _spots);
            _standing.Clear();
            foreach (var player in _players)
                if (!player.Downed) _standing.Add(player.Position);
            var named = _stage.Anchor(_room, anchor);
            var up = Vector3.up * LanPlayer.ShotHeight;
            var found = GrabHold.PickSpot(_spots, named, _standing, _monsterData.Find("grabber").attack.rangeUnits, (from, to) =>
            {
                var way = BattleMath.Flat(to - from);
                return ClearDistance(from + up, way.normalized, way.magnitude) >= way.magnitude;
            }, out spot, out var index);
            prey = found ? _players.FindAll(p => !p.Downed)[index] : null;
            if (found) return true;
            if (_noSpotSince < 0f) _noSpotSince = Now;
            if (Now - _noSpotSince < GrabHold.SpotWaitSeconds) return false;
            spot = AnchorPoint(anchor);
            return true;
        }

        internal LanMonster Spawn(Vector3 position, MonsterKind kind, bool pressure)
        {
            if (_physics.Raycast(position + Vector3.up * 3f, Vector3.down, out var floor, 10f, _coverMask, QueryTriggerInteraction.Ignore)) position = floor.point;
            var monster = new LanMonster(_nextMonster++, kind, pressure, this, _monsterData, position);
            _monsters.Add(monster);
            return monster;
        }

        // ── 몬스터 ──

        void StepMonsters()
        {
            var dt = StepSeconds * (UltimateActive ? _playerData.ultimate.monsterTimeScale : 1f);
            foreach (var monster in _monsters)
            {
                if (monster.Dead) continue; // 이번 스텝에 칼에 맞아 죽음
                monster.Step(dt);
                if (Fell(monster.Position)) monster.Place(RoomArena.center); // 처치로 치지 않고 되돌림
            }
            for (int i = 0; i < _monsters.Count; i++)
                for (int j = i + 1; j < _monsters.Count; j++)
                    if (!_monsters[i].Dead && !_monsters[j].Dead)
                        LanMonster.Separate(_monsters[i], _monsters[j], Nearest(_monsters[i].Position)?.Position ?? _monsters[i].Position, SeparateSpeed * StepSeconds);
        }

        /// <summary>포획 시도는 한 번에 하나 (추적 시작부터 해방·빗나감까지).</summary>
        internal bool Grabbing => _monsters.Exists(m => m.Kind == MonsterKind.Grabber && m.Attacking);
        /// <summary>서 있는 사람이 한 명뿐 (포획 탈출이 쉬워짐).</summary>
        internal bool OneStanding => _players.FindAll(p => !p.Downed).Count == 1;
        internal bool HasFloor(Vector3 at) => _physics.Raycast(at, Vector3.down, 3f, _coverMask, QueryTriggerInteraction.Ignore);

        bool Fell(Vector3 position) => position.y < RoomArena.center.y - FallLimit;

        /// <summary>가장 가까운 생존 플레이어 (없으면 null).</summary>
        internal LanPlayer Nearest(Vector3 from)
        {
            LanPlayer nearest = null;
            var best = float.PositiveInfinity;
            foreach (var player in _players)
            {
                var distance = BattleMath.Flat(player.Position - from).sqrMagnitude;
                if (player.Downed || distance >= best) continue;
                best = distance;
                nearest = player;
            }
            return nearest;
        }

        // ── 탄 ──

        internal void Fire(LanPlayer shooter, float[] yaws)
        {
            var weapon = shooter.Weapon;
            var origin = GunAim.Origin(shooter.Chest, shooter.Forward);
            AddShots(origin, yaws, weapon.projectileSpeedUnitsPerSecond, FlightRange(origin, yaws),
                shot => { shot.Owner = shooter; shot.Weapon = weapon; }, shooter.Id, 0);
        }

        /// <summary>플레이어 탄 하나의 유한 비행 한도: 펠릿 방향마다 맵의 첫 벽 중 가장 먼 거리 + 여유, 최소 ShotFlightMin. 탄과 LanShot.Range 가 같이 씀.</summary>
        float FlightRange(Vector3 origin, float[] yaws)
        {
            var range = ShotFlightMin;
            foreach (var yaw in yaws)
                if (_physics.Raycast(origin, BattleMath.Forward(yaw), out var hit, float.PositiveInfinity, _coverMask, QueryTriggerInteraction.Ignore))
                    range = Mathf.Max(range, hit.distance + ShotFlightMargin);
            return range;
        }

        internal void Fire(LanMonster shooter, Vector3 origin, float[] yaws, MonsterBalance.Attack attack) =>
            AddShots(origin, yaws, attack.speedUnitsPerSecond, attack.rangeUnits,
                shot => { shot.Radius = attack.radiusUnits; shot.Damage = attack.damagePerProjectile; shot.Blockable = attack.blockableByBlade; }, 0, shooter.Id);

        /// <summary>레이저: 그 순간 직선 위 플레이어를 맞힘. 벽에 막히고 칼로는 못 막음 (blockableByBlade).</summary>
        internal void Beam(LanMonster shooter, Vector3 origin, Vector3 direction, MonsterBalance.Attack attack)
        {
            var length = attack.blockedByCover ? ClearDistance(origin, direction, attack.rangeUnits) : attack.rangeUnits;
            var end = origin + direction * length;
            foreach (var player in _players)
                if (!player.Downed && BattleMath.SegmentDistance(origin, end, player.Position, player.Position) <= attack.fullWidthUnits * 0.5f + LanPlayer.BodyRadius)
                    player.Hit(attack.damagePerHit);
            _events.Beams.Add(new LanBeam { MonsterId = shooter.Id, Origin = origin, End = end });
        }

        void AddShots(Vector3 origin, float[] yaws, float speed, float range, Action<Shot> setUp, int playerId, uint monsterId)
        {
            _events.Shots.Add(new LanShot { FirstId = _nextShot, PlayerId = (byte)playerId, MonsterId = monsterId, Origin = origin, Yaws = yaws, Speed = speed, Range = range });
            foreach (var yaw in yaws)
            {
                var shot = new Shot { Id = _nextShot++, Position = origin, Direction = BattleMath.Forward(yaw), Speed = speed, Range = range };
                setUp(shot);
                _shots.Add(shot);
            }
        }

        /// <summary>탄 하나를 한 스텝 옮깁니다. 끝났으면 false.</summary>
        bool Advance(Shot shot)
        {
            var dt = StepSeconds * (shot.Owner == null && UltimateActive ? _playerData.ultimate.monsterTimeScale : 1f);
            var step = Mathf.Min(shot.Speed * dt, shot.Range - shot.Travelled);
            // 플레이어 탄은 조금 더 멀리 봐서 스텝 끝에 딱 붙은 벽(clear == step)도 벽으로 침. 몬스터 탄은 그대로
            var far = shot.Owner != null ? step + Tiny : step;
            var reach = ClearDistance(shot.Position, shot.Direction, far);
            var clear = Mathf.Min(reach, step);
            var wall = shot.Owner != null ? reach < far : clear < step - Tiny;
            var next = shot.Position + shot.Direction * clear;
            if (shot.Owner == null)
            {
                foreach (var player in _players)
                {
                    if (shot.Blockable && player.Guards(next)) return End(shot, next, true);
                    if (player.Downed || BattleMath.SegmentDistance(shot.Position, next, player.Position, player.Position) > shot.Radius + LanPlayer.BodyRadius) continue;
                    player.Hit(shot.Damage);
                    return End(shot, next, false);
                }
            }
            else
            {
                LanMonster first = null;
                var nearest = float.PositiveInfinity;
                var arm = false; // 몸이 아니라 붙잡은 팔에 맞음
                foreach (var monster in _monsters)
                {
                    if (monster.Arm(shot.Owner, out var from, out var to) && GrabHold.Crosses(shot.Position, next, from, to, out var cross) && cross < nearest)
                    {
                        nearest = cross;
                        first = monster;
                        arm = true;
                    }
                    if (monster.Dead || monster.Invulnerable || BattleMath.SegmentDistance(shot.Position, next, monster.Back, monster.Front) > monster.Radius) continue;
                    var along = Vector3.Dot(monster.Position - shot.Position, shot.Direction);
                    if (along < 0f || along >= nearest) continue; // 등 뒤에 붙은 몬스터는 안 맞음
                    nearest = along;
                    first = monster;
                    arm = false;
                }
                if (arm)
                {
                    first.HurtArm(shot.Weapon.DamageAt(shot.Travelled + nearest) * (1f + RageBonus(shot.Owner, _playerData.rage.damageBonusFractions)), false);
                    return End(shot, shot.Position + shot.Direction * nearest, false);
                }
                if (first != null)
                {
                    var flown = Mathf.Clamp(nearest - first.Radius, 0f, clear);
                    DamageMonster(shot.Owner, first, shot.Weapon.DamageAt(shot.Travelled + flown), false);
                    if (shot.Weapon.Pellets > 1) first.Knock(shot.Direction * (ShotgunKnockback / shot.Weapon.Pellets)); // 산탄만, 맞은 방향으로
                    return End(shot, shot.Position + shot.Direction * flown, false);
                }
            }
            shot.Position = next;
            shot.Travelled += clear;
            if (wall) return End(shot, next, false); // 벽
            return shot.Travelled < shot.Range - Tiny;
        }

        bool End(Shot shot, Vector3 position, bool guarded)
        {
            _events.ShotEnds.Add(new LanShotEnd { ShotId = shot.Id, Position = position, Guarded = guarded });
            return false;
        }

        /// <summary>from 에서 direction 으로 distance 까지 갈 때 벽에 막히기 전까지의 거리.</summary>
        internal float ClearDistance(Vector3 from, Vector3 direction, float distance) =>
            _physics.Raycast(from, direction, out var hit, distance, _coverMask, QueryTriggerInteraction.Ignore) ? hit.distance : distance;

        // ── 처치 보상 ──

        internal void DamageMonster(LanPlayer player, LanMonster monster, float amount, bool blade)
        {
            if (!monster.Hurt(amount * (1f + RageBonus(player, _playerData.rage.damageBonusFractions)))) return;
            player.Kills++;
            _teamKills++;
            _ultimatePoints = Mathf.Min(_playerData.ultimate.maxPoints, _ultimatePoints + PointsPerKill());
            var pickup = _playerData.fleshPickup;
            if (!blade || pickup.itemsPerKill <= 0) return;
            for (int i = 0; i < pickup.itemsPerKill; i++) _flesh.Add((player, Now + pickup.riseSeconds + pickup.travelSeconds));
            _events.Flesh.Add(new LanFlesh { PlayerId = (byte)player.Id, Position = monster.Chest, Count = (byte)pickup.itemsPerKill });
        }

        void CollectFlesh()
        {
            _flesh.RemoveAll(f => f.owner.Downed); // discardIfOwnerDowned
            for (int i = _flesh.Count - 1; i >= 0; i--)
            {
                if (Now < _flesh[i].at) continue;
                _flesh[i].owner.Heal(_playerData.fleshPickup.hpPerItem);
                _flesh.RemoveAt(i);
            }
        }

        // 두 사람이 다 서 있으면 거리 단계 값, 아니면 혼자 남은 값
        float PointsPerKill() => _tier >= 0 && !AnyDowned ? _playerData.teamDistance.tiers[_tier].ultimatePointsPerNormalKill : _playerData.ultimate.soloSurvivorPointsPerNormalKill;

        void UpdateTeamDistance()
        {
            var distance = _playerData.teamDistance;
            if (_players.Count < 2 || distance.tiers.Length == 0)
            {
                _tier = -1;
                return;
            }
            var apart = BattleMath.Flat(_players[0].Position - _players[1].Position).magnitude;
            int Past(float[] thresholds)
            {
                var past = 0;
                foreach (var t in thresholds)
                    if (apart >= t) past++;
                return Mathf.Min(past, distance.tiers.Length - 1);
            }
            if (_tier < 0)
            {
                _tier = _nextTier = Past(distance.initialThresholdsUnits);
                return;
            }
            var outward = Past(distance.outwardThresholdsUnits);
            var inward = Past(distance.inwardThresholdsUnits);
            var next = outward > _tier ? outward : inward < _tier ? inward : _tier;
            if (next != _nextTier) _tierSince = Now;
            _nextTier = next;
            if (Now - _tierSince >= distance.transitionHoldSeconds) _tier = next;
        }

        // 둘 다 서 있으면 거리 단계, 한 명이 쓰러져 있으면 맵 규칙. 상대가 나가 혼자 남으면 그대로 (JSON 에 규칙 없음)
        // 가득 차면 사망이라, 싸우지 않는 동안(시작 대기·카운트다운·클리어 뒤 이동)은 거리로 오르지 않고 내려가기만 함
        void UpdateRage()
        {
            var change = AnyDowned ? _map.downedPolicy.rage.increasePerRealSecond
                : _tier >= 0 ? _playerData.teamDistance.tiers[_tier].rageChangePerSecond : 0f;
            if (!AnyDowned && Phase != LanPhase.Waves && Phase != LanPhase.Objective) change = Mathf.Min(change, 0f);
            foreach (var player in _players) player.Rage = Mathf.Clamp(player.Rage + change * StepSeconds, 0f, _playerData.rage.maxGauge);
        }

        /// <summary>게이지가 가득 찬 사람은 사망하고 전투는 실패합니다 (소생 시간 초과와 같은 사망 확정). 같은 스텝에 소생되면 0 으로 돌아가 살아남음.</summary>
        void RageDeath()
        {
            if (Finished) return;
            var dead = false;
            for (int i = 0; i < _players.Count; i++)
            {
                if (_players[i].Rage < _playerData.rage.maxGauge) continue;
                _players[i].Die();
                dead = true;
            }
            if (dead) Fail(N3.Client.Battle.CharacterMotion.RageDeathReason);
        }

        bool AnyDowned => _players.Exists(p => p.Downed);

        /// <summary>지금 광폭화 단계와 거리 단계로 정해지는 보너스 비율. 쓰러진 동료와의 거리도 셈. 혼자 남으면 거리가 없어 0.</summary>
        internal float RageBonus(LanPlayer player, float[] fractions) =>
            _tier < 0 ? 0f : _playerData.rage.AtStage(player.Rage, fractions) * _playerData.teamDistance.tiers[_tier].rageBonusApplicationFraction;

        internal void UseUltimate()
        {
            var ultimate = _playerData.ultimate;
            if (UltimateActive || _ultimatePoints < ultimate.cost) return;
            _ultimatePoints -= ultimate.cost;
            _ultimateUntil = Now + ultimate.durationRealSeconds;
        }

        // ── 소생 ──

        void UpdateRevive()
        {
            var revive = _playerData.revive;
            foreach (var downed in _players)
            {
                if (!downed.Downed) continue;
                var helped = _players.Exists(p => !p.Downed && p.Interacting && BattleMath.Flat(p.Position - downed.Position).magnitude <= revive.interactionRadiusUnits);
                downed.ReviveDone = helped ? downed.ReviveDone + StepSeconds : 0f;
                if (helped && downed.ReviveDone >= revive.holdSeconds - StepSeconds * 0.5f)
                {
                    downed.Revive(_map.downedPolicy.reviveRageResetTo); // 마감과 같은 스텝이면 소생이 먼저
                }
                else if (Now > downed.ReviveDeadline && !Finished)
                {
                    Fail(N3.Client.Battle.CharacterMotion.ReviveTimeoutReason); // 이 사유 + 소생 시간 0 = 사망 확정 (CharacterMotion.PoseOf)
                }
            }
        }

        // ── 공통 ──

        internal float RandomValue() => (float)_random.NextDouble();

        internal CharacterController CreateBody(string name, float radius, float height, Vector3 center, float skin)
        {
            var body = new GameObject(name) { layer = LayerMask.NameToLayer("Character") }; // 이 레이어끼리는 충돌하지 않음 (몬스터 겹침은 Separate)
            body.transform.SetParent(_stage.Root, false);
            var controller = body.AddComponent<CharacterController>();
            controller.radius = radius;
            controller.height = height;
            controller.center = center;
            controller.skinWidth = skin;
            controller.minMoveDistance = 0f;
            return controller;
        }

        internal static void DestroyBody(CharacterController body)
        {
            if (body == null) return;
            if (Application.isPlaying) Object.Destroy(body.gameObject);
            else Object.DestroyImmediate(body.gameObject);
        }
    }
}
