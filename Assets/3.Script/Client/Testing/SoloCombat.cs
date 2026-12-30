#if UNITY_EDITOR
using System.Collections.Generic;
using N3.Client.Battle;
using N3.Client.View;
using N3.Shared.Content;
using UnityEngine;
using UnityEngine.InputSystem;

namespace N3.Client.Testing
{
    /// <summary>
    /// Temporary local test only. 플레이어 수치 JSON 대로 움직이는 1인 테스트 전투: 체력, 스태미나·대시, 무기 3종, 가드, 살점 회복, 궁극기.
    /// 팀원이 있어야 하는 값(소생, 팀 거리, 분노)은 쓰지 않습니다. 서버 판정이 생기면 SoloTestRunner 와 함께 지웁니다.
    /// 조작: 마우스 왼쪽 공격(재장전 중에는 타이밍 재장전), R 재장전, 왼쪽 Shift 대시, Q 궁극기, 1~3 무기(JSON slot).
    /// </summary>
    sealed class SoloPlayer : MonoBehaviour
    {
        internal const float BodyRadius = 0.4f, ShotHeight = 1.3f; // 미터. JSON 에 없는 값
        const float ShotgunKnockback = 1.2f; // 산탄 한 발 펠릿 전부의 넉백 합 (LanBattle·ServerBattle 과 같음)
        const float ShotFlightMin = 300f, ShotFlightMargin = 50f; // 플레이어 탄 유한 비행 한도 (LanBattle·ServerBattle 과 같음). rangeUnits 는 피해 감쇠 기준만

        sealed class Shot
        {
            internal Vector3 Position, Direction, Offset; // Offset: 보이는 탄만 총구에서 출발 (ShotTrail)
            internal float Speed, Radius, Range, Travelled, Damage, Join;
            internal PlayerBalance.Weapon Weapon; // null 이면 몬스터 탄
            internal bool Blockable;
            internal GameObject Orb; // 몬스터 탄 모습 (OrbPool). 없으면 단색 구
            internal LineRenderer Trail; // 플레이어 탄 선 (BulletTrails). 없으면 단색 구
        }

        internal PlayerBalance Data { get; private set; }
        internal float Hp { get; private set; }
        internal float Stamina { get; private set; }
        internal float UltimatePoints { get; private set; }
        internal bool Downed => Hp <= 0f;
        /// <summary>연출 미리보기 쓰러짐 (실제 HP 와 무관). 복귀 버튼이 끔.</summary>
        internal bool Held { get; set; }
        /// <summary>쓰러진 동안(실제·미리보기)과 스테이지 준비 확인 전(TestCubeWasdMover.StageReady) 이동·조준·대시·공격·재장전·교체·궁극기·상호작용 모두 막음.</summary>
        internal bool CanAct => !Downed && !Held && Hold == null && (!_mover || _mover.StageReady);
        /// <summary>스태미나를 빼고 지금 대시를 받는지 (Velocity 의 조건 그대로: 대시 중·후딜·경직이면 false). HUD 대시 칸 잠금.</summary>
        internal bool CanDash => CanAct && Time.time >= _dashReadyAt && Time.time >= _stunUntil;
        /// <summary>포획형에게 붙잡혀 있는 동안의 진행 (GrabHold). null 이면 자유로움.</summary>
        internal GrabHold Hold { get; private set; }
        internal bool GrabImmune => Time.time < _grabImmuneUntil;
        internal bool CanBeGrabbed => !Downed && !Held && Hold == null && !GrabImmune && Time.time >= _invulnerableUntil;
        /// <summary>붙잡힌 동안 다음에 누를 키.</summary>
        internal string NextEscape => _escape == 0 ? "A 또는 D" : _escape < 0 ? "D" : "A";
        internal bool UltimateActive => Time.unscaledTime < _ultimateUntil;
        internal float UltimateLeft => Mathf.Max(0f, _ultimateUntil - Time.unscaledTime);
        /// <summary>내 공격이 몬스터에 실제로 맞은 횟수 (카메라 타격 흔들림).</summary>
        internal uint HitsLanded { get; private set; }
        internal PlayerBalance.Weapon Weapon => Data.weapons[_weapon];
        internal int Ammo => _ammo[_weapon];
        internal bool Reloading => _reloadUntil > Time.time;
        /// <summary>재장전 게이지 (Time.time 기준). 1인은 이 클릭 결과가 곧 판정.</summary>
        internal readonly ReloadTimer ReloadTimer = new ReloadTimer();
        // 시험 기록
        internal int Kills { get; private set; }
        internal uint Attacks { get; private set; } // 카메라 타격 흔들림을 공격당 한 번으로 (산탄 여러 마리 처치)
        internal int HitsTaken { get; private set; }
        internal int Guarded { get; private set; }
        internal float DamageDealt { get; private set; }
        internal float DamageTaken { get; private set; }
        internal float Healed { get; private set; }

