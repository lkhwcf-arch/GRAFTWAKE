using System.Collections.Generic;
using N3.Client.Battle;
using N3.Shared.Content;
using UnityEngine;

namespace N3.Client.Lan
{
    /// <summary>
    /// 몬스터 한 마리: 등장 경고 → 등장 → 가장 가까운 생존 플레이어 추격 → 공격(근거리 부채꼴·원거리 탄·레이저 광선). 시계는 궁극기 시간 배율을 곱해 쌓습니다.
    /// 규칙은 전용 서버(ServerMonster)와 같습니다. 한쪽을 고치면 다른 쪽도 맞춥니다.
    /// shortcut: 길찾기 없이 곧장 다가가고 벽에서는 미끄러짐, 장애물이 많은 맵이 오면 NavMesh 로 바꿈
    /// </summary>
    public sealed class LanMonster
    {
        // 미터. 수치 JSON 에 없는 값. 겹침·피격 몸통은 앞뒤로 긴 캡슐 (근거리 모델 길이 4.6 폭 3, 원거리 모델 길이 3 폭 1.8)
        const float BodyRadius = 1f, BodyHeight = 2f, SkinWidth = 0.05f;
        internal const float MeleeRadius = 1.3f, RangedRadius = 0.9f;
        const float MeleeHalfLength = 1f, RangedHalfLength = 0.6f;
        internal const float ChargerRadius = 1.4f; // 돌진형 모델 폭 4.1(팔 포함) 길이 2.3
        const float ChargerHalfLength = 0.2f;
        const float Tiny = 0.0001f;
        // 모델이 커서 JSON 의 근거리 거리를 중심에서 재면 플레이어가 몸 안에 들어감 → 몸 앞쪽에서 잼
        internal const float BodyFront = 1.4f;
        const float EmergeSeconds = 1f; // 등장 동작 길이

        public readonly uint Id;
        public readonly MonsterKind Kind;
        /// <summary>압박 스폰. 일반 웨이브 수와 종료 조건에 넣지 않습니다.</summary>
        public readonly bool Pressure;

        readonly LanBattle _battle;
        readonly MonsterBalance.Monster _data;
        readonly MonsterBalance.Common _common;
        readonly CharacterController _body;
        readonly HashSet<LanPlayer> _struck = new HashSet<LanPlayer>(); // 이번 공격에 맞은 플레이어
        LanPlayer _target;
        float _clock, _attackAt = -1f, _readyAt, _compareAt, _fallSpeed;
        bool _fired;
        float _reach, _stopAt, _stunUntil; // 돌진한 거리 또는 뻗은 팔 길이, 돌진이 멈춘 시각(음수 = 달리는 중), 기절이 풀리는 시각
        LanPlayer _held; // 포획형이 붙잡은 사람
        Vector3 _knock; // 이번 스텝 산탄 넉백 합 (ApplyKnock 에서 한 번에)

        internal LanMonster(uint id, MonsterKind kind, bool pressure, LanBattle battle, MonsterBalance balance, Vector3 floor)
        {
            Id = id;
            Kind = kind;
            Pressure = pressure;
            _battle = battle;
            _common = balance.common;
            _data = balance.Find(DataId(kind)) ?? throw new System.InvalidOperationException($"몬스터 수치에 {DataId(kind)} 가 없습니다.");
            Hp = _data.maxHp;
            _readyAt = EmergedAt + _common.postEmergenceAttackDelaySeconds
                + Mathf.Lerp(_data.attack.initialDelayMinSeconds, _data.attack.initialDelayMaxSeconds, battle.RandomValue());
            _body = battle.CreateBody("Monster " + id, BodyRadius, BodyHeight, Vector3.up * (BodyHeight * 0.5f), SkinWidth);
            Place(floor);
        }

        public float Hp { get; private set; }
        public bool Dead { get; private set; }
        public uint AttackCount { get; private set; }
        public bool Ranged => Kind == MonsterKind.Ranged;
        /// <summary>사거리를 몸 가운데에서 재는 종류. 근거리만 몸 앞에서 잼.</summary>
        bool Shooter => Kind != MonsterKind.Melee;
        internal bool Attacking => _attackAt >= 0f;

