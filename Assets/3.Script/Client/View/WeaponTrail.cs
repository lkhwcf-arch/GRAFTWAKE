using System.Collections.Generic;
using UnityEngine;

namespace N3.Client.View
{
    /// <summary>
    /// 무기 교체·칼 휘두르기 모션 블러: 움직이는 무기는 선명하게 두고, 방금 지나온 자리에 옅은 무기 모양을 겹쳐 그려 번짐으로 보이게 합니다.
    /// 화면 전체 모션 블러(URP)는 무기 윤곽 안쪽만 흐려 무기가 사라져 보여서 쓰지 않습니다.
    /// 자리는 캐릭터 기준으로 기억하므로 달리기만으로는 번지지 않습니다.
    /// </summary>
    sealed class WeaponTrail
    {
        const float Seconds = 0.07f; // 번짐 길이 (지나온 시간)
        const int Copies = 30;
        const float Alpha = 0.1f; // 무기 바로 뒤 한 겹의 진하기. 뒤로 갈수록 0
        const float Bright = 1.7f; // 조명을 받지 않아 어두운 바닥에 묻히지 않게 무기 색보다 밝게

        static readonly int ColorId = Shader.PropertyToID("_Color"), TextureId = Shader.PropertyToID("_MainTex");
        static Material _material;
        static MaterialPropertyBlock _block;

        readonly List<(float time, Vector3 position, Quaternion rotation)> _path = new();
        Transform _item;
        Mesh _mesh;
        Texture _texture;

        /// <summary>매 프레임 무기 자리가 정해진 뒤 한 번. moving 이 없으면 새 자리는 남기지 않고 남은 번짐만 사라집니다.</summary>
        /// <param name="strength">진하기 배율. 칼은 얇아 겹이 거의 겹치지 않으므로 더 진하게</param>
        internal void Step(Transform moving, Transform root, float now, float strength = 1f)
        {
            if (moving != null)
            {
                if (moving != _item) Follow(moving);
                _path.Add((now, root.InverseTransformPoint(moving.position), Quaternion.Inverse(root.rotation) * moving.rotation));
            }
            while (_path.Count > 0 && _path[0].time < now - Seconds) _path.RemoveAt(0);
            if (_path.Count == 0 || _mesh == null) return;

            for (int copy = 1; copy <= Copies; copy++)
            {
                if (!Find(now - Seconds * copy / Copies, out var position, out var rotation)) continue;
                var matrix = Matrix4x4.TRS(root.TransformPoint(position), root.rotation * rotation, _item.lossyScale);
                Draw(_mesh, _texture, matrix, strength * Alpha * (Copies + 1 - copy) / Copies, Bright, _item.gameObject.layer);
            }
        }

        /// <summary>번짐 한 겹 (이번 프레임만). 대시 번짐(BodyTrail)도 씁니다.</summary>
        internal static void Draw(Mesh mesh, Texture texture, Matrix4x4 matrix, float alpha, float bright, int layer)
        {
            if (_material == null) _material = new Material(Shader.Find("Sprites/Default")); // 항상 빌드에 포함되는 셰이더 (GraphicsSettings)
            _block ??= new MaterialPropertyBlock();
            _block.SetTexture(TextureId, texture != null ? texture : Texture2D.whiteTexture);
            _block.SetColor(ColorId, new Color(bright, bright, bright, alpha));
            for (int part = 0; part < mesh.subMeshCount; part++)
                Graphics.DrawMesh(mesh, matrix, _material, layer, null, part, _block, false, false);
        }

        void Follow(Transform item)
        {
            _item = item;
            _path.Clear();
            var filter = item.GetComponentInChildren<MeshFilter>();
            _mesh = filter != null ? filter.sharedMesh : null;
            var renderer = item.GetComponentInChildren<MeshRenderer>();
            _texture = renderer != null && renderer.sharedMaterial != null ? renderer.sharedMaterial.mainTexture : null;
        }

        // 그 시각의 자리 (앞뒤 프레임 사이 보간). 기억한 구간 밖이면 없음
        internal bool Find(float time, out Vector3 position, out Quaternion rotation) => Find(_path, time, out position, out rotation);

        internal static bool Find(List<(float time, Vector3 position, Quaternion rotation)> path, float time, out Vector3 position, out Quaternion rotation)
        {
            position = default;
            rotation = Quaternion.identity;
            for (int i = path.Count - 2; i >= 0; i--)
            {
                if (path[i].time > time) continue;
                if (path[i + 1].time < time) return false; // 이미 멈춘 뒤
                var t = Mathf.InverseLerp(path[i].time, path[i + 1].time, time);
                position = Vector3.Lerp(path[i].position, path[i + 1].position, t);
                rotation = Quaternion.Slerp(path[i].rotation, path[i + 1].rotation, t);
                return true;
            }
            return false;
        }
    }
}
