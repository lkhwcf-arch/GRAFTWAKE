using N3.Client.Testing;
using N3.Client.View;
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
        readonly GameObject _root;
        FogGap _gap;
        bool _backward;

        public CharacterMotion(Component root)
        {
            _root = root.gameObject;
            _root.AddComponent<FogWake>();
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
            if (Current != Pose.Standing) velocity = Vector3.zero; // 쓰러진 몸은 이동 애니·다리 비틀기 없음
            var moving = velocity.sqrMagnitude > 0f;
            var turn = moving ? LegTurn(velocity, facing, ref _backward) : 0f;
            _animator.SetFloat(Speed, velocity.magnitude / _size); // 몸이 크면 보폭도 커서 그만큼 느리게 재생
            _animator.SetBool(Backward, moving && _backward);
            if (_body != null) _body.LegTurn = turn;
        }

        /// <summary>
        /// 받은 상태의 몸 자세 (서버 권한). 사망은 서버가 "소생 제한 시간 초과"나 "광폭화 한계"로 실패를 확정했고 이 사람의 소생 시간이 0일 때만.
        /// 전원 쓰러짐 실패·1인 HP 0 은 쓰러짐(10_Down) 그대로.
        /// </summary>
        public static Pose PoseOf(bool downed, float reviveSecondsLeft, bool failed, string failReason)
        {
            if (!downed) return Pose.Standing;
            var dead = failed && reviveSecondsLeft <= 0f && (failReason == ReviveTimeoutReason || failReason == RageDeathReason);
            return dead ? Pose.Death : Pose.Down;
        }

        /// <summary>서버·LAN 호스트가 보내는 실패 사유 (ServerBattle·LanBattle 과 같은 문자열).</summary>
        public const string ReviveTimeoutReason = "소생 제한 시간 초과";
        /// <summary>광폭화 게이지가 가득 차 사망 (ServerBattle·LanBattle 과 같은 문자열).</summary>
        public const string RageDeathReason = "광폭화 한계";

        /// <summary>몸 전체 상태. Down = Player.controller 10_Down (HP 0 제압), Death = 10_Death (사망 확정).</summary>
        public enum Pose { Standing, Down, Death }

        internal static readonly int DownState = Animator.StringToHash("10_Down"), DeathState = Animator.StringToHash("10_Death"), HitState = Animator.StringToHash("09_Hit");
        public Pose Current { get; private set; }

        /// <summary>피격 움찔 (09_Hit 0.4초, 끝나면 컨트롤러가 든 무기의 대기 자세로). 서 있을 때만, 무기를 든 팔 레이어는 그대로.</summary>
        public void ShowHit()
        {
            if (_animator != null && Current == Pose.Standing) _animator.CrossFadeInFixedTime(HitState, 0.05f, 0, 0f);
        }
        int _standing;
        bool _rootMotion;
        float[] _layers;

        /// <summary>바뀔 때만 한 번 전환 (매 틱 다시 시작하지 않음). 쓰러짐·사망 동안 무기 IK·팔/장전 레이어·루트 모션을 끄고, 일어나면 그대로 되돌립니다.</summary>
        public void ShowPose(Pose pose)
        {
            if (_animator == null || pose == Current) return;
            if (Current == Pose.Standing)
            {
                _standing = _animator.GetCurrentAnimatorStateInfo(0).shortNameHash;
                _rootMotion = _animator.applyRootMotion;
                _layers = new float[_animator.layerCount];
                for (int i = 1; i < _layers.Length; i++) _layers[i] = _animator.GetLayerWeight(i);
                if (_body != null) { _body.StopReload(); _body.LegTurn = 0f; _body.enabled = false; }
                _animator.applyRootMotion = false;
                for (int i = 1; i < _layers.Length; i++) _animator.SetLayerWeight(i, 0f);
            }
            Current = pose;
            if (!_gap) _gap = _root.AddComponent<FogGap>();
            _gap.Open = pose != Pose.Standing;
            if (pose == Pose.Standing)
            {
                for (int i = 1; i < _layers.Length; i++) _animator.SetLayerWeight(i, _layers[i]);
                _animator.applyRootMotion = _rootMotion;
                if (_body != null) _body.enabled = true;
            }
            _animator.CrossFadeInFixedTime(pose == Pose.Down ? DownState : pose == Pose.Death ? DeathState : _standing, 0.15f, 0);
        }

        /// <summary>다리를 facing에서 돌릴 각도 (오른쪽이 +). 뒤로 걷을 때는 등 쪽 기준입니다.</summary>
        internal static float LegTurn(Vector3 velocity, Vector3 facing, ref bool backward)
        {
            backward = Vector3.Dot(velocity.normalized, facing) < (backward ? ForwardFrom : BackwardFrom);
            return Mathf.Clamp(Vector3.SignedAngle(backward ? -facing : facing, velocity, Vector3.up), -MaxLegTurn, MaxLegTurn);
        }
    }
}
