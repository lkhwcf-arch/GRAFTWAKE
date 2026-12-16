#if UNITY_EDITOR
using System.Collections.Generic;
using N3.Client.View;
using N3.Shared.Content;
using UnityEngine;
using UnityEngine.InputSystem;

namespace N3.Client.Testing
{
    /// <summary>1인 테스트 판정 계산. 모두 바닥 평면(XZ) 기준입니다.</summary>
    static class SoloMath
    {
        internal static Vector3 Flat(Vector3 v) => new Vector3(v.x, 0f, v.z);

        /// <summary>선분 a0-a1 과 b0-b1 사이의 수평 거리.</summary>
        internal static float SegmentDistance(Vector3 a0, Vector3 a1, Vector3 b0, Vector3 b1)
        {
            a0 = Flat(a0); a1 = Flat(a1); b0 = Flat(b0); b1 = Flat(b1);
            float Cross(Vector3 u, Vector3 v) => u.x * v.z - u.z * v.x;
            Vector3 a = a1 - a0, b = b1 - b0;
            if (Cross(a, b0 - a0) * Cross(a, b1 - a0) < 0f && Cross(b, a0 - b0) * Cross(b, a1 - b0) < 0f) return 0f;
            return Mathf.Min(Mathf.Min(PointDistance(a0, b0, b1), PointDistance(a1, b0, b1)), Mathf.Min(PointDistance(b0, a0, a1), PointDistance(b1, a0, a1)));
        }

        static float PointDistance(Vector3 p, Vector3 a, Vector3 b)
        {
            var ab = b - a;
            var t = ab.sqrMagnitude > 0f ? Mathf.Clamp01(Vector3.Dot(p - a, ab) / ab.sqrMagnitude) : 0f;
            return (p - a - ab * t).magnitude;
        }

        /// <summary>몸통 선분(굵기 bodyRadius)이 부채꼴 안에 조금이라도 들어오는지.</summary>
        internal static bool InSector(Vector3 origin, Vector3 forward, float radius, float arcDegrees, Vector3 body0, Vector3 body1, float bodyRadius)
        {
            // 부채꼴을 4도 이하 간격의 반지름 선으로 나눠 몸통과의 거리를 봄 (3m 에서 틈 0.1m 이하)
            var rays = Mathf.Max(2, Mathf.CeilToInt(arcDegrees / 4f) + 1);
            for (int i = 0; i < rays; i++)
            {
                var direction = Quaternion.AngleAxis(Mathf.Lerp(-0.5f, 0.5f, i / (rays - 1f)) * arcDegrees, Vector3.up) * Flat(forward).normalized;
                if (SegmentDistance(origin, origin + direction * radius, body0, body1) <= bodyRadius) return true;
            }
            return false;
        }

        // 맵만 막음. 캐릭터·몬스터는 같은 레이어라 따로 계산
        static int CoverMask => ~(LayerMask.GetMask("Character") | Physics.IgnoreRaycastLayer);

        /// <summary>from 에서 direction 으로 distance 까지 갈 때 벽에 막히기 전까지의 거리.</summary>
        internal static float ClearDistance(Vector3 from, Vector3 direction, float distance) =>
            Physics.Raycast(from, direction, out var hit, distance, CoverMask, QueryTriggerInteraction.Ignore) ? hit.distance : distance;
    }

    /// <summary>1인 테스트용 선 표시(공격 범위·스폰 경고·레이저).</summary>
    sealed class SoloLine
    {
        static Material _material;
        readonly LineRenderer _line;

        internal SoloLine(Transform owner)
        {
            if (_material == null) _material = new Material(Shader.Find("Sprites/Default"));
            _line = new GameObject("Telegraph").AddComponent<LineRenderer>();
            _line.transform.SetParent(owner, false);
            _line.sharedMaterial = _material;
            _line.useWorldSpace = true;
            _line.enabled = false;
        }

        internal void Hide() => _line.enabled = false;

        internal void Segment(Vector3 from, Vector3 to, float width, Color color) => Set(new[] { from, to }, false, width, color);

        internal void Sector(Vector3 origin, Vector3 forward, float radius, float arcDegrees, Color color)
        {
            var full = arcDegrees >= 360f;
            var points = new Vector3[full ? 24 : 14];
            if (!full) points[0] = origin;
            for (int i = full ? 0 : 1; i < points.Length; i++)
            {
                var t = full ? i / 24f : (i - 1) / (points.Length - 2f);
                points[i] = origin + Quaternion.AngleAxis((t - 0.5f) * arcDegrees, Vector3.up) * SoloMath.Flat(forward).normalized * radius;
            }
            Set(points, true, 0.06f, color);
        }

