using UnityEngine;

namespace N3.Client.Battle
{
    /// <summary>
    /// 몬스터 사망 때 공격 반대쪽으로 짧게 밀려남 (화면만, 판정은 이미 끝남). 벽 앞에서 멈추고, 밀려날 자리에 바닥이 없으면 밀리지 않습니다.
    /// 전투 화면(LanMonsterView)과 1인 테스트(SoloMonster)가 같이 씁니다.
    /// </summary>
    sealed class MonsterDeath : MonoBehaviour
    {
        internal const float Distance = 1.2f, Seconds = 0.35f;

        Vector3 _from, _push;
        float _age;

        /// <summary>죽인 사람(from)에게서 멀어지는 수평 방향. 같은 자리면 몸 뒤쪽.</summary>
        internal static Vector3 Away(Transform body, Vector3 from)
        {
            var away = BattleMath.Flat(body.position - from);
            return away.sqrMagnitude > 1e-4f ? away.normalized : -BattleMath.Flat(body.forward).normalized;
        }

        /// <summary>밀리는 방향(몸 기준)으로 쓰러지는 사망 클립 번호 (DeathIndex). 근거리: 0 제자리·1 왼쪽, 원거리: 0 왼쪽·1 오른쪽, 레이저: 0 뒤·1 앞, 돌진형: 0 앞·1 뒤.</summary>
        internal static int Clip(string kind, Vector3 local) =>
            kind == "grabber" ? 0 : kind == "melee" ? (local.x < -0.4f ? 1 : 0) : kind == "charger" ? (local.z > 0f ? 0 : 1) : kind == "laser" ? (local.z < 0f ? 0 : 1) : local.x < 0f ? 0 : 1;

        /// <summary>죽은 순간부터 몸이 바닥에 닿을 때까지 (사망 클립에서 몸 높이가 다 내려온 시각을 잰 값). 이동안 몸이 흩어져 사라집니다.</summary>
        internal static float FallSeconds(string kind) => kind == "laser" || kind == "grabber" ? 1f : kind == "charger" ? 0.9f : 0.5f;

        internal static void Push(Transform body, string kind, Vector3 chest, Vector3 direction, float radius)
        {
            GWDeathBurst.Queue(body, chest, direction, radius, FallSeconds(kind));
            var reach = Reach(chest, direction, radius);
            if (reach <= 0f) return;
            var death = body.gameObject.AddComponent<MonsterDeath>();
            death._from = body.position;
            death._push = direction * reach;
        }

        /// <summary>몸통(radius)이 벽에 닿기 전까지, 바닥이 이어지는 만큼만.</summary>
        internal static float Reach(Vector3 chest, Vector3 direction, float radius)
        {
            var reach = Mathf.Clamp(BattleMath.ClearDistance(chest, direction, Distance + radius) - radius, 0f, Distance);
            return Physics.Raycast(chest + direction * reach, Vector3.down, 3f, BattleMath.CoverMask, QueryTriggerInteraction.Ignore) ? reach : 0f;
        }

        void Update()
        {
            _age += Time.deltaTime;
            var left = 1f - Mathf.Clamp01(_age / Seconds);
            transform.position = _from + _push * (1f - left * left);
            if (left <= 0f) enabled = false;
        }
    }
}
