using UnityEngine;

namespace N3.Client.Battle
{
    /// <summary>포획형(Monster_6)의 오른팔을 판정과 같은 곳까지 늘립니다. Attack 클립은 팔 길이가 정해져 있어 애니메이션 뒤에 힘줄 뼈를 덮어씁니다.</summary>
    public sealed class GrabberArm : MonoBehaviour
    {
        const float ReturnSeconds = 0.25f;

        [Tooltip("팔꿈치 다음부터 손끝까지 차례로 (Tendon0R ~ GripR)")]
        [SerializeField] Transform[] bones;
        [SerializeField] SkinnedMeshRenderer skin;

        Vector3[] _posed;
        Vector3 _tip;
        float _weight; // 1 = 손끝이 _tip, 0 = 애니메이션 그대로

        /// <summary>팔을 뻗고 있음.</summary>
        internal bool Out { get; private set; }

        internal void Reach(Vector3 tip)
        {
            _tip = tip;
            _weight = 1f;
            Out = true;
            skin.updateWhenOffscreen = true; // 팔이 몸의 경계 밖으로 나가도 그려지게
        }

        /// <summary>놓음: 애니메이션 자세로 돌아감.</summary>
        internal void Return() => Out = false;

        void LateUpdate()
        {
            if (_weight <= 0f) return;
            if (!Out) _weight = Mathf.MoveTowards(_weight, 0f, Time.deltaTime / ReturnSeconds);
            if (_weight <= 0f) skin.updateWhenOffscreen = false;
            _posed ??= new Vector3[bones.Length];
            for (int i = 0; i < bones.Length; i++) _posed[i] = bones[i].position; // 부모를 옮기면 자식도 따라가므로 먼저 적어 둠
            var from = bones[0].parent.position;
            for (int i = 0; i < bones.Length; i++)
                bones[i].position = Vector3.Lerp(_posed[i], Vector3.Lerp(from, _tip, (i + 1f) / bones.Length), _weight);
        }
    }
}
