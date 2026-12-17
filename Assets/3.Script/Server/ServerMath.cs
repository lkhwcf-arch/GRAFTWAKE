using UnityEngine;

namespace N3.Server
{
    /// <summary>판정용 수평 기하. 클라이언트 LAN 판정(N3.Client BattleMath)과 같은 계산입니다 (서버는 클라이언트 어셈블리를 참조하지 않아 따로 둠).</summary>
    static class ServerMath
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
            if (distance < 0.01f) gap = b - a;
            if (gap.sqrMagnitude < 0.0001f) gap = new Vector3(aForward.z, 0f, -aForward.x);
            return gap.normalized * (gapNeeded - distance);
        }

        internal static Protocol.V1.Vec3 ToVec3(Vector3 v) => new Protocol.V1.Vec3 { X = v.x, Y = v.y, Z = v.z };
    }
}