        readonly List<Shot> _shots = new List<Shot>();
        readonly List<(Vector3 from, float born)> _flesh = new List<(Vector3, float)>();
        readonly HashSet<SoloMonster> _swingHits = new HashSet<SoloMonster>();
        List<SoloMonster> _monsters;
        PlayerWeapons _visual;
        WeaponCursor _cursor;
        TestCubeWasdMover _mover;
        Mesh _ball;
        Material _playerShot, _monsterShot, _fleshBall;
        OrbPool _orbs;
        BulletTrails _trails;
        int[] _ammo;
        int _weapon;
        float _readyAt, _reloadUntil, _stunUntil, _invulnerableUntil, _staminaSpentAt = -100f, _dashUntil, _dashReadyAt, _ultimateUntil;
        float _swingAt = -100f, _swingSeen, _grabImmuneUntil;
        int _escape; // 붙잡힌 동안 마지막으로 누른 쪽 (-1 = A, 1 = D, 0 = 아직)
        Vector3 _dash;
        bool _fireHeld = true; // 막힌 동안(로딩·쓰러짐) 누르고 있던 왼쪽 클릭: 한 번 뗄 때까지 무시

        internal void Init(PlayerBalance data, List<SoloMonster> monsters)
        {
            Data = data;
            _monsters = monsters;
            Hp = data.health.initialHp;
            Stamina = data.stamina.maximum;
            _ammo = System.Array.ConvertAll(data.weapons, w => w.magazineSize);
            _visual = GetComponentInChildren<PlayerWeapons>();
            _cursor = GetComponent<WeaponCursor>();
            _mover = GetComponent<TestCubeWasdMover>();
            var sphere = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            _ball = sphere.GetComponent<MeshFilter>().sharedMesh;
            Destroy(sphere);
            var shader = Shader.Find("Universal Render Pipeline/Unlit");
            _playerShot = new Material(shader) { color = new Color(1f, 0.85f, 0.3f) };
            _monsterShot = new Material(shader) { color = new Color(1f, 0.2f, 0.15f) };
            _fleshBall = new Material(shader) { color = new Color(0.8f, 0.1f, 0.35f) };
            _orbs = new OrbPool(null, BattleAssets.Get.monsterOrb); // 플레이어 몸 밖: 피격 점멸(HitFlash)이 붉게 칠하지 않게
            _trails = new BulletTrails(null, BattleAssets.Get.gunTrail);
            var first = System.Array.FindIndex(data.weapons, w => w.slot == 1);
            _weapon = Mathf.Max(0, first);
            Show(Weapon, 0f);
        }

        void OnDestroy()
        {
            Destroy(_playerShot);
            Destroy(_monsterShot);
            Destroy(_fleshBall);
            _orbs?.Dispose();
            _trails?.Dispose();
            SoloMonster.TimeScale = 1f;
        }

        void OnEnable() => Visible(true);
        void OnDisable() => Visible(false);

        void Visible(bool on)
        {
            _orbs?.Visible(on);
            _trails?.Visible(on);
        }

