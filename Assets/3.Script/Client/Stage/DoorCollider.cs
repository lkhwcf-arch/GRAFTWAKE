using System;
using UnityEngine;

namespace N3.Client.Testing
{
    /// <summary>
    /// 로컬 테스트용. 문짝이 닫힌 자세일 때만 문 콜라이더를 켭니다.
    /// 기믹 상태가 아니라 실제 문짝을 보므로, 기믹 해결·기믹 테스트 창 재생 등 어떤 방법으로 열어도 보이는 것과 막히는 것이 같습니다.
    /// </summary>
    [RequireComponent(typeof(BoxCollider)), DisallowMultipleComponent]
    public sealed class DoorCollider : MonoBehaviour
    {
        [Tooltip("애니메이션으로 움직이는 문짝. 씬에 닫힌 자세로 놓여 있어야 합니다")]
        [SerializeField] Transform[] leaves = Array.Empty<Transform>();

        BoxCollider _box;
        Matrix4x4[] _closed;

        void Awake()
        {
            _box = GetComponent<BoxCollider>();
            _closed = Array.ConvertAll(leaves, leaf => leaf.localToWorldMatrix);
        }

        // Animator가 자세를 바꾼 뒤
        void LateUpdate()
        {
            var closed = true;
            for (int i = 0; i < leaves.Length; i++) closed &= Same(leaves[i].localToWorldMatrix, _closed[i]);
            _box.enabled = closed;
        }

        static bool Same(Matrix4x4 a, Matrix4x4 b)
        {
            for (int i = 0; i < 16; i++)
                if (Mathf.Abs(a[i] - b[i]) > 0.01f) return false;
            return true;
        }
    }
}
