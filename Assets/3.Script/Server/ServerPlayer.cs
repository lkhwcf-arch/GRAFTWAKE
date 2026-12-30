using System;
using System.Collections.Generic;
using N3.Protocol.V1;
using N3.Shared.Content;
using UnityEngine;

namespace N3.Server
{
    /// <summary>
    /// 전투 중인 플레이어 한 명. 클라이언트가 보낸 의도(PlayerInput)를 수치 데이터대로 판정합니다: 이동·대시, 무기 3종, 재장전, 가드, 피해, 쓰러짐.
    /// 규칙은 클라이언트 LAN 판정(LanPlayer)과 같습니다. 한쪽을 고치면 다른 쪽도 맞춥니다.
    /// </summary>
    public sealed class ServerPlayer
    {
        // 미터. 수치 JSON 에 없는 값. 충돌 몸통은 Stage1 씬의 플레이어 큐브와 같음
        internal const float BodyRadius = 0.39f, Height = 1.95f, ShotHeight = 1.3f;
        const float SkinWidth = 0.03f;

        public readonly string Id;
        /// <summary>참가자 순서 (1부터). 시작 위치에 씁니다.</summary>
        public readonly int Index;

        readonly ServerBattle _battle;
        readonly PlayerBalance _data;
        readonly CharacterController _body;
        readonly int[] _ammo;
        readonly HashSet<ServerMonster> _swingHits = new HashSet<ServerMonster>();
        // 마지막 입력
        Vector2 _move;
        bool _fireHeld, _counted;
        uint _fireCount, _reloadCount, _dashCount, _ultimateCount, _slot;
        bool _firePressed, _reloadPressed, _dashPressed, _ultimatePressed, _reloadTried;
        // 상태. 시각은 모두 ServerBattle.Now 기준
        int _weapon;
        float _readyAt, _reloadUntil, _stunUntil, _invulnerableUntil, _staminaSpentAt = -100f, _dashUntil, _dashReadyAt;
        float _swingAt = -100f, _swingSeen, _fallSpeed, _grabImmuneUntil;
        Vector3 _dash;

        internal ServerPlayer(string id, int index, ServerBattle battle, PlayerBalance data, Vector3 floor)
        {
            Id = id;
            Index = index;
            _battle = battle;
            _data = data;
            Hp = data.health.initialHp;
            Stamina = data.stamina.maximum;
            _ammo = Array.ConvertAll(data.weapons, w => w.magazineSize);
            _weapon = Mathf.Max(0, Array.FindIndex(data.weapons, w => w.slot == 1));
            _slot = (uint)Weapon.slot;
            _body = battle.CreateBody("Player " + id, BodyRadius, Height, Vector3.zero, SkinWidth);
            Place(floor);
        }

        public float Hp { get; private set; }
        public float Stamina { get; private set; }
        public float Yaw { get; private set; }
        /// <summary>광폭화 게이지. 공격력·공격 속도 보너스는 ServerBattle.RageBonus.</summary>
        public float Rage { get; internal set; }
        public uint Kills { get; internal set; }
        public uint AttackCount { get; private set; }
        public bool Downed => Hp <= 0f;
        public bool Interacting { get; private set; }
        public bool Reloading => _reloadUntil > 0f;
        public PlayerBalance.Weapon Weapon => _data.weapons[_weapon];
        public int Ammo => _ammo[_weapon];
        /// <summary>몸통 가운데.</summary>
        public Vector3 Position => _body.transform.position;
        internal Vector3 Chest => Position + Vector3.up * (ShotHeight - Height * 0.5f);
        internal Vector3 Forward => ServerMath.Forward(Yaw);
        /// <summary>쓰러진 동안: 이 시각까지 소생이 끝나야 합니다.</summary>
        internal float ReviveDeadline { get; private set; }
        internal float ReviveDone { get; set; }
        /// <summary>포획형에게 붙잡혀 있는 동안의 진행. null 이면 자유로움.</summary>
        internal GrabHold Hold { get; private set; }
        /// <summary>막 풀려나 다시 붙잡히지 않는 동안.</summary>
        internal bool GrabImmune => _battle.Now < _grabImmuneUntil;
        /// <summary>대시 무적으로도 피할 수 있음.</summary>
        internal bool CanBeGrabbed => !Downed && Hold == null && !GrabImmune && _battle.Now >= _invulnerableUntil;