        /// <summary>입력 방향(길이 0~1)을 이번 프레임 속도로. TestCubeWasdMover 가 부릅니다.</summary>
        internal Vector3 Velocity(Vector3 direction)
        {
            if (!CanAct) return Vector3.zero;
            var keys = Keyboard.current;
            var dash = Data.dash;
            if (keys != null && keys.leftShiftKey.wasPressedThisFrame && Time.time >= _dashReadyAt && Time.time >= _stunUntil && Stamina >= dash.cost)
            {
                Stamina -= dash.cost;
                _staminaSpentAt = Time.unscaledTime;
                _dash = (direction.sqrMagnitude > 0f ? direction : transform.forward).normalized * (dash.distanceUnits / dash.durationSeconds);
                _dashUntil = Time.time + dash.durationSeconds;
                _dashReadyAt = _dashUntil + dash.cooldownAfterEndSeconds;
                _invulnerableUntil = Mathf.Max(_invulnerableUntil, Time.time + dash.invulnerabilitySeconds);
                BattleFx.Dash(transform, Chest(transform) - Vector3.up * ShotHeight, _dash); // 받아들여진 대시만 (발 위치)
            }
            // 마지막 프레임은 남은 시간만큼만 움직여 프레임률과 상관없이 거리가 같음
            if (Time.time < _dashUntil) return _dash * Mathf.Min(1f, (_dashUntil - Time.time) / Time.deltaTime);
            if (Time.time < _stunUntil) return Vector3.zero;
            var speed = Data.movement.baseSpeedUnitsPerSecond * (Reloading ? Data.movement.reloadMovementMultiplier : 1f);
            if (Time.time < _readyAt) speed *= Data.movement.attackingMovementMultiplier;
            return direction * speed;
        }

        void Update()
        {
            if (Time.unscaledTime - _staminaSpentAt >= Data.stamina.regenDelaySeconds)
                Stamina = Mathf.Min(Data.stamina.maximum, Stamina + Data.stamina.regenPerRealSecond * Time.unscaledDeltaTime);
            SoloMonster.TimeScale = UltimateActive ? Data.ultimate.monsterTimeScale : 1f;
            if (Hold != null) ReadEscape();
            if (!CanAct) Freeze();
            if (_reloadUntil > 0f && Time.time >= _reloadUntil) FinishReload();
            if (CanAct) ReadInput();
            Swing();
            MoveShots();
            CollectFlesh();
        }

        void ReadEscape()
        {
            var keys = Keyboard.current;
            if (keys == null) return;
            if (keys.aKey.wasPressedThisFrame) Hold.Press(Vector2.right * (_escape = -1));
            if (keys.dKey.wasPressedThisFrame) Hold.Press(Vector2.right * (_escape = 1));
            if (keys.qKey.wasPressedThisFrame) UseUltimate();
        }

        internal void Bind()
        {
            Hold = new GrabHold(Time.time, Vector2.zero);
            _escape = 0;
            _invulnerableUntil = Mathf.Max(_invulnerableUntil, Time.time + GrabHold.PullSeconds + GrabHold.ArrivalInvulnerableSeconds);
        }

        internal void Unbind()
        {
            Hold = null;
            _invulnerableUntil = Mathf.Max(_invulnerableUntil, Time.time + GrabHold.ReleaseInvulnerableSeconds);
            _grabImmuneUntil = Time.time + GrabHold.RecaptureImmunitySeconds;
        }

        /// <summary>goal 로 seconds 안에 닿게 이번 프레임만큼 끌려감. 벽에 걸리거나 앞에 바닥이 없으면 false.</summary>
        internal bool Pull(Vector3 goal, float seconds)
        {
            var step = BattleMath.Flat(goal - transform.position) * Mathf.Min(1f, Time.deltaTime / Mathf.Max(0.001f, seconds));
            if (!Physics.Raycast(transform.position + step, Vector3.down, 3f, BattleMath.CoverMask, QueryTriggerInteraction.Ignore)) return false;
            var before = transform.position;
            GetComponent<CharacterController>().Move(step);
            return BattleMath.Flat(transform.position - before).magnitude >= step.magnitude * 0.5f - 0.001f;
        }

