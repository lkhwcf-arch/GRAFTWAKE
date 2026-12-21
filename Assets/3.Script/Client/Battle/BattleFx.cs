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

        /// <summary>큰 폭발: 사망, 레이저 발사.</summary>
        internal static void Burst(Vector3 at, Vector3 forward, float size, float lift = 0f) => Play(BattleAssets.Get.furnace, at - View * lift, Along(forward), size);

        /// <summary>총구 화염(움직여도 총구를 따라감), 궤적, 탄피.</summary>
        internal static void Shoot(Vector3 muzzle, Vector3 forward, bool heavy, Transform shooter)
        {
            var flash = Play(heavy ? BattleAssets.Get.furnace : BattleAssets.Get.ember, muzzle, Along(forward), 0.75f);
            if (flash) flash.transform.SetParent(shooter, true);
            Play(BattleAssets.Get.afterlight, muzzle + forward * 1.7f, Along(forward), 0.75f);
            Play(BattleAssets.Get.brass, muzzle - forward * 0.5f, Along(forward), 0.6f);
        }

        /// <summary>바닥과 나란한 베기. radius 는 호의 반지름(미터).</summary>
        internal static void Slash(Vector3 at, Vector3 forward, float radius) =>
            Play(BattleAssets.Get.crescent, at, Facing(forward, Vector3.down) * Quaternion.Euler(0f, 0f, CrescentTurn), radius / CrescentRadius);

        // lift: 큰 몸통에 가려지지 않게 카메라 쪽으로 당기는 거리. 화면 위치는 거의 그대로
        // Stage1 시험 카메라는 MainCamera 태그가 없어 Camera.main 을 못 씀
        static Vector3 View => Camera.allCamerasCount > 0 ? Camera.allCameras[0].transform.forward : Vector3.down;

        // 판은 카메라 쪽을 보되 +X 는 forward 로
        static Quaternion Along(Vector3 forward)
        {
            return Facing(forward, Vector3.ProjectOnPlane(View, forward).normalized);
        }

        static Quaternion Facing(Vector3 right, Vector3 away) => Quaternion.LookRotation(away, Vector3.Cross(away, right));

        static GameObject Play(GameObject prefab, Vector3 at, Quaternion rotation, float size)
        {
            if (!prefab) return null;
            var effect = Object.Instantiate(prefab, at, rotation);
            effect.transform.localScale *= size;
            Object.Destroy(effect, Seconds);
            return effect;
        }
    }
}