        /// <summary>입력을 받습니다. 누름 횟수가 바뀐 것은 다음 스텝에서 한 번 실행합니다. 유한하지 않은 값이 있으면 통째로 버립니다.
        /// 쓰러진 동안은 누름 횟수 기준만 갱신해 소생 뒤에 다시 실행하지 않습니다.</summary>
        public void Receive(PlayerInput input)
        {
            if (!float.IsFinite(input.MoveX) || !float.IsFinite(input.MoveZ) || !float.IsFinite(input.AimYaw)) return;
            if (!Downed)
            {
                _move = Vector2.ClampMagnitude(new Vector2(input.MoveX, input.MoveZ), 1f);
                Hold?.Press(_move);
                Yaw = Mathf.Repeat(input.AimYaw, 360f);
                _fireHeld = input.Fire;
                Interacting = input.Interact;
                if (input.WeaponSlot != 0) _slot = input.WeaponSlot; // 0: 예전 클라이언트(무기 정보 없음)
            }
            if (_counted && !Downed)
            {
                _firePressed |= input.FireCount != _fireCount;
                _reloadPressed |= input.ReloadCount != _reloadCount;
                _dashPressed |= input.DashCount != _dashCount;
                _ultimatePressed |= input.UltimateCount != _ultimateCount;
            }
            _counted = true;
            _fireCount = input.FireCount;
            _reloadCount = input.ReloadCount;
            _dashCount = input.DashCount;
            _ultimateCount = input.UltimateCount;
        }

        internal void Place(Vector3 floor)
        {
            _body.enabled = false; // 켜진 채로 옮기면 다음 Move 가 예전 자리에서 시작함
            _body.transform.position = floor + Vector3.up * (Height * 0.5f + SkinWidth);
            _body.enabled = true;
            _fallSpeed = 0f;
        }

        /// <summary>다음 스테이지 씬으로 몸통을 옮겨 시작 위치에 세웁니다. 체력·탄·게이지·처치 수는 그대로이고, 하던 동작과 이전 씬에서 받은 입력만 지웁니다.</summary>
        internal void MoveTo(Transform root, Vector3 floor)
        {
            _body.enabled = false;
            _body.transform.SetParent(root, false); // 다른 씬의 부모로 옮기면 물리 씬도 따라감
            Place(floor);
            _move = Vector2.zero;
            _dash = Vector3.zero;
            _dashUntil = 0f;
            Hold = null;
            _swingHits.Clear();
            _counted = false; // 새 화면은 누름 횟수를 0부터 셈: 첫 입력을 기준으로만 씀
            _fireHeld = Interacting = _firePressed = _reloadPressed = _dashPressed = _ultimatePressed = false;
        }

        internal void Remove()
        {
            Hold = null; // 붙잡힌 채 나가면 팔이 없어진 몸을 가리키지 않게
            ServerBattle.DestroyBody(_body);
        }

        internal void Step(float dt)
        {
            var now = _battle.Now;
            if (now - _staminaSpentAt >= _data.stamina.regenDelaySeconds)
                Stamina = Mathf.Min(_data.stamina.maximum, Stamina + _data.stamina.regenPerRealSecond * dt);
            if (Reloading && now >= _reloadUntil)
            {
                _ammo[_weapon] = Weapon.magazineSize;
                _reloadUntil = 0f;
            }
            var velocity = Vector3.zero;
            if (Hold != null) // 붙잡힘: 이동·대시·공격·재장전·교체를 막음 (끌려가는 것은 Pull)
            {
                if (_ultimatePressed) _battle.UseUltimate();
            }
            else if (!Downed)
            {
                Select(Array.FindIndex(_data.weapons, w => w.slot == _slot));
                if (_reloadPressed) Reload();
                if (_ultimatePressed) _battle.UseUltimate();
                if (_firePressed && Reloading) TimeReload(); // 재장전 중 클릭은 공격이 아니라 타이밍 시도
                else if (now >= _stunUntil && (_firePressed || (_fireHeld && Weapon.Automatic))) Attack();
                velocity = Velocity(dt);
            }
            _firePressed = _reloadPressed = _dashPressed = _ultimatePressed = false;
            _fallSpeed = _body.isGrounded ? -2f : _fallSpeed + Physics.gravity.y * dt;
            _body.Move(new Vector3(velocity.x, _fallSpeed, velocity.z) * dt);
            Swing();
        }

        Vector3 Velocity(float dt)
        {
            var now = _battle.Now;
            var direction = new Vector3(_move.x, 0f, _move.y);
            var dash = _data.dash;
            if (_dashPressed && now >= _dashReadyAt && now >= _stunUntil && Stamina >= dash.cost)
            {
                Stamina -= dash.cost;
                _staminaSpentAt = now;
                _dash = (direction.sqrMagnitude > 0f ? direction : Forward).normalized * (dash.distanceUnits / dash.durationSeconds);
                _dashUntil = now + dash.durationSeconds;
                _dashReadyAt = _dashUntil + dash.cooldownAfterEndSeconds;
                _invulnerableUntil = Mathf.Max(_invulnerableUntil, now + dash.invulnerabilitySeconds);
            }
            // 마지막 스텝은 남은 시간만큼만 움직여 대시 거리가 데이터와 같음
            if (now < _dashUntil) return _dash * Mathf.Min(1f, (_dashUntil - now) / dt);
            if (now < _stunUntil) return Vector3.zero;
            var speed = _data.movement.baseSpeedUnitsPerSecond * (Reloading ? _data.movement.reloadMovementMultiplier : 1f);
            if (now < _readyAt) speed *= _data.movement.attackingMovementMultiplier;
            return direction * speed;
        }