        // 진행 중인 대시·베기·재장전을 끊음 (쓰러진 뒤 이어지지 않게)
        void Freeze()
        {
            _fireHeld = true;
            _dashUntil = 0f;
            _swingAt = -100f;
            if (_reloadUntil <= 0f) return;
            _reloadUntil = 0f;
            ReloadTimer.End(Time.time);
            if (_visual) _visual.StopReload();
        }

        void ReadInput()
        {
            var keys = Keyboard.current;
            var mouse = Mouse.current;
            if (keys != null)
            {
                for (int i = 0; i < Data.weapons.Length; i++)
                {
                    var slot = Data.weapons[i].slot;
                    if (slot >= 1 && slot <= 9 && keys[Key.Digit1 + (slot - 1)].wasPressedThisFrame) Select(i);
                }
                if (keys.rKey.wasPressedThisFrame) Reload();
                if (keys.qKey.wasPressedThisFrame) UseUltimate();
            }
            _fireHeld &= mouse != null && mouse.leftButton.isPressed;
            if (mouse == null || Time.time < _stunUntil) return;
            var pointer = mouse.position.ReadValue();
            if (SoloTestRunner.PanelRect.Contains(new Vector2(pointer.x, Screen.height - pointer.y))) return; // 테스트 패널 위 클릭 (GUI 좌표는 위가 0)
            if (!_fireHeld && Reloading && mouse.leftButton.wasPressedThisFrame)
            {
                TimeReload();
                return;
            }
            if (!_fireHeld && (Weapon.Automatic ? mouse.leftButton.isPressed : mouse.leftButton.wasPressedThisFrame)) Attack();
        }

        internal void Select(int index)
        {
            if (!CanAct || index == _weapon) return;
            _weapon = index;
            _reloadUntil = 0f; // 바꾸면 재장전 취소 (JSON 에 규칙 없음)
            ReloadTimer.End(Time.time);
            _swingAt = -100f;
            _readyAt = Mathf.Max(_readyAt, Time.time + Data.weaponSwitchSeconds); // 바꿔도 남은 공격 대기는 줄지 않음 (쏘고 바꿔 다시 바꾸는 연사 방지)
            Show(Weapon, Data.weaponSwitchSeconds);
        }

        void Show(PlayerBalance.Weapon weapon, float seconds)
        {
            if (_visual != null && System.Enum.TryParse(weapon.id, true, out PlayerWeapons.Kind kind)) _visual.Equip(kind, seconds);
        }

        internal void Reload()
        {
            if (!CanAct || Weapon.IsBlade || Reloading || Ammo >= Weapon.magazineSize) return;
            _reloadUntil = Time.time + Weapon.reloadSeconds;
            ReloadTimer.Begin(Time.time, Weapon.reloadSeconds);
            if (_visual) _visual.Reload(Weapon.reloadSeconds);
        }

        void FinishReload()
        {
            _ammo[_weapon] = Weapon.magazineSize;
            _reloadUntil = 0f;
            ReloadTimer.End(Time.time);
        }

        /// <summary>재장전 중 클릭: 성공 구간이면 바로 끝냄 (ActiveReload).</summary>
        internal void TimeReload()
        {
            if (ReloadTimer.Click(Time.time) != ActiveReload.Result.Perfect) return;
            FinishReload();
            if (_visual) _visual.StopReload();
        }

        internal void UseUltimate()
        {
            if (!CanAct && Hold == null || UltimateActive || UltimatePoints < Data.ultimate.cost) return;
            UltimatePoints -= Data.ultimate.cost;
            _ultimateUntil = Time.unscaledTime + Data.ultimate.durationRealSeconds;
        }

