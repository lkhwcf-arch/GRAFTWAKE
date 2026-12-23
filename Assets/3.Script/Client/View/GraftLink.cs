using N3.Client.Battle;
using UnityEngine;

namespace N3.Client.View
{
    /// <summary>
    /// 1P·2P 가슴 사이 생체 연결선. 거리로 3단계(0 가까움 · 1 중간 · 2 멀어짐), 경계마다 Margin 만큼 지금 단계 쪽으로 버티고
    /// HoldSeconds 동안 다른 단계에 머물러야 바뀜 (바뀌는 순간 surge 번쩍). 모양은 GraftLink.shader 가 _Pulse(단계 섞임, 흐름, 거리, surge)로 그림.
    /// 선 모양(굵기·재질)은 프리팹 LineRenderer 에서. LanWorld 가 매 프레임 Show / Hide.
    /// </summary>
    [DisallowMultipleComponent, RequireComponent(typeof(LineRenderer))]
    public sealed class GraftLink : MonoBehaviour
    {
        const int Near = 4, Far = 8; // 단계 경계 (유닛)
        const float Margin = 0.5f, HoldSeconds = 0.2f, BlendSpeed = 4f, SurgeFade = 2.2f, FlowBase = 0.68f, FlowPerTier = 0.45f;
        static readonly int PulseId = Shader.PropertyToID("_Pulse");

        LineRenderer _line;
        MaterialPropertyBlock _props;
        float _hold, _phase, _blend, _surge;
        bool _shown;
        internal int Tier { get; private set; }
        LineRenderer Line => _line ? _line : _line = GetComponent<LineRenderer>(); // 편집 모드 테스트는 Awake 가 없음

        /// <summary>BattleAssets.graftLink 를 parent 아래에 하나 만듦. 비어 있으면 null (연결선 생략).</summary>
        internal static GraftLink Create(Transform parent)
        {
            var prefab = BattleAssets.Get.graftLink;
            if (!prefab) return null;
            var link = Instantiate(prefab, parent);
            link.Hide();
            return link;
        }

        /// <summary>a·b 사이에 선을 그림. 숨겼다 다시 보이면 그 거리의 단계에서 바로 시작.</summary>
        internal void Show(Vector3 a, Vector3 b, float dt)
        {
            _props ??= new MaterialPropertyBlock();
            var distance = Vector3.Distance(a, b);
            if (!_shown)
            {
                Tier = distance < Near ? 0 : distance < Far ? 1 : 2;
                _blend = Tier;
                _hold = _surge = 0f;
                _shown = true;
            }
            var next = TierAt(distance, Tier);
            if (next == Tier) _hold = 0f;
            else if ((_hold += dt) >= HoldSeconds)
            {
                Tier = next;
                _hold = 0f;
                _surge = 1f;
            }
            _blend = Mathf.MoveTowards(_blend, Tier, dt * BlendSpeed);
            _phase += dt * (FlowBase + FlowPerTier * _blend);
            _surge = Mathf.Max(0f, _surge - dt * SurgeFade);
            Line.SetPosition(0, a);
            Line.SetPosition(1, b);
            Line.GetPropertyBlock(_props);
            _props.SetVector(PulseId, new Vector4(_blend, _phase, distance, _surge));
            Line.SetPropertyBlock(_props);
            Line.enabled = true;
        }

        internal void Hide()
        {
            Line.enabled = false;
            _shown = false;
        }

        /// <summary>거리로 다음 단계. 경계 ±Margin 안이면 지금 단계 유지 (경계에서 떨림 방지).</summary>
        internal static int TierAt(float distance, int tier)
        {
            if (distance >= Far + Margin) return 2;
            if (distance < Near - Margin) return 0;
            if (tier == 0 && distance < Near + Margin) return 0;
            if (tier == 2 && distance >= Far - Margin) return 2;
            return 1;
        }
    }
}