        internal static string DataId(MonsterKind kind) => kind switch
        {
            MonsterKind.Ranged => "ranged",
            MonsterKind.Laser => "laser",
            MonsterKind.Charger => "charger",
            MonsterKind.Grabber => "grabber",
            _ => "melee",
        };
        internal static MonsterKind KindOf(string dataId) => dataId switch
        {
            "ranged" => MonsterKind.Ranged,
            "laser" => MonsterKind.Laser,
            "charger" => MonsterKind.Charger,
            "grabber" => MonsterKind.Grabber,
            _ => MonsterKind.Melee,
        };
        /// <summary>발밑.</summary>
        public Vector3 Position => _body.transform.position;
        float EmergedAt => _common.spawnWarningSeconds + EmergeSeconds;
        internal bool Invulnerable => _common.invulnerableDuringEmergence && _clock < EmergedAt;
        internal float Radius => Kind == MonsterKind.Charger ? ChargerRadius : Shooter ? RangedRadius : MeleeRadius;
        float HalfLength => Kind == MonsterKind.Charger ? ChargerHalfLength : Shooter ? RangedHalfLength : MeleeHalfLength;
        Vector3 Forward => _body.transform.forward;
        internal Vector3 Back => Position - Forward * HalfLength;
        internal Vector3 Front => Position + Forward * HalfLength;
        internal Vector3 Chest => Position + Vector3.up * LanPlayer.ShotHeight;

        internal void Place(Vector3 floor)
        {
            _body.enabled = false; // 켜진 채로 옮기면 다음 Move 가 예전 자리에서 시작함
            _body.transform.position = floor + Vector3.up * SkinWidth;
            _body.enabled = true;
            _fallSpeed = 0f;
            var player = _battle.Nearest(floor);
            if (player != null) Face(BattleMath.Flat(player.Position - floor));
        }

        void Face(Vector3 direction)
        {
            if (direction.sqrMagnitude > 0.0001f) _body.transform.rotation = Quaternion.LookRotation(direction);
        }

        internal void Remove()
        {
            _held?.Unbind(); // 죽거나 사라지면 바로 해방
            _held = null;
            LanBattle.DestroyBody(_body);
        }

        /// <summary>스폰할 때 고른 사람을 먼저 노림 (포획형).</summary>
        internal void Aim(LanPlayer player) => _target = player;

        internal void Step(float dt)
        {
            _clock += dt;
            if (_clock < _common.spawnWarningSeconds) return;
            var step = Vector3.zero;
            if (_clock >= EmergedAt)
            {
                ChooseTarget();
                if (_target != null && _attackAt >= 0f) step = UpdateAttack(dt);
                else if (_target != null && _clock >= _stunUntil) step = Chase(dt);
            }
            _fallSpeed = _body.isGrounded ? -2f : _fallSpeed + Physics.gravity.y * dt;
            step.y = _fallSpeed * dt;
            _body.Move(step);
        }

        // 공격이 끝날 때까지 대상을 바꾸지 않고, 그 밖에는 일정 간격으로 비교해 확실히 더 가까운 쪽으로만 바꿈
        void ChooseTarget()
        {
            if (_target != null && (_target.Downed || !_battle.Has(_target)))
            {
                _target = null;
                _attackAt = -1f; // 쓰러진 사람을 향한 공격은 취소
                if (_held != null) Release(0f);
            }
            if (_target == null)
            {
                _target = _battle.Nearest(Position);
                return;
            }
            if (_attackAt >= 0f || _clock < _compareAt) return;
            if (Kind == MonsterKind.Grabber) // 처음 노린 사람을 계속 쫓음. 막 풀려난 사람이면 다른 사람으로
            {
                foreach (var player in _battle.Players)
                    if (_target.GrabImmune && !player.Downed && !player.GrabImmune) _target = player;
                return;
            }
            _compareAt = _clock + _common.targetCompareIntervalSeconds;
            var nearest = _battle.Nearest(Position);
            if (Distance(nearest) + _common.targetSwitchAdvantageUnits <= Distance(_target)) _target = nearest;
        }

        float Distance(LanPlayer player) => BattleMath.Flat(player.Position - Position).magnitude;

        Vector3 Chase(float dt)
        {
            var to = BattleMath.Flat(_target.Position - Position);
            var distance = to.magnitude;
            var start = _data.attackStartRangeUnits + (Shooter ? 0f : BodyFront);
            Face(to);
            var sees = !_data.requiresLineOfSight || distance < 0.01f || _battle.ClearDistance(Chest, to / distance, distance) >= distance;
            if (distance <= start + 0.02f && sees) // 아주 짧은 이동은 CharacterController 가 무시해 경계에 걸려 멈출 수 있음
            {
                if (_clock >= _readyAt && (Kind != MonsterKind.Grabber || !_target.GrabImmune && !_battle.Grabbing)) BeginAttack();
                return Vector3.zero;
            }
            if (distance < 0.01f) return Vector3.zero;
            // 사거리 안인데 가려져 있으면 보일 때까지 다가감
            return to / distance * Mathf.Min(_data.moveSpeedUnitsPerSecond * dt, sees ? distance - start : distance);
        }