        void Select(int index)
        {
            if (index < 0 || index == _weapon) return;
            _weapon = index;
            _reloadUntil = 0f; // 바꾸면 재장전 취소 (JSON 에 규칙 없음)
            _swingAt = -100f;
            _readyAt = Mathf.Max(_readyAt, _battle.Now + _data.weaponSwitchSeconds); // 바꿔도 남은 공격 대기는 줄지 않음 (쏘고 바꿔 다시 바꾸는 연사 방지)
        }

        void Reload()
        {
            if (Weapon.IsBlade || Reloading || Ammo >= Weapon.magazineSize) return;
            _reloadUntil = _battle.Now + Weapon.reloadSeconds;
            _reloadTried = false;
        }

        // 타이밍 재장전 (ActiveReload): 한 번만 시도, 성공하면 바로 가득
        void TimeReload()
        {
            if (_reloadTried) return;
            var elapsed = Weapon.reloadSeconds - (_reloadUntil - _battle.Now);
            var result = ActiveReload.Judge(elapsed, Weapon.reloadSeconds, ActiveReload.EarlySlack, ActiveReload.LateSlack);
            _reloadTried = result != ActiveReload.Result.Ignored;
            if (result != ActiveReload.Result.Perfect) return;
            _ammo[_weapon] = Weapon.magazineSize;
            _reloadUntil = 0f;
        }

        void Attack()
        {
            var now = _battle.Now;
            if (now < _readyAt || Reloading) return;
            if (!Weapon.IsBlade && Ammo <= 0)
            {
                Reload(); // 빈 탄창에서 쏘면 재장전 (JSON 에 규칙 없음)
                return;
            }
            // 스텝 간격 때문에 연사가 느려지지 않게 직전 예정 시각에서 이어 셈
            _readyAt = Mathf.Max(_readyAt, now - ServerBattle.StepSeconds) + Weapon.attackIntervalSeconds / (1f + _battle.RageBonus(this, _data.rage.attackSpeedBonusFractions));
            AttackCount++;
            if (Weapon.IsBlade)
            {
                _swingAt = now;
                _swingSeen = 0f;
                _swingHits.Clear();
                return;
            }
            _ammo[_weapon]--;
            var yaws = new float[Weapon.Pellets];
            for (int i = 0; i < yaws.Length; i++)
                yaws[i] = Yaw + (yaws.Length > 1 ? Mathf.Lerp(-0.5f, 0.5f, i / (yaws.Length - 1f)) * Weapon.spreadFullAngleDegrees : 0f);
            _battle.Fire(this, yaws);
            if (Ammo <= 0) Reload(); // 마지막 탄: 발사(탄·공격 수)는 그대로 두고 추가 입력 없이 바로 재장전. 타이밍 클릭은 다음 스텝부터의 새 누름만
        }

        // 판정 구간 동안 몬스터마다 한 번. 스텝이 구간을 건너뛰지 않게 지난 스텝부터의 구간으로 봄
        void Swing()
        {
            var blade = Weapon;
            var elapsed = _battle.Now - _swingAt;
            if (!blade.IsBlade || _swingSeen > blade.damageEndSeconds || elapsed > blade.attackIntervalSeconds) return;
            if (elapsed >= blade.damageStartSeconds)
                foreach (var monster in _battle.Monsters)
                {
                    if (monster.Arm(this, out var arm, out var hand) && ServerMath.InSector(Position, Forward, blade.radiusUnits, blade.arcDegrees, arm, hand, GrabHold.ArmRadius)) monster.HurtArm(blade.damagePerSwing, true);
                    if (monster.Dead || _swingHits.Contains(monster)) continue;
                    if (!ServerMath.InSector(Position, Forward, blade.radiusUnits, blade.arcDegrees, monster.Back, monster.Front, monster.Radius)) continue;
                    _swingHits.Add(monster);
                    _battle.DamageMonster(this, monster, blade.damagePerSwing, true);
                }
            _swingSeen = elapsed;
        }

        internal bool Guards(Vector3 point)
        {
            var blade = Weapon;
            var elapsed = _battle.Now - _swingAt;
            if (Downed || !blade.IsBlade || elapsed < blade.guardStartSeconds || elapsed > blade.guardEndSeconds) return false;
            return ServerMath.InSector(Position, Forward, blade.guardRadiusUnits, blade.guardArcDegrees, point, point, 0.2f);
        }

