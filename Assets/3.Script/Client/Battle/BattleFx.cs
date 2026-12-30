using UnityEngine;

namespace N3.Client.Battle
{
    /// <summary>전투 판정 계산. 모두 바닥 평면(XZ) 기준입니다.</summary>
    static class BattleMath
    {
        internal static Vector3 Flat(Vector3 v) => new Vector3(v.x, 0f, v.z);

        internal static Vector3 Forward(float yaw) => Quaternion.Euler(0f, yaw, 0f) * Vector3.forward;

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

        /// <summary>b가 a에서 떨어지려면 움직여야 하는 수평 거리와 방향. 겹치지 않으면 0. 몸통은 앞뒤로 긴 캡슐로 봅니다.</summary>
        internal static Vector3 Overlap(Vector3 a, Vector3 aForward, float aRadius, float aHalf, Vector3 b, Vector3 bForward, float bRadius, float bHalf)
        {
            a.y = b.y = 0f;
            var gapNeeded = aRadius + bRadius;
            if ((b - a).magnitude > gapNeeded + aHalf + bHalf) return Vector3.zero;
            // 몸통 가운데 선분 둘의 가장 가까운 점. 교대로 투영하면 몇 번 만에 모임
            var onB = b;
            var onA = a;
            for (int i = 0; i < 4; i++)
            {
                onA = a + aForward * Mathf.Clamp(Vector3.Dot(onB - a, aForward), -aHalf, aHalf);
                onB = b + bForward * Mathf.Clamp(Vector3.Dot(onA - b, bForward), -bHalf, bHalf);
            }
            var gap = onB - onA;
            var distance = gap.magnitude;
            if (distance >= gapNeeded) return Vector3.zero;
            // 가운데 선이 서로 지나가면 중심끼리의 방향, 그것도 같으면(같은 곳에 스폰) 옆으로
            if (distance < 0.01f) gap = b - a;
            if (gap.sqrMagnitude < 0.0001f) gap = new Vector3(aForward.z, 0f, -aForward.x);
            return gap.normalized * (gapNeeded - distance);
        }

        // 맵만 막음. 캐릭터·몬스터는 같은 레이어라 따로 계산
        internal static int CoverMask => ~(LayerMask.GetMask("Character") | Physics.IgnoreRaycastLayer);

        /// <summary>from 에서 direction 으로 distance 까지 갈 때 벽에 막히기 전까지의 거리.</summary>
        internal static float ClearDistance(Vector3 from, Vector3 direction, float distance) =>
            Physics.Raycast(from, direction, out var hit, distance, CoverMask, QueryTriggerInteraction.Ignore) ? hit.distance : distance;

        /// <summary>
        /// 마우스가 가리키는, 탄이 실제로 나는 높이(shotY) 수평면 위의 점. 발바닥 평면으로 보면 기울어진 쿼터뷰에서 탄이 커서 앞쪽을 지나갑니다.
        /// 원근·정사영 모두 ScreenPointToRay 그대로이고, 흔들림(CombatCamera.ShakePixels)을 더해 흔들리기 전 화면 기준으로 봅니다.
        /// </summary>
        internal static bool AimPoint(Camera camera, Vector2 pointer, float shotY, out Vector3 point)
        {
            if (camera.TryGetComponent(out View.CombatCamera combat)) pointer += combat.ShakePixels;
            var ray = camera.ScreenPointToRay(pointer);
            var hit = new Plane(Vector3.up, new Vector3(0f, shotY, 0f)).Raycast(ray, out var distance);
            point = hit ? ray.GetPoint(distance) : default;
            return hit;
        }
    }

    /// <summary>
    /// 보이는 탄만: 총구에서 나와 판정 탄도(총구 선 위의 가슴 높이 출발점 GunAim.Origin + 방향 × 거리)와 나란히 첫 벽까지 한 직선으로 납니다. 판정·네트워크 값은 그대로.
    /// 높이·좌우 차이는 끝까지 그대로: 도중에 판정 탄도로 옮겨 가면 화면에서 커서를 비켜 감 (2인은 뛰면서 쏘면 서버 한 스텝만큼 좌우로도 차이 남). 앞쪽 차이만 벽에서 0.
    /// 날아가는 도중(조준점 등)에 합류하면 그 자리에서 탄 선이 꺾여 보임.
    /// </summary>
    static class ShotTrail
    {
        /// <summary>총구 앞 최소 합류 거리 (미터).</summary>
        internal const float MinJoin = 0.5f;