        void BeginAttack()
        {
            _attackAt = _clock;
            _readyAt = _clock + _data.attack.CycleSeconds;
            _struck.Clear();
            _fired = false;
            _reach = 0f;
            _stopAt = -1f;
            AttackCount++;
        }

        /// <summary>공격을 진행하고, 이번 스텝에 옮길 거리(돌진)를 돌려줍니다.</summary>
        Vector3 UpdateAttack(float dt)
        {
            var attack = _data.attack;
            var elapsed = _clock - _attackAt;
            if (elapsed < attack.TurnSeconds) Face(BattleMath.Flat(_target.Position - Position));
            if (elapsed < attack.WindupSeconds) return Vector3.zero;
            if (attack.kind == "charge") return Charge(attack, dt);
            if (attack.kind == "grab")
            {
                if (_held != null) Hold();
                else Grab(attack, dt);
                return Vector3.zero;
            }
            if (attack.kind == "sector")
            {
                if (!_fired || elapsed <= attack.WindupSeconds + attack.activeSeconds) Bite(attack); // 스텝이 구간을 넘어가도 한 번은 판정함
            }
            else if (!_fired && attack.kind == "instantBeam") _battle.Beam(this, Chest + Forward * BodyFront, Forward, attack);
            else if (!_fired)
            {
                var yaw = _body.transform.eulerAngles.y;
                _battle.Fire(this, Chest + Forward * BodyFront, System.Array.ConvertAll(attack.projectileAnglesDegrees, angle => yaw + angle), attack);
            }
            _fired = true;
            if (elapsed >= attack.WindupSeconds + attack.activeSeconds + attack.recoverySeconds) _attackAt = -1f;
            return Vector3.zero;
        }

        // 고정한 방향으로 달림. 지나간 폭 안의 플레이어마다 한 번 맞고, 사거리 끝이나 벽에서 멈춘 뒤 회복
        Vector3 Charge(MonsterBalance.Attack attack, float dt)
        {
            if (_stopAt >= 0f)
            {
                if (_clock >= _stopAt + attack.recoverySeconds) _attackAt = -1f;
                return Vector3.zero;
            }
            var step = Mathf.Min(attack.speedUnitsPerSecond * dt, attack.rangeUnits - _reach);
            var clear = attack.blockedByCover ? Mathf.Clamp(_battle.ClearDistance(Chest, Forward, step + BodyRadius) - BodyRadius, 0f, step) : step;
            foreach (var player in _battle.Players)
            {
                if (player.Downed || _struck.Contains(player)) continue;
                if (BattleMath.SegmentDistance(Position, Position + Forward * clear, player.Position, player.Position) > attack.radiusUnits + LanPlayer.BodyRadius) continue;
                _struck.Add(player);
                player.Hit(attack.damagePerHit);
            }
            _reach += clear;
            if (clear < step - Tiny || _reach >= attack.rangeUnits - Tiny) _stopAt = _clock;
            return Forward * clear;
        }

        // 팔을 곧게 뻗음. 처음 닿은 사람을 붙잡고, 벽이나 사거리 끝이면 빗나가 기절
        void Grab(MonsterBalance.Attack attack, float dt)
        {
            var tip = Chest + Forward * (BodyFront + _reach);
            var step = Mathf.Min(attack.speedUnitsPerSecond * dt, attack.rangeUnits - _reach);
            var clear = attack.blockedByCover ? _battle.ClearDistance(tip, Forward, step) : step;
            LanPlayer first = null;
            var nearest = float.PositiveInfinity;
            foreach (var player in _battle.Players)
            {
                var along = Vector3.Dot(player.Position - tip, Forward);
                if (!player.CanBeGrabbed || along >= nearest || BattleMath.SegmentDistance(tip, tip + Forward * clear, player.Position, player.Position) > GrabHold.ArmRadius + LanPlayer.BodyRadius) continue;
                nearest = along;
                first = player;
            }
            if (first != null)
            {
                first.Hit(attack.damagePerHit);
                if (first.Downed) _attackAt = -1f;
                else (_held = _target = first).Bind();
                return;
            }
            _reach += clear;
            if (clear < step - Tiny || _reach >= attack.rangeUnits - Tiny) Stun(GrabHold.MissStunSeconds);
        }

