using UnityEngine;

namespace N3.Client.Battle
{
    /// <summary>
    /// 캐릭터 모델의 이동 애니메이션. 속도와 바라보는 방향만 받아 Player.controller의 Speed·Backward를 바꿉니다.
    /// 로컬 시험(TestCubeWasdMover)과 전투 화면(BattleWorld)이 같이 씁니다. 해당 Animator가 없으면(임시 큐브) 아무 일도 하지 않습니다.
    /// </summary>
    public sealed class CharacterMotion
    {
        static readonly int Speed = Animator.StringToHash("Speed");
        static readonly int Backward = Animator.StringToHash("Backward");
        // 바라보는 방향에서 약 110° 넘게 벗어나 움직이면 뒤로 걷기
        const float BackwardDot = -0.35f;

        readonly Animator _animator;

        public CharacterMotion(Component root)
        {
            foreach (var animator in root.GetComponentsInChildren<Animator>())
                foreach (var parameter in animator.parameters)
                    if (parameter.nameHash == Speed) { _animator = animator; return; }
        }

        /// <param name="velocity">초당 이동 (유닛/초)</param>
        /// <param name="facing">캐릭터가 바라보는 방향 (단위 벡터)</param>
        public void Show(Vector3 velocity, Vector3 facing)
        {
            if (_animator == null) return;
            _animator.SetFloat(Speed, velocity.magnitude);
            if (velocity.sqrMagnitude > 0f) _animator.SetBool(Backward, Vector3.Dot(velocity.normalized, facing) < BackwardDot);
        }
    }
}