        /// <summary>총구 - 출발점 차이와 합류 거리. wall: direction 의 첫 벽까지 거리, 벽이 없으면 무한(판정 탄도와 나란히 날아감). 출발점과 총구 사이가 벽이면(벽에 붙어 쏨) 차이 없음: 벽 너머에서 탄이 나오지 않게.</summary>
        internal static (Vector3 offset, float join) Start(Vector3 origin, Vector3 direction, Vector3? muzzle, float wall)
        {
            if (!muzzle.HasValue) return (Vector3.zero, 0f);
            var offset = muzzle.Value - origin;
            var length = offset.magnitude;
            if (length < 1e-4f || BattleMath.ClearDistance(origin, offset / length, length) < length) return (Vector3.zero, 0f);
            // 벽이 총구보다 가까우면 총구 바로 앞에서 합류: 탄이 뒤로 가지 않게
            return (offset, Mathf.Max(wall, Vector3.Dot(offset, direction) + MinJoin));
        }

        /// <summary>판정 탄 위치(path)에서 지금 보일 위치.</summary>
        internal static Vector3 At(Vector3 path, Vector3 direction, Vector3 offset, float travelled, float join) =>
            path + offset - direction * (Vector3.Dot(offset, direction) * (travelled >= join ? 1f : travelled / join));
    }

    /// <summary>선 표시(공격 범위·스폰 경고·레이저).</summary>
    sealed class BattleLine
    {
        static Material _material;
        readonly LineRenderer _line;

        internal BattleLine(Transform owner)
        {
            if (_material == null) _material = new Material(Shader.Find("Sprites/Default"));
            _line = new GameObject("Telegraph").AddComponent<LineRenderer>();
            _line.transform.SetParent(owner, false);
            _line.sharedMaterial = _material;
            _line.useWorldSpace = true;
            _line.enabled = false;
        }

        // 공격 예고는 매 프레임 다시 그림: 점 배열을 크기별로 재사용 (SetPositions 가 복사함)
        static readonly Vector3[] Two = new Vector3[2], Four = new Vector3[4], Arc = new Vector3[14], Ring = new Vector3[24];

        internal void Hide() => _line.enabled = false;

        internal void Segment(Vector3 from, Vector3 to, float width, Color color)
        {
            Two[0] = from;
            Two[1] = to;
            Set(Two, false, width, color);
        }

        /// <summary>돌진 경로: from 에서 to 까지 폭 width 의 테두리. 판정 폭과 같음.</summary>
        internal void Lane(Vector3 from, Vector3 to, float width, Color color)
        {
            var side = Vector3.Cross(Vector3.up, BattleMath.Flat(to - from).normalized) * (width * 0.5f);
            Four[0] = from - side;
            Four[1] = to - side;
            Four[2] = to + side;
            Four[3] = from + side;
            Set(Four, true, 0.08f, color);
        }