        // 붙잡은 뒤: 앞으로 끌어온 다음 시간이 다 되면 피해를 주고 놓음. 끌다가 걸리면 바로 놓음
        void Hold()
        {
            var hold = _held.Hold;
            var now = _battle.Now;
            var alone = _battle.OneStanding;
            if (hold.Escaped(alone)) Release(GrabHold.EscapeStunSeconds);
            else if (hold.Pulling(now))
            {
                if (!_held.Pull(Position + Forward * GrabHold.HoldDistance, hold.PullLeft(now))) Release(0f);
            }
            else if (hold.TimedOut(now, alone))
            {
                var held = _held;
                Release(0f);
                if (!alone) held.Hit(GrabHold.TimeoutDamage, true);
            }
        }

        void Release(float stunSeconds)
        {
            _held.Unbind();
            _held = null;
            Stun(Mathf.Max(stunSeconds, _data.attack.recoverySeconds));
        }

        void Stun(float seconds)
        {
            _attackAt = -1f;
            _stunUntil = _clock + seconds;
        }

        /// <summary>붙잡고 있는 팔. 동료가 여기를 쏘거나 베어 구합니다. shooter 가 붙잡힌 사람이면 false.</summary>
        internal bool Arm(LanPlayer shooter, out Vector3 from, out Vector3 to)
        {
            from = Chest + Forward * BodyFront;
            to = _held?.Hold == null ? from : _held.Chest;
            return _held?.Hold != null && _held != shooter && !Dead;
        }

        internal void HurtArm(float damage, bool blade)
        {
            if (blade) Release(GrabHold.BladeStunSeconds);
            else if (_held.Hold.ArmShot(damage)) Release(GrabHold.ShotStunSeconds);
        }

        // 판정 구간 동안 플레이어마다 한 번
        void Bite(MonsterBalance.Attack attack)
        {
            foreach (var player in _battle.Players)
            {
                if (player.Downed || _struck.Contains(player)) continue;
                if (!BattleMath.InSector(Position, Forward, attack.radiusUnits + BodyFront, attack.arcDegrees, player.Position, player.Position, LanPlayer.BodyRadius)) continue;
                _struck.Add(player);
                player.Hit(attack.damagePerHit);
            }
        }

        /// <summary>피해를 주고, 이번에 죽었으면 true.</summary>
        internal bool Hurt(float amount)
        {
            if (Dead || Invulnerable) return false;
            Hp -= amount;
            return Dead = Hp <= 0f;
        }

        /// <summary>산탄 넉백을 쌓습니다. 같은 스텝의 다른 펠릿이 옮기기 전 자리로 판정되게 바로 옮기지 않습니다. (ServerMonster 와 같음)</summary>
        internal void Knock(Vector3 offset) => _knock += BattleMath.Flat(offset);

        /// <summary>쌓인 넉백을 CharacterController 로 옮겨 벽을 지나지 않습니다. 죽었으면 버림.</summary>
        internal void ApplyKnock()
        {
            if (!Dead && _knock.sqrMagnitude > 0f) _body.Move(_knock);
            _knock = Vector3.zero;
        }

        /// <summary>두 몸통이 겹치면 플레이어에게서 먼 쪽이 비켜섭니다. 가까운 쪽까지 밀면 뒤에서 오는 몬스터가 앞줄을 플레이어 쪽으로 밀어 넣습니다.</summary>
        internal static void Separate(LanMonster a, LanMonster b, Vector3 player, float maxStep)
        {
            var push = BattleMath.Overlap(a.Position, a.Forward, a.Radius, a.HalfLength, b.Position, b.Forward, b.Radius, b.HalfLength);
            if (push == Vector3.zero) return;
            var bYields = (b.Position - player).sqrMagnitude >= (a.Position - player).sqrMagnitude;
            var (far, near) = bYields ? (b, a) : (a, b);
            push = Vector3.ClampMagnitude(bYields ? push : -push, maxStep);
            var before = far.Position;
            far._body.Move(push);
            // 벽에 막혀 못 비킨 만큼은 가까운 쪽이 비켜섬
            var left = BattleMath.Flat(push - (far.Position - before));
            if (left.sqrMagnitude > 0.000001f) near._body.Move(-left);
        }

        internal LanMonsterState ToState() => new LanMonsterState
        {
            Id = Id,
            Kind = Kind,
            X = LanMonsterState.Pack(Position.x),
            Y = LanMonsterState.Pack(Position.y),
            Z = LanMonsterState.Pack(Position.z),
            Yaw = (ushort)(Mathf.RoundToInt(_body.transform.eulerAngles.y) % 360),
            Hp = (ushort)Mathf.CeilToInt(Hp),
            Emerged = _clock >= _common.spawnWarningSeconds,
            AttackCount = AttackCount,
        };
    }
}
