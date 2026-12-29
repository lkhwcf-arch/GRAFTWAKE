using System.Collections.Generic;
using UnityEngine;

namespace N3.Client.View
{
    /// <summary>
    /// 대시 모션 블러: 몸은 선명하게 두고, 방금 지나온 길에 지금 자세의 몸과 무기를 옅게 겹쳐 그립니다. 대시마다 Play 한 번 (BattleFx.Dash).
    /// </summary>
    [DefaultExecutionOrder(100)] // PlayerWeapons 가 이번 프레임 자세를 정한 뒤
    sealed class BodyTrail : MonoBehaviour
    {
        internal const float Seconds = 0.09f; // 번짐 길이 (지나온 시간)
        const int Copies = 24;
        const float Alpha = 0.045f, Bright = 1.9f; // 조명을 받지 않아 어두운 바닥에 묻히지 않게 몸 색보다 밝게
        const float MinOffset = 0.08f; // 이보다 가까운 겹은 몸 위에 그대로 덮여 생략 (벽에 막힌 대시 포함)

        static readonly List<Renderer> Found = new();

        readonly List<(float time, Vector3 position, Quaternion rotation)> _path = new();
        readonly List<(Renderer renderer, Mesh mesh, Mesh baked, Texture texture)> _parts = new();
        float _until;

        internal static void Play(Transform body, float seconds)
        {
            if (!body.TryGetComponent(out BodyTrail trail)) trail = body.gameObject.AddComponent<BodyTrail>();
            trail.Begin(Time.time + seconds);
        }

        void Begin(float until)
        {
            _until = until;
            _path.Clear();
            _path.Add((Time.time, transform.position, Quaternion.identity));
            Collect();
            enabled = true;
        }

        void LateUpdate()
        {
            var now = Time.time;
            if (now <= _until) _path.Add((now, transform.position, Quaternion.identity));
            while (_path.Count > 0 && _path[0].time < now - Seconds) _path.RemoveAt(0);
            if (_path.Count == 0)
            {
                enabled = false;
                return;
            }
            for (int i = 0; i < _parts.Count; i++)
                if (_parts[i].baked && _parts[i].renderer) ((SkinnedMeshRenderer)_parts[i].renderer).BakeMesh(_parts[i].baked, true);
            for (int copy = 1; copy <= Copies; copy++)
            {
                if (!WeaponTrail.Find(_path, now - Seconds * copy / Copies, out var position, out _)) continue; // 방향은 쓰지 않음
                var offset = position - transform.position;
                if (offset.sqrMagnitude < MinOffset * MinOffset) continue;
                var alpha = Alpha * (Copies + 1 - copy) / Copies;
                for (int i = 0; i < _parts.Count; i++)
                {
                    var part = _parts[i];
                    if (!part.renderer || !part.renderer.enabled || !part.renderer.gameObject.activeInHierarchy) continue;
                    WeaponTrail.Draw(part.mesh, part.texture, Matrix4x4.Translate(offset) * part.renderer.localToWorldMatrix, alpha, Bright, gameObject.layer);
                }
            }
        }

        void OnDestroy() => Release();

        // 대시마다 다시 찾음 (그 사이 바뀐 무기·이펙트). 빛기둥·광폭화 빛 같은 반투명은 제외
        void Collect()
        {
            Release();
            GetComponentsInChildren(Found);
            for (int i = 0; i < Found.Count; i++)
            {
                var material = Found[i].sharedMaterial;
                if (!material || material.renderQueue >= (int)UnityEngine.Rendering.RenderQueue.GeometryLast) continue;
                if (Found[i] is SkinnedMeshRenderer skin && skin.sharedMesh)
                {
                    var baked = new Mesh { name = "BodyTrail" };
                    _parts.Add((skin, baked, baked, material.mainTexture));
                }
                else if (Found[i] is MeshRenderer && Found[i].TryGetComponent(out MeshFilter filter) && filter.sharedMesh)
                    _parts.Add((Found[i], filter.sharedMesh, null, material.mainTexture));
            }
            Found.Clear();
        }

        void Release()
        {
            for (int i = 0; i < _parts.Count; i++) if (_parts[i].baked) Destroy(_parts[i].baked);
            _parts.Clear();
        }
    }
}