        /// <summary>붙잡힘: 하던 동작을 끊고, 끌려가는 동안과 도착 직후에는 무적.</summary>
        internal void Bind()
        {
            Hold = new GrabHold(_battle.Now, _move);
            _reloadUntil = _dashUntil = 0f;
            _swingAt = -100f;
            _invulnerableUntil = Mathf.Max(_invulnerableUntil, _battle.Now + GrabHold.PullSeconds + GrabHold.ArrivalInvulnerableSeconds);
        }

        internal void Unbind()
        {
            Hold = null;
            _move = Vector2.zero; // 번갈아 누르던 방향으로 걷지 않게
            _invulnerableUntil = Mathf.Max(_invulnerableUntil, _battle.Now + GrabHold.ReleaseInvulnerableSeconds);
            _grabImmuneUntil = _battle.Now + GrabHold.RecaptureImmunitySeconds;
        }

        /// <summary>goal 로 seconds 안에 닿게 한 스텝 끌려감. 벽에 걸리거나 앞에 바닥이 없으면 false.</summary>
        internal bool Pull(Vector3 goal, float seconds)
        {
            var step = ServerMath.Flat(goal - Position) * Mathf.Min(1f, ServerBattle.StepSeconds / Mathf.Max(ServerBattle.StepSeconds, seconds));
            if (!_battle.HasFloor(Position + step)) return false;
            var before = Position;
            _body.Move(step);
            return ServerMath.Flat(Position - before).magnitude >= step.magnitude * 0.5f - 0.001f;
        }

        /// <param name="certain">무적과 상관없이 맞음 (속박 시간 초과)</param>
        internal void Hit(float amount, bool certain = false)
        {
            var now = _battle.Now;
            if (Downed || !certain && now < _invulnerableUntil) return;
            var health = _data.health;
            Hp = Mathf.Max(0f, Hp - Mathf.Max(0f, amount * health.incomingDamageMultiplier - health.defense));
            _invulnerableUntil = Mathf.Max(certain ? _invulnerableUntil : 0f, now + health.hitInvulnerabilitySeconds);
            _stunUntil = now + health.hitStunSeconds;
            if (Downed) Down(_battle.ReviveWindowSeconds);
        }

        /// <summary>광폭화 게이지가 가득 참: 무적과 상관없이 바로 사망. 소생할 시간이 없음.</summary>
        internal void Die()
        {
            Hp = 0f;
            Down(0f);
        }

        // 진행·예약 중인 행동을 모두 취소 (누름 횟수 기준은 유지)
        void Down(float reviveSeconds)
        {
            _reloadUntil = _dashUntil = 0f;
            _swingAt = -100f;
            Hold = null;
            _move = Vector2.zero;
            _fireHeld = Interacting = false;
            _firePressed = _reloadPressed = _dashPressed = _ultimatePressed = false;
            _slot = (uint)Weapon.slot;
            ReviveDone = 0f;
            ReviveDeadline = _battle.Now + reviveSeconds;
        }

        internal void Heal(float amount)
        {
            if (!Downed) Hp = Mathf.Min(_data.health.maxHp, Hp + amount);
        }

        internal void Revive(float rage)
        {
            var revive = _data.revive;
            Rage = rage;
            Hp = Mathf.Min(_data.health.maxHp, revive.restoredHp);
            Stamina = Mathf.Max(Stamina, revive.minimumDashChargesWorthOfStamina * _data.dash.cost);
            _invulnerableUntil = _battle.Now + revive.invulnerabilitySeconds;
        }

        internal PlayerState ToState() => new PlayerState
        {
            PlayerId = Id,
            Position = ServerMath.ToVec3(Position),
            Yaw = Yaw,
            Hp = Hp,
            Stamina = Stamina,
            WeaponSlot = (uint)Mathf.Max(0, Weapon.slot),
            Ammo = (uint)Mathf.Max(0, Ammo),
            Reloading = Reloading,
            AttackCount = AttackCount,
            Kills = Kills,
            // shortcut: PlayerState 에 붙잡힘 필드가 없어 서 있는 동안(hp > 0)은 소생 두 값에 남은 속박 시간과 탈출 누름 수를 실음, N3 proto 에 필드가 생기면 옮김
            ReviveSecondsLeft = Downed ? Mathf.Max(0f, ReviveDeadline - _battle.Now) : Hold != null ? Mathf.Max(0.01f, Hold.SecondsLeft(_battle.Now, _battle.OneStanding)) : 0f,
            ReviveSecondsDone = Downed ? ReviveDone : Hold?.Presses ?? 0f,
            Rage = Rage,
        };
    }
}
