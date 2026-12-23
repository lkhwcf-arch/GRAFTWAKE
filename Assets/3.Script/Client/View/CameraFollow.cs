using UnityEngine;
using UnityEngine.Animations;

namespace N3.Client.View
{
    /// <summary>
    /// 카메라 추적 완화. 씬의 PositionConstraint(플레이어 + 고정 오프셋)를 켜 둔 채로 두면 LateUpdate 뒤에 다시 덮어써서,
    /// 이 컴포넌트가 켜진 동안 그 제약을 끄고(constraintActive) 같은 목표(소스 위치 + translationOffset)로 직접 옮깁니다. 위치를 쓰는 곳은 한 군데뿐.
    /// 각도·오프셋·투영(줌·흔들림, CombatCamera)은 그대로. 걸을 때 살짝 늦게 따라오고, 늦음은 MaxLag 로 묶어 대시에서도 멀어지지 않으며, 멈추면 부드럽게 제자리.
    /// 처음 프레임·순간 이동(SnapDistance 이상)은 바로 붙음. 꺼지면 제약을 다시 켜 원래대로.
    /// shortcut: 소스 1개·가중치 1·전 축 제약만 넘겨받음 (Stage1 설정), 다른 설정이면 제약을 그대로 둠.
    /// </summary>
    [DefaultExecutionOrder(-1)] // CombatCamera 의 LateUpdate 보다 먼저: 사망 초점이 이번 프레임 카메라 위치로 계산됨
    sealed class CameraFollow : MonoBehaviour
    {
        internal const float SmoothTime = 0.09f; // 걸음(약 7~10/초)에서 늦음 약 0.6~0.9
        internal const float MaxLag = 1.1f;      // 대시·빠른 이동에서도 화면 중심에서 이 이상 벗어나지 않음
        internal const float SnapDistance = 6f;  // 한 프레임에 이만큼 벌어지면 순간 이동으로 보고 바로 붙음

        PositionConstraint _constraint;
        Vector3 _velocity;
        bool _snap;

        internal void OnEnable()
        {
            var c = GetComponentInParent<PositionConstraint>();
            if (!c || !c.enabled || !c.constraintActive || c.sourceCount != 1 || c.weight < 1f || c.GetSource(0).weight < 1f
                || c.translationAxis != (Axis.X | Axis.Y | Axis.Z)) return;
            c.constraintActive = false;
            _constraint = c;
            _snap = true;
        }

        internal void OnDisable()
        {
            if (_constraint) _constraint.constraintActive = true;
            _constraint = null;
            _velocity = Vector3.zero;
        }

        // 실시간: 1인 테스트 50킬 감속 중에도 카메라가 더 늦어지지 않음
        void LateUpdate() => Step(Time.unscaledDeltaTime);

        internal void Step(float dt)
        {
            if (!_constraint) return;
            var source = _constraint.GetSource(0).sourceTransform;
            if (!source) return;
            var rig = _constraint.transform;
            var goal = source.position + _constraint.translationOffset;
            if (_snap || (rig.position - goal).sqrMagnitude > SnapDistance * SnapDistance)
            {
                _snap = false;
                _velocity = Vector3.zero;
                rig.position = goal;
                return;
            }
            var next = Vector3.SmoothDamp(rig.position, goal, ref _velocity, SmoothTime, Mathf.Infinity, dt);
            rig.position = goal + Vector3.ClampMagnitude(next - goal, MaxLag);
        }
    }
}