        void Set(Vector3[] points, bool loop, float width, Color color)
        {
            _line.enabled = true;
            _line.loop = loop;
            _line.widthMultiplier = width;
            _line.startColor = _line.endColor = color;
            _line.positionCount = points.Length;
            _line.SetPositions(points);
        }
    }

    /// <summary>1인 테스트용 이펙트(Assets/GW_FX03). 전투 서버 연결 전이라 여기서만 재생합니다.</summary>
    static class SoloFx
    {
        // 프리팹의 +X 가 앞. 베기는 호의 가운데가 앞을 보도록 더 돌림
        const float CrescentTurn = 75f, CrescentRadius = 1.2f, Seconds = 1.5f;
        static readonly Dictionary<string, GameObject> Prefabs = new Dictionary<string, GameObject>();

        /// <summary>작은 불꽃: 맞은 자리, 원거리 몬스터 발사.</summary>
        internal static void Spark(Vector3 at, Vector3 forward, float size = 0.55f, float lift = 0f) => Play("01_Ember", at - View * lift, Along(forward), size);

        /// <summary>큰 폭발: 사망, 레이저 발사.</summary>
        internal static void Burst(Vector3 at, Vector3 forward, float size, float lift = 0f) => Play("02_Furnace", at - View * lift, Along(forward), size);

        /// <summary>총구 화염(움직여도 총구를 따라감), 궤적, 탄피.</summary>
        internal static void Shoot(Vector3 muzzle, Vector3 forward, bool heavy, Transform shooter)
        {
            var flash = Play(heavy ? "02_Furnace" : "01_Ember", muzzle, Along(forward), 0.75f);
            if (flash) flash.transform.SetParent(shooter, true);
            Play("03_Afterlight", muzzle + forward * 1.7f, Along(forward), 0.75f);
            Play("04_Brass", muzzle - forward * 0.5f, Along(forward), 0.6f);
        }

        /// <summary>바닥과 나란한 베기. radius 는 호의 반지름(미터).</summary>
        internal static void Slash(Vector3 at, Vector3 forward, float radius) =>
            Play("05_Crescent", at, Facing(forward, Vector3.down) * Quaternion.Euler(0f, 0f, CrescentTurn), radius / CrescentRadius);

        // lift: 큰 몸통에 가려지지 않게 카메라 쪽으로 당기는 거리. 화면 위치는 거의 그대로
        // Stage1 시험 카메라는 MainCamera 태그가 없어 Camera.main 을 못 씀
        static Vector3 View => Camera.allCamerasCount > 0 ? Camera.allCameras[0].transform.forward : Vector3.down;

        // 판은 카메라 쪽을 보되 +X 는 forward 로
        static Quaternion Along(Vector3 forward)
        {
            return Facing(forward, Vector3.ProjectOnPlane(View, forward).normalized);
        }

        static Quaternion Facing(Vector3 right, Vector3 away) => Quaternion.LookRotation(away, Vector3.Cross(away, right));

        static GameObject Play(string name, Vector3 at, Quaternion rotation, float size)
        {
            if (!Prefabs.TryGetValue(name, out var prefab) || !prefab)
                Prefabs[name] = prefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>("Assets/GW_FX03/" + name + ".prefab");
            if (!prefab) return null;
            var effect = Object.Instantiate(prefab, at, rotation);
            effect.transform.localScale *= size;
            Object.Destroy(effect, Seconds);
            return effect;
        }
    }

    /// <summary>
    /// Temporary local test only. 플레이어 수치 JSON 대로 움직이는 1인 테스트 전투: 체력, 스태미나·대시, 무기 3종, 가드, 살점 회복, 궁극기.
    /// 팀원이 있어야 하는 값(소생, 팀 거리, 분노)은 쓰지 않습니다. 서버 판정이 생기면 SoloTestRunner 와 함께 지웁니다.
    /// 조작: 마우스 왼쪽 공격, R 재장전, 왼쪽 Shift 대시, Q 궁극기, 1~3 무기(JSON slot).
    /// </summary>
    sealed class SoloPlayer : MonoBehaviour
    {
        internal const float BodyRadius = 0.4f, ShotHeight = 1.3f; // 미터. JSON 에 없는 값

        sealed class Shot
        {
            internal Vector3 Position, Direction;
            internal float Speed, Radius, Range, Travelled, Damage;
            internal PlayerBalance.Weapon Weapon; // null 이면 몬스터 탄
            internal bool Blockable;
        }