        internal void Attack()
        {
            if (!CanAct || Time.time < _readyAt || Reloading) return;
            if (!Weapon.IsBlade && Ammo <= 0)
            {
                Reload(); // 빈 탄창에서 쏘면 재장전 (JSON 에 규칙 없음)
                return;
            }
            // 프레임 간격 때문에 연사가 느려지지 않게 직전 예정 시각에서 이어 셈
            _readyAt = Mathf.Max(_readyAt, Time.time - Time.deltaTime) + Weapon.attackIntervalSeconds;
            Attacks++;
            if (_cursor) _cursor.Kick();
            if (Weapon.IsBlade)
            {
                _swingAt = Time.time;
                _swingSeen = 0f;
                _swingHits.Clear();
                BattleFx.Slash(Chest(transform), transform.forward, Weapon.radiusUnits);
                if (_visual) _visual.Swing();
                return;
            }
            _ammo[_weapon]--;
            var origin = Chest(transform);
            Vector3? muzzle = null;
            if (_visual != null && _visual.TryGetMuzzle(out var tip))
            {
                muzzle = tip;
                BattleFx.Shoot(tip, transform.forward, Weapon.Pellets > 1, _visual.transform);
            }
            if (_visual) _visual.Recoil();
            var range = ShotFlightMin;
            var firstShot = _shots.Count;
            for (int i = 0; i < Weapon.Pellets; i++)
            {
                var angle = Weapon.Pellets > 1 ? Mathf.Lerp(-0.5f, 0.5f, i / (Weapon.Pellets - 1f)) * Weapon.spreadFullAngleDegrees : 0f;
                var direction = Quaternion.AngleAxis(angle, Vector3.up) * transform.forward;
                var wall = BattleMath.ClearDistance(origin, direction, float.PositiveInfinity); // 이 방향 맵의 첫 벽 (없으면 무한)
                var (offset, join) = ShotTrail.Start(origin, direction, muzzle, wall);
                if (!float.IsInfinity(wall)) range = Mathf.Max(range, wall + ShotFlightMargin);
                _shots.Add(new Shot
                {
                    Position = origin, Direction = direction, Offset = offset, Join = join,
                    Speed = Weapon.projectileSpeedUnitsPerSecond, Weapon = Weapon, Trail = _trails?.Take(),
                });
            }
            for (int i = firstShot; i < _shots.Count; i++) _shots[i].Range = range; // 펠릿 모두 같은 유한 비행 한도 (가장 먼 벽 + 여유)
            if (Ammo <= 0) Reload(); // 마지막 탄: 발사 연출·탄은 그대로 두고 추가 입력 없이 바로 재장전 (LanPlayer 와 같음)
        }

        // 발 높이 + 가슴 높이. 플레이어와 몬스터는 기준점 높이가 달라 콜라이더 바닥을 씀
        internal static Vector3 Chest(Transform body)
        {
            var p = body.position;
            p.y = body.GetComponent<CharacterController>().bounds.min.y + ShotHeight;
            return p;
        }

        void Swing()
        {
            var blade = Weapon;
            var elapsed = Time.time - _swingAt;
            if (!blade.IsBlade || _swingSeen > blade.damageEndSeconds || elapsed > blade.attackIntervalSeconds) return;
            // 프레임이 길어도 판정 구간을 건너뛰지 않게 지난 프레임부터의 구간으로 봄
            if (elapsed >= blade.damageStartSeconds)
                foreach (var monster in _monsters)
                {
                    if (!monster || monster.Dead || _swingHits.Contains(monster)) continue;
                    var (a, b) = monster.Body;
                    if (!BattleMath.InSector(transform.position, transform.forward, blade.radiusUnits, blade.arcDegrees, a, b, monster.Radius)) continue;
                    _swingHits.Add(monster);
                    Damage(monster, blade.damagePerSwing, true);
                }
            _swingSeen = elapsed;
        }

        bool Guards(Vector3 point)
        {
            var blade = Weapon;
            var elapsed = Time.time - _swingAt;
            if (!blade.IsBlade || elapsed < blade.guardStartSeconds || elapsed > blade.guardEndSeconds) return false;
            return BattleMath.InSector(transform.position, transform.forward, blade.guardRadiusUnits, blade.guardArcDegrees, point, point, 0.2f);
        }

