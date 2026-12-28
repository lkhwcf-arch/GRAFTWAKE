using UnityEngine;

namespace N3.Client.View
{
    /// <summary>쓰러지거나 사망해 누운 몸 둘레의 바닥 안개를 걷음 (FloorFog.shader 의 _FogGaps). 몸이 안개층보다 낮아 그대로 두면 묻혀 안 보입니다.</summary>
    sealed class FogGap : MonoBehaviour
    {
        const int Max = 2; // 플레이어 수. FloorFog.shader 의 배열 크기와 같음
        const float FadeSeconds = 0.5f;
        static readonly int GapsId = Shader.PropertyToID("_FogGaps");
        static readonly FogGap[] Slots = new FogGap[Max];
        static readonly Vector4[] Gaps = new Vector4[Max]; // xyz 자리, w 걷힌 정도 (0~1)

        int _slot = -1;
        float _share;

        internal bool Open { get; set; }

        void OnEnable()
        {
            for (int i = 0; i < Max && _slot < 0; i++)
                if (!Slots[i]) Slots[_slot = i] = this;
        }

        void OnDisable()
        {
            if (_slot < 0) return;
            Slots[_slot] = null;
            _share = 0f;
            Push();
            _slot = -1;
        }

        void Update()
        {
            if (_slot < 0 || !Open && _share == 0f) return;
            _share = Mathf.MoveTowards(_share, Open ? 1f : 0f, Time.deltaTime / FadeSeconds);
            Push();
        }

        void Push()
        {
            var at = transform.position;
            Gaps[_slot] = new Vector4(at.x, at.y, at.z, _share);
            Shader.SetGlobalVectorArray(GapsId, Gaps);
        }
    }
}