        internal PlayerBalance Data { get; private set; }
        internal float Hp { get; private set; }
        internal float Stamina { get; private set; }
        internal float UltimatePoints { get; private set; }
        internal bool Downed => Hp <= 0f;
        internal bool UltimateActive => Time.unscaledTime < _ultimateUntil;
        internal PlayerBalance.Weapon Weapon => Data.weapons[_weapon];
        internal int Ammo => _ammo[_weapon];
        internal bool Reloading => _reloadUntil > Time.time;
        // 시험 기록
        internal int Kills { get; private set; }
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
        Mesh _ball;
        Material _playerShot, _monsterShot, _fleshBall;
        int[] _ammo;
        int _weapon;
        float _readyAt, _reloadUntil, _stunUntil, _invulnerableUntil, _staminaSpentAt = -100f, _dashUntil, _dashReadyAt, _ultimateUntil;
        float _swingAt = -100f, _swingSeen;
        Vector3 _dash;

        internal void Init(PlayerBalance data, List<SoloMonster> monsters)
        {
            Data = data;
            _monsters = monsters;
            Hp = data.health.initialHp;
            Stamina = data.stamina.maximum;
            _ammo = System.Array.ConvertAll(data.weapons, w => w.magazineSize);
            _visual = GetComponentInChildren<PlayerWeapons>();
            _cursor = GetComponent<WeaponCursor>();
            var sphere = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            _ball = sphere.GetComponent<MeshFilter>().sharedMesh;
            Destroy(sphere);
            var shader = Shader.Find("Universal Render Pipeline/Unlit");
            _playerShot = new Material(shader) { color = new Color(1f, 0.85f, 0.3f) };
            _monsterShot = new Material(shader) { color = new Color(1f, 0.2f, 0.15f) };
            _fleshBall = new Material(shader) { color = new Color(0.8f, 0.1f, 0.35f) };
            var first = System.Array.FindIndex(data.weapons, w => w.slot == 1);
            _weapon = Mathf.Max(0, first);
            Show(Weapon, 0f);
        }

        void OnDestroy()
        {
            Destroy(_playerShot);
            Destroy(_monsterShot);
            Destroy(_fleshBall);
            SoloMonster.TimeScale = 1f;
        }

        /// <summary>입력 방향(길이 0~1)을 이번 프레임 속도로. TestCubeWasdMover 가 부릅니다.</summary>
        internal Vector3 Velocity(Vector3 direction)
        {
            if (Downed) return Vector3.zero;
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
            if (_reloadUntil > 0f && Time.time >= _reloadUntil)
            {
                _ammo[_weapon] = Weapon.magazineSize;
                _reloadUntil = 0f;
            }
            if (!Downed) ReadInput();
            Swing();
            MoveShots();
            CollectFlesh();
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
            if (mouse == null || Time.time < _stunUntil) return;
            var pointer = mouse.position.ReadValue();
            if (pointer.x > Screen.width - 340f && pointer.y > Screen.height - 400f) return; // 테스트 패널 위 클릭
            if (Weapon.Automatic ? mouse.leftButton.isPressed : mouse.leftButton.wasPressedThisFrame) Attack();
        }

        internal void Select(int index)
        {
            if (index == _weapon) return;
            _weapon = index;
            _reloadUntil = 0f; // 바꾸면 재장전 취소 (JSON 에 규칙 없음)
            _swingAt = -100f;
            _readyAt = Time.time + Data.weaponSwitchSeconds;
            Show(Weapon, Data.weaponSwitchSeconds);
        }

        void Show(PlayerBalance.Weapon weapon, float seconds)
        {
            if (_visual != null && System.Enum.TryParse(weapon.id, true, out PlayerWeapons.Kind kind)) _visual.Equip(kind, seconds);
        }

        internal void Reload()
        {
            if (Weapon.IsBlade || Reloading || Ammo >= Weapon.magazineSize) return;
            _reloadUntil = Time.time + Weapon.reloadSeconds;
            if (_visual) _visual.Reload(Weapon.reloadSeconds);
        }

        internal void UseUltimate()
        {
            if (UltimateActive || UltimatePoints < Data.ultimate.cost) return;
            UltimatePoints -= Data.ultimate.cost;
            _ultimateUntil = Time.unscaledTime + Data.ultimate.durationRealSeconds;
        }