        internal void AddMonsterShot(Vector3 origin, Vector3 direction, MonsterBalance.Attack attack) => _shots.Add(new Shot
        {
            Position = origin, Direction = direction, Speed = attack.speedUnitsPerSecond, Radius = attack.radiusUnits, Range = attack.rangeUnits,
            Damage = attack.damagePerProjectile, Blockable = attack.blockableByBlade, Orb = _orbs?.Take(origin, direction),
        });

        void MoveShots()
        {
            for (int i = _shots.Count - 1; i >= 0; i--)
            {
                var shot = _shots[i];
                if (!Advance(shot))
                {
                    _orbs?.Give(shot.Orb);
                    _trails?.Give(shot.Trail);
                    _shots.RemoveAt(i);
                    continue;
                }
                var at = ShotTrail.At(shot.Position, shot.Offset, shot.Travelled, shot.Join);
                if (shot.Orb) shot.Orb.transform.position = at;
                else if (shot.Trail) _trails.Show(shot.Trail, shot.Position, shot.Direction, shot.Offset, shot.Travelled, shot.Join);
                else Graphics.DrawMesh(_ball, Matrix4x4.TRS(at, Quaternion.identity, Vector3.one * (shot.Weapon == null ? 0.3f : 0.12f)),
                    shot.Weapon == null ? _monsterShot : _playerShot, 0);
            }
            foreach (var monster in _monsters) if (monster) monster.ApplyKnock(); // 이번 프레임 펠릿 판정이 다 끝난 뒤 한 번에
        }

        bool Advance(Shot shot)
        {
            var dt = Time.deltaTime * (shot.Weapon == null ? SoloMonster.TimeScale : 1f);
            var step = Mathf.Min(shot.Speed * dt, shot.Range - shot.Travelled);
            // 플레이어 탄은 조금 더 멀리 봐서 스텝 끝에 딱 붙은 벽(clear == step)도 벽으로 침. 몬스터 탄은 그대로
            var far = shot.Weapon != null ? step + 0.0001f : step;
            var reach = BattleMath.ClearDistance(shot.Position, shot.Direction, far);
            var clear = Mathf.Min(reach, step);
            var wall = shot.Weapon != null ? reach < far : clear < step - 0.0001f;
            var next = shot.Position + shot.Direction * clear;
            if (shot.Weapon == null)
            {
                if (shot.Blockable && Guards(next))
                {
                    Guarded++;
                    BattleFx.Spark(next, -shot.Direction);
                    return false;
                }
                if (BattleMath.SegmentDistance(shot.Position, next, transform.position, transform.position) <= shot.Radius + BodyRadius)
                {
                    Hit(shot.Damage);
                    return false;
                }
            }
            else
            {
                SoloMonster first = null;
                var nearest = float.PositiveInfinity;
                foreach (var monster in _monsters)
                {
                    if (!monster || monster.Dead || monster.Invulnerable) continue;
                    var (a, b) = monster.Body;
                    if (BattleMath.SegmentDistance(shot.Position, next, a, b) > monster.Radius) continue;
                    var along = Vector3.Dot(monster.transform.position - shot.Position, shot.Direction);
                    if (along < 0f || along >= nearest) continue; // 등 뒤에 붙은 몬스터는 안 맞음
                    nearest = along;
                    first = monster;
                }
                if (first)
                {
                    Damage(first, shot.Weapon.DamageAt(shot.Travelled + Mathf.Clamp(nearest - first.Radius, 0f, clear)), false);
                    if (shot.Weapon.Pellets > 1) first.Knock(shot.Direction * (ShotgunKnockback / shot.Weapon.Pellets)); // 산탄만, 맞은 방향으로
                    return false;
                }
                if (wall) BattleFx.GunHit(shot.Position, shot.Direction, far); // 맵에 막힘 (비행 한도 끝은 step 이 이미 짧음)
            }
            shot.Position = next;
            shot.Travelled += clear;
            return !wall && shot.Travelled < shot.Range - 0.0001f;
        }