        internal void Sector(Vector3 origin, Vector3 forward, float radius, float arcDegrees, Color color)
        {
            var full = arcDegrees >= 360f;
            var points = full ? Ring : Arc;
            if (!full) points[0] = origin;
            for (int i = full ? 0 : 1; i < points.Length; i++)
            {
                var t = full ? i / 24f : (i - 1) / (points.Length - 2f);
                points[i] = origin + Quaternion.AngleAxis((t - 0.5f) * arcDegrees, Vector3.up) * BattleMath.Flat(forward).normalized * radius;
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

    /// <summary>전투 이펙트(Assets/GW_FX03). 프리팹은 BattleAssets 에서 가져옵니다.</summary>
    static class BattleFx
    {
        // 프리팹의 +X 가 앞. 베기는 호의 가운데가 앞을 보도록 더 돌림
        const float CrescentTurn = 75f, CrescentRadius = 1.2f, Seconds = 1.5f;

        /// <summary>작은 불꽃: 맞은 자리, 원거리 몬스터 발사.</summary>
        internal static void Spark(Vector3 at, Vector3 forward, float size = 0.55f, float lift = 0f) => Play(BattleAssets.Get.ember, at - View * lift, Along(forward), size);

        /// <summary>몬스터 피격 피 (카메라 쪽 1 당김): Gush 줄기를 monsterBlood 색(알파 = 밝기)으로 칠함. 플레이어는 몸에서 피가 튀지 않음 (화면 피 BloodScreen).</summary>
        /// <param name="kill">처치: 일반 피격보다 크게 (KillGush 배), 옆으로 한 줄기 더.</param>
        internal static GameObject MonsterHit(Vector3 at, Vector3 direction, bool kill = false)
        {
            if (kill) MonsterHit(at, Quaternion.Euler(0f, Random.value < 0.5f ? 40f : -40f, 0f) * direction);
            var effect = Gush(at - View, direction, kill ? GushSize * KillGush : GushSize);
            if (!effect) return null;
            var blood = BattleAssets.Get.monsterBlood;
            var stream = effect.GetComponentInChildren<BFX_ManualAnimationUpdate>(true);
            if (blood.a == 0 || !stream || !stream.TryGetComponent(out Renderer renderer)) return effect;
            _bloodProps ??= new MaterialPropertyBlock();
            renderer.GetPropertyBlock(_bloodProps); // BFX_ManualAnimationUpdate 의 시간 값 유지
            _bloodProps.SetColor(MonsterBloodId, blood); // SetColor 가 리니어 변환까지 (알파는 그대로)
            renderer.SetPropertyBlock(_bloodProps);
            return effect;
        }
        static readonly int MonsterBloodId = Shader.PropertyToID("_MonsterBlood");
        static MaterialPropertyBlock _bloodProps;

        /// <summary>실제 피해 때 몸에서 direction 쪽(맞은 면 바깥)으로 한 줄기 왈칵 튀는 피. 수평 성분이 없으면 아무 쪽. 바닥에는 자국을 남기지 않음 (프리팹 바닥 데칼은 끔).</summary>
        static GameObject Gush(Vector3 at, Vector3 direction, float size)
        {
            var gush = BattleAssets.Get.bloodGush;
            if (gush == null || gush.Length == 0) return null;
            var prefab = gush[Random.Range(0, gush.Length)];
            if (!prefab) return null;
            var flat = BattleMath.Flat(direction);
            // 피 메시는 로컬 +X 로 흐름 (KriptoFX Readme 의 Euler(0, atan2 + 270) 와 같음)
            var yaw = flat.sqrMagnitude > 1e-6f ? Mathf.Atan2(flat.x, flat.z) * Mathf.Rad2Deg - 90f : Random.Range(0f, 360f);
            var effect = FxPool.Take(prefab, 0, at, Quaternion.Euler(0f, yaw, 0f), size, GushSeconds); // 편집 모드(테스트)는 부른 쪽이 지움
            var decal = effect.GetComponentInChildren<BFX_DecalSettings>(true);
            if (decal) decal.gameObject.SetActive(false);
            return effect;
        }

        const float GushSeconds = 4f, GushSize = 2.5f; // 가장 긴 줄기가 3.2초. 에셋은 사람 키 기준이라 몸(2.55배)에 맞춤
        internal const float KillGush = 1.7f;

        /// <summary>큰 폭발: 사망, 레이저 발사.</summary>
        internal static void Burst(Vector3 at, Vector3 forward, float size, float lift = 0f) => Play(BattleAssets.Get.furnace, at - View * lift, Along(forward), size);

        /// <summary>총구 화염(움직여도 총구를 따라감)과 탄피 하나 (Assets/RVFX). heavy: 산탄총. 탄 선은 BulletTrails, 명중은 GunHit.</summary>
        internal static void Shoot(Vector3 muzzle, Vector3 forward, bool heavy, Transform shooter)
        {
            var assets = BattleAssets.Get;
            var flash = Play(heavy ? assets.shotgunFlash : assets.rifleFlash, muzzle, Quaternion.LookRotation(forward) * Quaternion.Euler(0f, 0f, Random.Range(0, 360)), // +Z 앞. 발마다 돌려 같은 모양이 반복되지 않게
                GunSize * (heavy ? HeavyFlashScale : FlashScale));
            if (flash)
            {
                flash.transform.localScale = Vector3.Scale(flash.transform.localScale, new Vector3(1f, 1f, FlashLength));
                flash.transform.SetParent(shooter, true);
                MuzzleLight.On(flash, Time.time); // 풀 화염 복제본의 빛 하나를 다시 켬
            }
            Shell(heavy ? assets.shotgunShell : assets.rifleShell, muzzle - forward * ShellBack, forward);
        }

        // 에셋은 사람 키 기준이라 몸(2.55배)에 맞춤 (피 줄기와 같음)
        const float GunSize = GushSize, ShellBack = 0.5f, DecalSeconds = 6f;
        /// <summary>총구 화염만 더 크게 (탄피·명중·탄흔은 GunSize 그대로).</summary>
        internal const float FlashScale = 3f, HeavyFlashScale = 4.2f;
        /// <summary>총구 화염을 쏘는 쪽으로 늘이는 배율.</summary>
        internal const float FlashLength = 1.7f;
        /// <summary>LAN ShotEnd 끝점 앞뒤로 맵을 확인하는 거리 (미터).</summary>
        internal const float WallProbe = 0.3f;
        static readonly System.Collections.Generic.Dictionary<GameObject, ParticleSystem> Shells = new System.Collections.Generic.Dictionary<GameObject, ParticleSystem>();

        /// <summary>
        /// 탄피 하나: 프리팹마다 하나 만든 WorldSpace 파티클을 옮겨 루트에서 Emit(1). 날던 탄피는 그 자리에 남음.
        /// 만든 것(복사본)만 첫 분출을 지우고 Emission 을 꺼 정확히 하나씩. 씬과 함께 지워지면 다시 만듦. 루트가 파티클이 아니면 생략.
        /// </summary>
        internal static ParticleSystem Shell(GameObject prefab, Vector3 at, Vector3 forward)
        {
            if (!prefab) return null;
            if (!Shells.TryGetValue(prefab, out var shell) || !shell)
            {
                if (!prefab.TryGetComponent(out ParticleSystem _)) return null;
                shell = Object.Instantiate(prefab).GetComponent<ParticleSystem>();
                shell.transform.localScale = prefab.transform.localScale * GunSize;
                shell.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear); // Play On Awake 분출 없이
                var emission = shell.emission;
                emission.enabled = false;
                Shells[prefab] = shell;
            }
            shell.transform.SetPositionAndRotation(at, Facing(Vector3.up, forward)); // +Z 사격 방향, +X 위
            shell.Emit(1);
            return shell;
        }

        /// <summary>플레이어 탄이 맵 콜라이더(CoverMask: 캐릭터·몬스터 제외)에 맞았으면 맞은 면에 금속 불꽃과 탄흔. 허공·몬스터면 false, 아무것도 없음.</summary>
        /// <param name="offset">보이는 탄과 판정 탄의 차이 (ShotTrail). 보이는 탄 앞에 벽이 없으면 판정 자리에 남김</param>
        internal static bool GunHit(Vector3 from, Vector3 direction, float distance, Vector3 offset = default)
        {
            if (!Physics.Raycast(from + Vector3.ProjectOnPlane(offset, direction), direction, out var hit, distance, BattleMath.CoverMask, QueryTriggerInteraction.Ignore)
                && !Physics.Raycast(from, direction, out hit, distance, BattleMath.CoverMask, QueryTriggerInteraction.Ignore)) return false;
            var assets = BattleAssets.Get;
            Play(assets.gunImpact, hit.point, Quaternion.LookRotation(hit.normal), GunSize); // +Z 가 면 바깥
            // +Z 가 면 바깥 (단면 메시, RVFX 예제도 hit.normal 을 앞으로). 살짝 띄워 면과 겹쳐 깜빡이지 않게
            if (assets.gunDecal) FxPool.Take(assets.gunDecal, 0, hit.point + hit.normal * 0.01f, Quaternion.LookRotation(hit.normal), GunSize, DecalSeconds);
            return true;
        }

        /// <summary>바닥과 나란한 베기. radius 는 호의 반지름(미터).</summary>
        internal static void Slash(Vector3 at, Vector3 forward, float radius) =>
            Play(BattleAssets.Get.crescent, at, Facing(forward, Vector3.down) * Quaternion.Euler(0f, 0f, CrescentTurn), radius / CrescentRadius);

        // lift: 큰 몸통에 가려지지 않게 카메라 쪽으로 당기는 거리. 화면 위치는 거의 그대로
        // Stage1 시험 카메라는 MainCamera 태그가 없어 Camera.main 을 못 씀
        static Camera[] _cameras = new Camera[4]; // Camera.allCameras 는 부를 때마다 새 배열
        static Vector3 View
        {
            get
            {
                var count = Camera.allCamerasCount;
                if (count == 0) return Vector3.down;
                if (_cameras.Length < count) _cameras = new Camera[count];
                Camera.GetAllCameras(_cameras);
                var view = _cameras[0].transform.forward;
                System.Array.Clear(_cameras, 0, count); // 사라진 카메라를 붙잡아 두지 않음
                return view;
            }
        }

        // 판은 카메라 쪽을 보되 +X 는 forward 로
        static Quaternion Along(Vector3 forward)
        {
            return Facing(forward, Vector3.ProjectOnPlane(View, forward).normalized);
        }

        static Quaternion Facing(Vector3 right, Vector3 away) => Quaternion.LookRotation(away, Vector3.Cross(away, right));

        static GameObject Play(GameObject prefab, Vector3 at, Quaternion rotation, float size) =>
            prefab ? FxPool.Take(prefab, 0, at, rotation, size, Seconds) : null;

        /// <summary>대시가 실제로 받아들여졌을 때 한 번 (Assets/GW_CombatFX/01_DashBurst). feet: 발 위치, direction: 이동 방향.</summary>
        internal static GameObject Dash(Transform body, Vector3 feet, Vector3 direction)
        {
            N3.Client.View.BodyTrail.Play(body, DashFollow.FollowSeconds);
            return Dash(BattleAssets.Get.dashBurst, body, feet, direction);
        }

        // 프리팹 +Z 가 앞 (잔상 판이 -Z 로 밀려남). 몸을 따라가야 꼬리(Trail)가 그려지고, 방향은 처음 그대로
        internal static GameObject Dash(GameObject prefab, Transform body, Vector3 feet, Vector3 direction)
        {
            if (!prefab || !body) return null;
            direction = BattleMath.Flat(direction);
            if (direction.sqrMagnitude < 1e-4f) direction = BattleMath.Flat(body.forward);
            if (direction.sqrMagnitude < 1e-4f) direction = Vector3.forward;
            var effect = FxPool.Take(prefab, 0, feet, Quaternion.LookRotation(direction), 1f, DashFollow.Seconds);
            if (!effect.TryGetComponent(out DashFollow follow)) follow = effect.AddComponent<DashFollow>();
            follow.Begin(body, feet - body.position);
            return effect;
        }
    }

    /// <summary>
    /// 대시 잔상: 대시로 움직이는 동안만 몸을 위치만 따라가고(조준으로 몸이 돌아도 방향 고정), 대시가 끝나면 그 자리에서 마저 재생.
    /// 벽·경직으로 일찍 멈추면 꼬리를 바로 끊고 StopSeconds 안에 끔. 몸이 먼저 사라져도 그 자리에서 마저 재생. 수명·재사용은 FxPool.
    /// </summary>
    sealed class DashFollow : MonoBehaviour
    {
        internal const float Seconds = 0.65f; // 클립 0.59초 + 꼬리가 사라질 때까지
        internal const float FollowSeconds = 0.25f; // 대시 0.2초 + 스냅샷 한 번
        const float StopSeconds = 0.15f, StopSpeed = 4f, StopHold = 0.06f; // 걷기(10)·대시(15)보다 훨씬 느리면 멈춘 것
        static readonly System.Collections.Generic.List<TrailRenderer> Trails = new System.Collections.Generic.List<TrailRenderer>();

        internal Transform Body { get; private set; }
        internal Vector3 Offset { get; private set; }
        Vector3 _last;
        float _age, _still;

        internal void Begin(Transform body, Vector3 offset)
        {
            Body = body;
            Offset = offset;
            _last = body.position;
            _age = _still = 0f;
            if (TryGetComponent(out Animator animator)) animator.enabled = true; // 지난번에 일찍 끊겼으면 꺼져 있음
        }

        void LateUpdate() => Step(Time.deltaTime);

        /// <returns>아직 몸을 따라가는 중</returns>
        internal bool Step(float dt)
        {
            if (!Body || dt <= 0f) return Body;
            var at = Body.position;
            transform.position = at + Offset;
            _age += dt;
            _still = BattleMath.Flat(at - _last).magnitude < StopSpeed * dt ? _still + dt : 0f;
            _last = at;
            if (_still >= StopHold) Cut();
            if (_still >= StopHold || _age >= FollowSeconds) Body = null;
            return Body;
        }

        void Cut()
        {
            if (TryGetComponent(out Animator animator)) animator.enabled = false; // 클립이 꼬리를 다시 켜지 않게
            GetComponentsInChildren(true, Trails);
            for (int i = 0; i < Trails.Count; i++) Trails[i].emitting = false;
            Trails.Clear();
            if (TryGetComponent(out FxReturn life)) life.Left = Mathf.Min(life.Left, StopSeconds);
        }
    }

    /// <summary>
    /// 반복 이펙트(총구 화염·명중 불꽃·탄흔·불꽃·폭발·베기·피 줄기·대시 잔상) 재사용 풀. 수명이 끝나면 꺼서 프리팹·변형별로 보관했다가 다시 켭니다
    /// (켜질 때 파티클 Play On Awake·VFX·BFX 가 처음부터, 꼬리는 지움). 씬이 바뀌어 지워진 것은 건너뜀. 편집 모드(테스트)는 예전처럼 새로 만들고 부른 쪽이 지움.
    /// </summary>
    static class FxPool
    {
        static readonly System.Collections.Generic.Dictionary<(GameObject, int), System.Collections.Generic.Stack<FxReturn>> Free =
            new System.Collections.Generic.Dictionary<(GameObject, int), System.Collections.Generic.Stack<FxReturn>>();
        static readonly System.Collections.Generic.List<TrailRenderer> Trails = new System.Collections.Generic.List<TrailRenderer>();
        static readonly System.Collections.Generic.List<FxReturn> Alive = new System.Collections.Generic.List<FxReturn>();

        static FxPool() => UnityEngine.SceneManagement.SceneManager.sceneUnloaded += Prune;

        // 내려간 씬과 함께 지워진 이펙트만 버림 (남은 씬의 것은 그대로). 씬을 반복해도 죽은 참조가 쌓이지 않게
        static void Prune(UnityEngine.SceneManagement.Scene _)
        {
            foreach (var free in Free.Values)
            {
                foreach (var effect in free) if (effect) Alive.Add(effect);
                free.Clear();
                for (var i = Alive.Count - 1; i >= 0; i--) free.Push(Alive[i]); // 원래 순서 유지
                Alive.Clear();
            }
        }

        internal static GameObject Take(GameObject prefab, int variant, Vector3 at, Quaternion rotation, float size, float seconds)
        {
            if (!Application.isPlaying)
            {
                var made = Object.Instantiate(prefab, at, rotation);
                made.transform.localScale *= size;
                return made;
            }
            var key = (prefab, variant);
            if (!Free.TryGetValue(key, out var free)) Free[key] = free = new System.Collections.Generic.Stack<FxReturn>();
            FxReturn effect = null;
            while (!effect && free.Count > 0) effect = free.Pop();
            if (!effect)
            {
                effect = Object.Instantiate(prefab, at, rotation).AddComponent<FxReturn>();
                effect.Key = key;
            }
            var t = effect.transform;
            t.SetParent(null, false); // 밖에서 꺼져 돌아온 총구 화염은 아직 무기 아래일 수 있음
            t.SetPositionAndRotation(at, rotation);
            t.localScale = prefab.transform.localScale * size;
            effect.Left = seconds;
            effect.Pooled = false;
            effect.gameObject.SetActive(true);
            effect.GetComponentsInChildren(true, Trails);
            foreach (var trail in Trails) trail.Clear(); // 지난 자리에서 끌려오는 꼬리 없음
            Trails.Clear();
            return effect.gameObject;
        }

        internal static void Give(FxReturn effect)
        {
            if (Free.TryGetValue(effect.Key, out var free)) free.Push(effect);
        }
    }

    /// <summary>
    /// 총구 화염 순간 총구 앞(화염 +Z)을 잠깐 밝히는 따뜻한 원뿔(spot) 빛 (그림자 없음). FxPool 화염 복제본에 처음 한 번만 붙여 계속 다시 씀(프리팹은 그대로).
    /// 켤 때 최고 밝기, Seconds 동안 부드럽게 줄고 꺼짐. 꺼지면 이 컴포넌트도 멈춰 남은 비용 없음. 풀로 돌아가며 꺼질 때 잔광 없음.
    /// </summary>
    sealed class MuzzleLight : MonoBehaviour
    {
        internal const float Seconds = 0.1f, Peak = 6f, Range = 7f;
        static readonly Color Warm = new Color(1f, 0.8f, 0.45f);
        float _start;
        internal Light Light { get; private set; }

        internal static MuzzleLight On(GameObject flash, float now)
        {
            if (!flash.TryGetComponent(out MuzzleLight glow)) glow = flash.AddComponent<MuzzleLight>();
            // 편집 모드는 Awake 가 불리지 않아 여기서 만듦
            if (!glow.Light)
            {
                glow.Light = flash.AddComponent<Light>();
                glow.Light.type = LightType.Spot; // 화염 +Z(Shoot 의 LookRotation(forward)) 방향
                glow.Light.spotAngle = 120f; // 총구 앞 바닥까지 닿게
                glow.Light.innerSpotAngle = 40f;
                glow.Light.shadows = LightShadows.None;
                glow.Light.range = Range;
                glow.Light.color = Warm;
            }
            glow._start = now;
            glow.Light.intensity = Peak; // 첫 프레임 최고 밝기
            glow.Light.enabled = true;
            glow.enabled = true;
            return glow;
        }

        void LateUpdate() => Step(Time.time);

        internal void Step(float now)
        {
            var t = (now - _start) / Seconds;
            if (t < 1f)
            {
                Light.intensity = Peak * (1f - t) * (1f - t);
                return;
            }
            Light.enabled = false;
            enabled = false;
        }

        void OnDisable()
        {
            if (Light) Light.enabled = false; // 풀 반환·무기 꺼짐: 다음 재사용 전까지 잔광 없음
        }
    }

    /// <summary>FxPool 이펙트의 수명. 다 쓰면 끄고, 꺼질 때(다 씀·쏜 무기가 꺼짐·파티클 Stop Action) 한 번만 풀로 돌려보냄.</summary>
    sealed class FxReturn : MonoBehaviour
    {
        internal (GameObject, int) Key;
        internal float Left;
        internal bool Pooled;

        void Update()
        {
            if (!Pooled && (Left -= Time.deltaTime) > 0f) return;
            transform.SetParent(null, true); // 총구를 따라가던 화염: 쏜 사람과 함께 지워지지 않게
            gameObject.SetActive(false);
        }

        void OnDisable()
        {
            if (Pooled) return;
            Pooled = true;
            FxPool.Give(this);
        }
    }

    /// <summary>
    /// 원거리 몬스터 탄 (Assets/GW_CombatFX/03_MonsterOrb, 반복) 재사용 풀. 판정 탄 하나에 하나를 빌려 위치만 맞추고, 탄이 끝나면 꺼서 돌려받습니다.
    /// 프리팹이 없으면 Take 가 null: 부른 쪽이 기존 단색 구를 그림. 모두 Root 아래라 주인과 함께 사라짐.
    /// </summary>
    sealed class OrbPool
    {
        static readonly System.Collections.Generic.List<TrailRenderer> Trails = new System.Collections.Generic.List<TrailRenderer>();
        static readonly System.Collections.Generic.List<UnityEngine.VFX.VisualEffect> Effects = new System.Collections.Generic.List<UnityEngine.VFX.VisualEffect>();
        readonly System.Collections.Generic.Stack<GameObject> _free = new System.Collections.Generic.Stack<GameObject>();
        readonly GameObject _prefab;
        internal Transform Root { get; }

        internal OrbPool(Transform parent, GameObject prefab)
        {
            _prefab = prefab;
            if (!prefab) return;
            Root = new GameObject("MonsterOrbs").transform;
            Root.SetParent(parent, false);
        }

        internal GameObject Take(Vector3 at, Vector3 direction)
        {
            if (!_prefab || !Root) return null;
            GameObject orb = null;
            while (!orb && _free.Count > 0) orb = _free.Pop(); // 밖에서 지워진 것은 건너뜀
            if (!orb) orb = Object.Instantiate(_prefab, Root);
            orb.transform.SetPositionAndRotation(at, direction.sqrMagnitude > 1e-6f ? Quaternion.LookRotation(direction) : Quaternion.identity);
            orb.SetActive(true); // 애니메이터는 Keep State On Disable 꺼짐: 켜질 때 처음부터
            orb.GetComponentsInChildren(true, Trails);
            foreach (var trail in Trails) trail.Clear(); // 지난 탄 자리에서 끌려오는 꼬리 없음
            orb.GetComponentsInChildren(true, Effects);
            foreach (var effect in Effects) effect.Reinit();
            Trails.Clear();
            Effects.Clear();
            return orb;
        }

        /// <summary>탄 끝 (명중·벽·가드·사거리). 두 번 불러도 한 번만 돌려받음.</summary>
        internal void Give(GameObject orb)
        {
            if (!orb || !orb.activeSelf) return;
            orb.SetActive(false);
            _free.Push(orb);
        }

        /// <summary>주인 화면이 꺼진 동안 숨김.</summary>
        internal void Visible(bool on)
        {
            if (Root) Root.gameObject.SetActive(on);
        }

        internal void Dispose()
        {
            _free.Clear();
            if (!Root) return;
            if (Application.isPlaying) Object.Destroy(Root.gameObject);
            else Object.DestroyImmediate(Root.gameObject);
        }
    }

    /// <summary>
    /// 플레이어 탄 선 (Assets/RVFX MuzzleFlash_BulletTrail.mat) 재사용 풀. 판정 탄(펠릿) 하나에 짧은 선 하나를 빌려, 보이는 탄 경로(ShotTrail.At)의
    /// 지금 자리에서 같은 경로를 Length 만큼(총구 뒤로는 안 감) 되짚어 긋고, 탄이 끝나면 꺼서 돌려받습니다.
    /// 재질은 복사본에만 마스크를 바꾸고(원본 그대로), 선마다 실제 길이를 _TrailLength 로. 재질이 없으면 Take 가 null: 부른 쪽이 단색 구를 그림.
    /// </summary>
    sealed class BulletTrails
    {
        internal const float Length = 1.4f, Width = 0.10f; // 가늘고 짧게: 날렵한 탄
        const float GlowWidth = 0.75f; // 탄 선을 감싸는 빛. 앞뒤로도 절반만큼 더 나감
        // 노란 탄: 원본 HDR 흰색(16,16,16)은 블룸에서 하얗게 날아가므로 노란 끼가 남는 밝기로 낮춤 (리니어 값, B 는 거의 0)
        internal static readonly Vector4 Tint = new Vector4(4.5f, 2.8f, 0.18f, 1f);
        static readonly int TrailLengthId = Shader.PropertyToID("_TrailLength");
        readonly System.Collections.Generic.Stack<LineRenderer> _free = new System.Collections.Generic.Stack<LineRenderer>();
        readonly System.Collections.Generic.Dictionary<LineRenderer, LineRenderer> _glows = new System.Collections.Generic.Dictionary<LineRenderer, LineRenderer>();
        readonly MaterialPropertyBlock _props = new MaterialPropertyBlock();
        readonly Material _material;
        internal Transform Root { get; }

        internal BulletTrails(Transform parent, Material source)
        {
            if (!source) return;
            _material = new Material(source);
            _material.SetFloat("_Mask_Blur", 1f);
            _material.SetFloat("_Mask_Value", 0f);
            _material.SetVector("_Color", Tint); // SetColor 는 감마→리니어 변환으로 HDR 값이 커짐: 리니어 그대로
            _material.SetFloat("_HueShift", 0f); // 색 이동 없이 노란색 그대로
            Root = new GameObject("BulletTrails").transform;
            Root.SetParent(parent, false);
        }

        internal LineRenderer Take()
        {
            if (!Root) return null;
            LineRenderer line = null;
            while (!line && _free.Count > 0) line = _free.Pop(); // 밖에서 지워진 것은 건너뜀
            if (!line)
            {
                line = Line("BulletTrail", Root, _material, Width);
                var glow = BattleAssets.Get.gunGlow;
                if (glow) _glows[line] = Line("Glow", line.transform, glow, GlowWidth);
            }
            line.enabled = false; // 첫 Show 전에 지난 탄 자리가 보이지 않게
            if (_glows.TryGetValue(line, out var around)) around.enabled = false;
            line.gameObject.SetActive(true);
            return line;
        }

        static LineRenderer Line(string title, Transform parent, Material material, float width)
        {
            var line = new GameObject(title).AddComponent<LineRenderer>();
            line.transform.SetParent(parent, false);
            line.sharedMaterial = material;
            line.positionCount = 2;
            line.widthMultiplier = width;
            line.textureMode = LineTextureMode.Stretch;
            line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            line.receiveShadows = false;
            return line;
        }

        /// <summary>판정 탄(path·travelled)과 총구 합류(offset·join) 그대로. 점 0 = 탄 머리, 점 1 = 꼬리.</summary>
        internal void Show(LineRenderer line, Vector3 path, Vector3 direction, Vector3 offset, float travelled, float join)
        {
            var head = ShotTrail.At(path, direction, offset, travelled, join);
            var back = Mathf.Min(Length, travelled);
            var tail = ShotTrail.At(path - direction * back, direction, offset, travelled - back, join);
            line.SetPosition(0, head);
            line.SetPosition(1, tail);
            _props.SetFloat(TrailLengthId, Vector3.Distance(head, tail));
            line.SetPropertyBlock(_props);
            line.enabled = true;
            if (!_glows.TryGetValue(line, out var glow)) return;
            var reach = direction * (GlowWidth * 0.5f);
            glow.SetPosition(0, head + reach);
            glow.SetPosition(1, tail - reach);
            glow.enabled = true;
        }

        /// <summary>탄 끝. 두 번 불러도 한 번만 돌려받음.</summary>
        internal void Give(LineRenderer line)
        {
            if (!line || !line.gameObject.activeSelf) return;
            line.gameObject.SetActive(false);
            _free.Push(line);
        }

        internal void Visible(bool on)
        {
            if (Root) Root.gameObject.SetActive(on);
        }

        internal void Dispose()
        {
            _free.Clear();
            _glows.Clear();
            if (Application.isPlaying)
            {
                if (_material) Object.Destroy(_material);
                if (Root) Object.Destroy(Root.gameObject);
            }
            else
            {
                if (_material) Object.DestroyImmediate(_material);
                if (Root) Object.DestroyImmediate(Root.gameObject);
            }
        }
    }
}
