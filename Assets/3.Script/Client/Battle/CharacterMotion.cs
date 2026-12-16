using N3.Client.Testing;
using UnityEngine;

namespace N3.Client.Battle
{
    /// <summary>
    /// 캐릭터 모델의 이동 애니메이션. 속도와 바라보는 방향만 받아 Player.controller의 Speed·Backward를 바꾸고, 다리를 이동 방향으로 돌립니다.
    /// 로컬 시험(TestCubeWasdMover)과 전투 화면(BattleWorld)이 같이 씁니다. 해당 Animator가 없으면(임시 큐브) 아무 일도 하지 않습니다.
    /// </summary>
    public sealed class CharacterMotion
    {
        static readonly int Speed = Animator.StringToHash("Speed");
        static readonly int Backward = Animator.StringToHash("Backward");
        // 바라보는 방향에서 약 110° 넘게 벗어나 움직이면 뒤로 걷기, 96° 안으로 돌아오면 앞으로 (경계에서 떨리지 않게 간격을 둠)
        const float BackwardFrom = -0.35f, ForwardFrom = -0.1f;
        const float MaxLegTurn = 70f; // 상체는 조준 방향 그대로라 허리가 이보다 더 비틀리면 어색함

        const float StrideScale = 1.509f; // 컨트롤러의 보폭 값(PlayerSetup)을 잰 모델 배율 (키 1.5)

        readonly Animator _animator;
        readonly float _size = 1f;
        readonly PlayerWeapons _body;
        bool _backward;

        public CharacterMotion(Component root)
        {
            _body = root.GetComponentInChildren<PlayerWeapons>();
            foreach (var animator in root.GetComponentsInChildren<Animator>())
                foreach (var parameter in animator.parameters)
                    if (parameter.nameHash == Speed)
                    {
                        _animator = animator;
                        _size = animator.transform.lossyScale.y / StrideScale;
                        return;
                    }
        }

        /// <param name="velocity">초당 이동 (유닛/초)</param>
        /// <param name="facing">캐릭터가 바라보는 방향 (단위 벡터)</param>
        public void Show(Vector3 velocity, Vector3 facing)
        {
            if (_animator == null) return;
            var moving = velocity.sqrMagnitude > 0f;
            var turn = moving ? LegTurn(velocity, facing, ref _backward) : 0f;
            _animator.SetFloat(Speed, velocity.magnitude / _size); // 몸이 크면 보폭도 커서 그만큼 느리게 재생
            _animator.SetBool(Backward, moving && _backward);
            if (_body != null) _body.LegTurn = turn;
        }

        /// <summary>다리를 facing에서 돌릴 각도 (오른쪽이 +). 뒤로 걷을 때는 등 쪽 기준입니다.</summary>
        internal static float LegTurn(Vector3 velocity, Vector3 facing, ref bool backward)
        {
            backward = Vector3.Dot(velocity.normalized, facing) < (backward ? ForwardFrom : BackwardFrom);
            return Mathf.Clamp(Vector3.SignedAngle(backward ? -facing : facing, velocity, Vector3.up), -MaxLegTurn, MaxLegTurn);
        }
    }
}