        void Damage(SoloMonster monster, float amount, bool blade)
        {
            if (monster.Invulnerable) return;
            HitsLanded++;
            monster.ShowHit(transform.position, amount > 0f);
            DamageDealt += Mathf.Min(amount, monster.Hp);
            if (!monster.Hurt(amount)) return;
            Kills++;
            UltimatePoints = Mathf.Min(Data.ultimate.maxPoints, UltimatePoints + Data.ultimate.soloSurvivorPointsPerNormalKill);
            if (!blade) return;
            for (int i = 0; i < Data.fleshPickup.itemsPerKill; i++) _flesh.Add((Chest(monster.transform), Time.time));
        }

        internal void Hit(float amount)
        {
            if (Downed || Time.time < _invulnerableUntil) return;
            var health = Data.health;
            amount = Mathf.Max(0f, amount * health.incomingDamageMultiplier - health.defense);
            Hp = Mathf.Max(0f, Hp - amount);
            DamageTaken += amount;
            HitsTaken++;
            BattleFx.Spark(Chest(transform), transform.forward, 0.8f);
            if (amount > 0f)
            {
                HitFlash.Play(gameObject);
                BattleFx.CreatureHit(Chest(transform), transform.forward, 0.5f); // 쓰러진 피해도 이 한 번만
            }
            _invulnerableUntil = Time.time + health.hitInvulnerabilitySeconds;
            _stunUntil = Time.time + health.hitStunSeconds;
            if (!Downed)
            {
                if (amount > 0f && _mover) _mover.ShowHit();
                return;
            }
            _flesh.Clear(); // discardIfOwnerDowned
            Freeze(); // 베기·대시·재장전을 이 순간 끊음
        }

        void CollectFlesh()
        {
            var pickup = Data.fleshPickup;
            if (Downed) _flesh.Clear(); // 쓰러진 뒤 새로 생긴 살점도 회복하지 않음
            for (int i = _flesh.Count - 1; i >= 0; i--)
            {
                var (from, born) = _flesh[i];
                var age = Time.time - born;
                if (age >= pickup.riseSeconds + pickup.travelSeconds)
                {
                    var before = Hp;
                    Hp = Mathf.Min(Data.health.maxHp, Hp + pickup.hpPerItem);
                    Healed += Hp - before;
                    _flesh.RemoveAt(i);
                    continue;
                }
                var top = from + Vector3.up;
                var at = age < pickup.riseSeconds ? Vector3.Lerp(from, top, age / pickup.riseSeconds)
                    : Vector3.Lerp(top, Chest(transform), (age - pickup.riseSeconds) / pickup.travelSeconds);
                Graphics.DrawMesh(_ball, Matrix4x4.TRS(at, Quaternion.identity, Vector3.one * 0.25f), _fleshBall, 0);
            }
        }

        /// <summary>전투 HUD 가 HP·탄·궁극기·처치를 보이면 이 화면 표시는 생략 (나머지 기록은 테스트 패널).</summary>
        internal bool HudShown { get; set; }

        void OnGUI()
        {
            if (HudShown) return;
            GUILayout.BeginArea(new Rect(10f, Screen.height - 150f, 300f, 140f), GUI.skin.box);
            GUILayout.Label(Downed ? "쓰러짐" : $"HP {Hp:0} / {Data.health.maxHp}   스태미나 {Stamina:0} / {Data.stamina.maximum:0}");
            GUILayout.Label($"{Weapon.slot}. {Weapon.id}   " + (Weapon.IsBlade ? "" : Reloading ? $"재장전 {_reloadUntil - Time.time:0.0}초" : $"탄 {Ammo} / {Weapon.magazineSize}"));
            GUILayout.Label(UltimateActive ? $"궁극기 {_ultimateUntil - Time.unscaledTime:0.0}초" : $"궁극기 {UltimatePoints:0} / {Data.ultimate.cost:0}");
            GUILayout.Label($"처치 {Kills}  준 피해 {DamageDealt:0}  받은 피해 {DamageTaken:0} ({HitsTaken}회)");
            GUILayout.Label($"가드 {Guarded}  회복 {Healed:0}");
            GUILayout.EndArea();
        }
    }
}
#endif
