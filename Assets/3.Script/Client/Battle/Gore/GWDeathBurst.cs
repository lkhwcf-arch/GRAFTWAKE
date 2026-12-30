using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace N3.Client.Battle
{
    /// <summary>
    /// 몬스터가 죽은 순간부터 쓰러지는 동안 몸이 재·검은 연기·피안개로 흩어지고, 바닥에 닿을 즈음 완전히 사라짐 (화면만, GW_BloodMist_v08).
    /// 몸은 사망 동작을 그대로 재생하고 재질만 GWAshBody 로 바꿉니다. 흩어지는 무늬는 몸통 뼈를 따라가 쓰러지는 동안 미끄러지지 않습니다.
    /// 동시에 Slots 마리까지, 넘으면 가장 오래된 효과를 바꿔 씁니다.
    /// </summary>
    public sealed class GWDeathBurst : MonoBehaviour
    {
        const int Slots = 16, Samples = 256, Soot = 18, Ash = 196; // 0~Soot 검은 연기, ~Ash 재, 나머지 피안개
        const int Steps = 16; // GWAshField.cginc 의 _GWPath 크기
        const float Linger = 0.8f; // 마지막에 나온 입자가 사라질 때까지
        static readonly int OriginId = Shader.PropertyToID("_GWOrigin"), PushId = Shader.PropertyToID("_GWPush"), PhaseId = Shader.PropertyToID("_GWT"),
            AgeId = Shader.PropertyToID("_GWAge"), UndoId = Shader.PropertyToID("_GWUndo"), PathId = Shader.PropertyToID("_GWPath"),
            BaseId = Shader.PropertyToID("_GWBase"), BaseMapId = Shader.PropertyToID("_BaseMap");
        static GWDeathBurst _current;

        sealed class Shot
        {
            public readonly MaterialPropertyBlock Block = new MaterialPropertyBlock();
            public readonly Matrix4x4[] Path = new Matrix4x4[Steps]; // 죽은 자세 → 그 시각의 자세. 입자가 나온 자리
            public SkinnedMeshRenderer Body;
            public Transform Bone;
            public Matrix4x4 Undo;
            public Mesh Cloud;
            public float Age, Seconds;
            public int Layer;
            public bool Busy;
        }

        readonly Shot[] _shots = new Shot[Slots];
        readonly List<Vector3> _vertices = new List<Vector3>(4096);
        readonly Vector3[] _positions = new Vector3[Samples * 4];
        readonly Vector2[] _corners = new Vector2[Samples * 4];
        readonly Vector4[] _motion = new Vector4[Samples * 4], _data = new Vector4[Samples * 4];
        readonly int[] _triangles = new int[Samples * 6];
        Material _ash, _dust;
        Mesh _pose;
        int _next;

        /// <param name="seconds">죽은 순간부터 몸이 완전히 사라질 때까지 (MonsterDeath.FallSeconds)</param>
        public static void Queue(Transform body, Vector3 chest, Vector3 direction, float radius, float seconds)
        {
            if (!Application.isPlaying) return;
            var skin = body.GetComponentInChildren<SkinnedMeshRenderer>();
            if (!skin || !skin.enabled || !skin.sharedMesh) return;
            if (!_current)
            {
                Shader ash = Resources.Load<Shader>("GWAshBody"), dust = Resources.Load<Shader>("GWAshDust");
                if (!ash || !dust || !ash.isSupported || !dust.isSupported) return;
                _current = new GameObject("GW Ash Burst").AddComponent<GWDeathBurst>();
                _current.Prepare(ash, dust);
            }
            if (body.TryGetComponent(out HitFlash flash)) flash.End(); // 끝나면서 원래 재질로 되돌리지 않게 먼저 끝냄
            _current.Begin(skin, chest, direction, Mathf.Clamp(radius * 1.55f, 0.85f, 1.6f), seconds);
        }

        void Prepare(Shader ash, Shader dust)
        {
            _ash = new Material(ash);
            _dust = new Material(dust);
            _pose = new Mesh { name = "GW death pose" };
            _pose.MarkDynamic();
            for (int i = 0; i < Slots; i++) _shots[i] = new Shot();
            for (int i = 0; i < Samples; i++)
            {
                int v = i * 4, t = i * 6;
                _corners[v] = new Vector2(-1f, -1f);
                _corners[v + 1] = new Vector2(-1f, 1f);
                _corners[v + 2] = new Vector2(1f, 1f);
                _corners[v + 3] = new Vector2(1f, -1f);
                _triangles[t] = _triangles[t + 3] = v;
                _triangles[t + 1] = v + 1;
                _triangles[t + 2] = _triangles[t + 4] = v + 2;
                _triangles[t + 5] = v + 3;
            }
        }

        void Begin(SkinnedMeshRenderer skin, Vector3 chest, Vector3 direction, float scale, float seconds)
        {
            var shot = _shots[_next];
            _next = (_next + 1) % Slots;
            if (shot.Busy) Hide(shot);
            shot.Busy = true;
            shot.Body = skin;
            shot.Bone = Nearest(skin, chest);
            shot.Undo = Pose(shot.Bone).inverse;
            shot.Layer = skin.gameObject.layer;
            shot.Age = 0f;
            shot.Seconds = seconds;
            Scatter(shot, chest, direction, scale);

            shot.Block.Clear();
            shot.Block.SetVector(OriginId, new Vector4(chest.x, chest.y, chest.z, 1f / scale));
            shot.Block.SetVector(PushId, direction);
            var map = skin.sharedMaterial && skin.sharedMaterial.HasTexture(BaseMapId) ? skin.sharedMaterial.GetTexture(BaseMapId) : null;
            shot.Block.SetTexture(BaseId, map ? map : Texture2D.grayTexture);

            var materials = new Material[skin.sharedMesh.subMeshCount];
            for (int i = 0; i < materials.Length; i++) materials[i] = _ash;
            skin.sharedMaterials = materials;
            enabled = true;
        }

        /// <summary>가슴에서 가장 가까운 뼈. 루트 뼈는 쓰러질 때 움직이지 않는 모델이 있어 쓰지 않습니다.</summary>
        static Transform Nearest(SkinnedMeshRenderer skin, Vector3 chest)
        {
            var bones = skin.bones;
            var best = skin.transform;
            var least = float.MaxValue;
            for (int i = 0; i < bones.Length; i++)
            {
                if (!bones[i] || bones[i] == skin.rootBone && bones.Length > 1) continue;
                var gap = (bones[i].position - chest).sqrMagnitude;
                if (gap >= least) continue;
                least = gap;
                best = bones[i];
            }
            return best;
        }

        static Matrix4x4 Pose(Transform bone) => Matrix4x4.TRS(bone.position, bone.rotation, Vector3.one);

        /// <summary>죽은 자세의 몸 표면에서 입자 자리를 고름. 날아가는 건 GWAshDust 의 정점 셰이더가 처리해 한 번만 올립니다.</summary>
        void Scatter(Shot shot, Vector3 chest, Vector3 direction, float scale)
        {
            shot.Body.BakeMesh(_pose, true);
            _pose.GetVertices(_vertices);
            var world = shot.Body.transform.localToWorldMatrix;
            for (int i = 0; i < Samples; i++)
            {
                var site = world.MultiplyPoint3x4(_vertices[Random.Range(0, _vertices.Count)]);
                var turn = Random.value * 2f * Mathf.PI;
                var velocity = new Vector3(Mathf.Sin(turn), 0f, Mathf.Cos(turn)) * Random.Range(0.5f, 2.9f)
                    + direction * Random.Range(0.65f, 3.15f) + Vector3.up * Random.Range(0.55f, 3f);
                int kind;
                float life, size;
                if (i < Soot) (kind, life, size, velocity) = (0, Random.Range(0.42f, 0.67f), Random.Range(0.22f, 0.47f), velocity * 0.38f);
                else if (i < Ash) (kind, life, size) = (1, Random.Range(0.34f, 0.79f), Random.Range(0.014f, 0.049f));
                else (kind, life, size, velocity) = (2, Random.Range(0.17f, 0.49f), Random.Range(0.28f, 0.4f), velocity * 2.1f);
                velocity *= scale;
                var data = new Vector4(life, size * scale, kind, Random.value);
                for (int v = i * 4; v < i * 4 + 4; v++)
                {
                    _positions[v] = site;
                    _motion[v] = new Vector4(velocity.x, velocity.y, velocity.z, shot.Seconds);
                    _data[v] = data;
                }
            }
            var fresh = !shot.Cloud;
            if (fresh)
            {
                shot.Cloud = new Mesh { name = "GW smoke, ash and blood mist" };
                shot.Cloud.MarkDynamic();
            }
            shot.Cloud.vertices = _positions;
            if (fresh)
            {
                shot.Cloud.uv = _corners;
                shot.Cloud.triangles = _triangles;
            }
            shot.Cloud.SetUVs(1, _motion);
            shot.Cloud.SetUVs(2, _data);
            shot.Cloud.bounds = new Bounds(chest, Vector3.one * 22f * scale);
        }

        void LateUpdate() // 사망 동작과 밀려남이 끝난 자세로
        {
            var busy = false;
            for (int i = 0; i < Slots; i++)
            {
                var shot = _shots[i];
                if (!shot.Busy) continue;
                busy = true;
                var phase = Mathf.Clamp01(shot.Age / shot.Seconds);
                if (shot.Body && shot.Bone)
                {
                    var moved = Pose(shot.Bone) * shot.Undo;
                    for (int step = (int)(phase * (Steps - 1)); step < Steps && phase < 1f; step++) shot.Path[step] = moved;
                    shot.Block.SetMatrix(UndoId, moved.inverse);
                }
                shot.Block.SetMatrixArray(PathId, shot.Path);
                shot.Block.SetFloat(PhaseId, phase);
                shot.Block.SetFloat(AgeId, shot.Age);
                if (phase >= 1f) Hide(shot);
                else if (shot.Body) shot.Body.SetPropertyBlock(shot.Block);
                Graphics.DrawMesh(shot.Cloud, Matrix4x4.identity, _dust, shot.Layer, null, 0, shot.Block, ShadowCastingMode.Off, false, null, LightProbeUsage.Off);
                shot.Busy = shot.Age < shot.Seconds + Linger;
                shot.Age += Time.deltaTime;
            }
            enabled = busy;
        }

        static void Hide(Shot shot)
        {
            if (shot.Body) shot.Body.enabled = false;
            shot.Body = null;
        }

        void OnDestroy()
        {
            for (int i = 0; i < Slots; i++)
                if (_shots[i] != null && _shots[i].Cloud) Destroy(_shots[i].Cloud);
            Destroy(_pose);
            Destroy(_ash);
            Destroy(_dust);
        }
    }
}