        internal void Attack()
        {
            if (Time.time < _readyAt || Reloading) return;
            if (!Weapon.IsBlade && Ammo <= 0)
            {
                Reload(); // 빈 탄창에서 쏘면 재장전 (JSON 에 규칙 없음)
                return;
            }
            // 프레임 간격 때문에 연사가 느려지지 않게 직전 예정 시각에서 이어 셈
            _readyAt = Mathf.Max(_readyAt, Time.time - Time.deltaTime) + Weapon.attackIntervalSeconds;
            if (_cursor) _cursor.Kick();
            if (Weapon.IsBlade)
            {
                _swingAt = Time.time;
                _swingSeen = 0f;
                _swingHits.Clear();
                SoloFx.Slash(Chest(transform), transform.forward, Weapon.radiusUnits);
                return;
            }
            _ammo[_weapon]--;
            var origin = Chest(transform);
            if (_visual != null && _visual.TryGetMuzzle(out var muzzle)) SoloFx.Shoot(muzzle, transform.forward, Weapon.Pellets > 1, _visual.transform);
            if (_visual) _visual.Recoil();
            for (int i = 0; i < Weapon.Pellets; i++)
            {
                var angle = Weapon.Pellets > 1 ? Mathf.Lerp(-0.5f, 0.5f, i / (Weapon.Pellets - 1f)) * Weapon.spreadFullAngleDegrees : 0f;
                _shots.Add(new Shot
                {
                    Position = origin, Direction = Quaternion.AngleAxis(angle, Vector3.up) * transform.forward,
                    Speed = Weapon.projectileSpeedUnitsPerSecond, Range = Weapon.rangeUnits, Weapon = Weapon,
                });
            }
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
                    if (!SoloMath.InSector(transform.position, transform.forward, blade.radiusUnits, blade.arcDegrees, a, b, monster.Radius)) continue;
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
            return SoloMath.InSector(transform.position, transform.forward, blade.guardRadiusUnits, blade.guardArcDegrees, point, point, 0.2f);
        }

        internal void AddMonsterShot(Vector3 origin, Vector3 direction, MonsterBalance.Attack attack) => _shots.Add(new Shot
        {
            Position = origin, Direction = direction, Speed = attack.speedUnitsPerSecond, Radius = attack.radiusUnits, Range = attack.rangeUnits,
            Damage = attack.damagePerProjectile, Blockable = attack.blockableByBlade,
        });

        void MoveShots()
        {
            for (int i = _shots.Count - 1; i >= 0; i--)
                if (!Advance(_shots[i])) _shots.RemoveAt(i);
                else Graphics.DrawMesh(_ball, Matrix4x4.TRS(_shots[i].Position, Quaternion.identity, Vector3.one * (_shots[i].Weapon == null ? 0.3f : 0.12f)),
                    _shots[i].Weapon == null ? _monsterShot : _playerShot, 0);
        }

        bool Advance(Shot shot)
        {
            var dt = Time.deltaTime * (shot.Weapon == null ? SoloMonster.TimeScale : 1f);
            var step = Mathf.Min(shot.Speed * dt, shot.Range - shot.Travelled);
            var clear = SoloMath.ClearDistance(shot.Position, shot.Direction, step);
            var next = shot.Position + shot.Direction * clear;
            if (shot.Weapon == null)
            {
                if (shot.Blockable && Guards(next))
                {
                    Guarded++;
                    SoloFx.Spark(next, -shot.Direction);
                    return false;
                }
                if (SoloMath.SegmentDistance(shot.Position, next, transform.position, transform.position) <= shot.Radius + BodyRadius)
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
                    if (SoloMath.SegmentDistance(shot.Position, next, a, b) > monster.Radius) continue;
                    var along = Vector3.Dot(monster.transform.position - shot.Position, shot.Direction);
                    if (along < 0f || along >= nearest) continue; // 등 뒤에 붙은 몬스터는 안 맞음
                    nearest = along;
                    first = monster;
                }
                if (first)
                {
                    Damage(first, shot.Weapon.DamageAt(shot.Travelled + Mathf.Clamp(nearest - first.Radius, 0f, clear)), false);
                    return false;
                }
            }
            shot.Position = next;
            shot.Travelled += clear;
            return clear >= step - 0.0001f && shot.Travelled < shot.Range - 0.0001f;
        }

        void Damage(SoloMonster monster, float amount, bool blade)
        {
            if (monster.Invulnerable) return;
            monster.ShowHit(transform.position);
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
            SoloFx.Spark(Chest(transform), transform.forward, 0.8f);
            _invulnerableUntil = Time.time + health.hitInvulnerabilitySeconds;
            _stunUntil = Time.time + health.hitStunSeconds;
            if (!Downed) return;
            _flesh.Clear(); // discardIfOwnerDowned
            _reloadUntil = 0f;
            if (_visual) _visual.StopReload();
        }

        void CollectFlesh()
        {
            var pickup = Data.fleshPickup;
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

        void OnGUI()
        {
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
