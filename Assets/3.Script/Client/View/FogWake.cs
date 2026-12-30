using N3.Client.Battle;
using UnityEngine;

namespace N3.Client.View
{
    /// <summary>
    /// 바닥 안개를 쐐기(V)로 뚫고 지나감 (FloorFog.shader 의 _FogWakeFrom·_FogWakeTo). 지나온 길을 선분으로 남기고,
    /// 벌어지고 다시 덮이는 건 셰이더가 지나간 시각으로 계산합니다. 마지막 선분의 끝이 늘 발밑이라 쐐기 꼭짓점이 몸에 붙어 있습니다.
    /// </summary>
    sealed class FogWake : MonoBehaviour
    {
        const int Max = 32; // 모든 플레이어가 같이 씀. FloorFog.shader 의 WAKES 와 같음
        const float Step = 1.2f; // 선분 하나의 길이
        const float Still = 0.02f, Jump = 3f; // 한 프레임에 이보다 덜 움직이면 멈춤, 더 움직이면 순간이동 (자국 없음)
        const float Rest = 0.3f; // 이만큼 멈췄다 움직이면 새 자국
        static readonly int FromId = Shader.PropertyToID("_FogWakeFrom"), ToId = Shader.PropertyToID("_FogWakeTo");
        static readonly Vector4[] From = new Vector4[Max], To = new Vector4[Max]; // xy 자리(월드 xz), z 지나간 시각, From 의 w 1 = 쓰는 칸
        static int _next;

        Vector3 _last;
        float _moved;
        int _slot = -1;

        void OnEnable()
        {
            _last = transform.position;
            _slot = -1;
        }

        void Update()
        {
            var at = transform.position;
            var gap = BattleMath.Flat(at - _last).sqrMagnitude;
            if (gap < Still * Still) return;
            var now = Time.time;
            if (gap > Jump * Jump) _slot = -1;
            else
            {
                if (_slot < 0 || now - _moved > Rest || Length(_slot) >= Step * Step)
                {
                    _slot = _next;
                    _next = (_next + 1) % Max;
                    From[_slot] = new Vector4(_last.x, _last.z, now - Time.deltaTime, 1f);
                }
                To[_slot] = new Vector4(at.x, at.z, now);
                Shader.SetGlobalVectorArray(FromId, From);
                Shader.SetGlobalVectorArray(ToId, To);
            }
            _last = at;
            _moved = now;
        }

        static float Length(int slot) => ((Vector2)(To[slot] - From[slot])).sqrMagnitude;
    }
}
