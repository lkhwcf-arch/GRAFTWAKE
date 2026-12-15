using System;
using System.Collections.Generic;
using System.Linq;
using N3.Shared.Characters;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;

namespace N3.Client.Testing
{
    /// <summary>
    /// Local visual test: 1 = blade, 2 = rifle, 3 = shotgun, same key again stows.
    /// Plays 08_*_Draw / 08_*_Stow and moves the weapon between its body slot and the right hand
    /// at the moment the hand reaches it. Grip pose and swap times are filled in by
    /// N3 > 플레이어 > 통합 FBX 연결 (PlayerSetup); tweak them in Play mode if a hand looks off.
    /// Not networked: the Mirror player will drive Toggle() from synced state later.
    /// </summary>
    public sealed class PlayerWeapons : MonoBehaviour
    {
        // Values match the Animator "Weapon" int (PlayerSetup) and the 08_<Kind>_Draw clip names.
        public enum Kind { None, Blade, Rifle, Shotgun }

        [Serializable]
        public sealed class Slot
        {
            public Kind kind;
            [Tooltip("Shotgun: left empty, built at runtime from the skinned mesh (gun part only, strap stays on the body).")]
            public Transform item;
            [Tooltip("Bone the item is held on: right hand (blade) or chest (guns, stock against the shoulder).")]
            public Transform hand;
            public Vector3 gripPosition;
            public Quaternion gripRotation = Quaternion.identity;
            public Vector3 gripScale = Vector3.one;
            [Range(0f, 1f)] public float drawSwap = 0.5f;
            [Range(0f, 1f)] public float stowSwap = 0.5f;
            [Tooltip("Guns: both hands reach the item by IK. Points and axes are in item space (fist center, index-side axis, finger direction).")]
            public bool twoHanded;
            public Vector3 rightPoint, rightAcross, rightStraight;
            public Vector3 leftPoint, leftAcross, leftStraight;

            [NonSerialized] public Transform stowParent;
            [NonSerialized] public Vector3 stowPosition, stowScale;
            [NonSerialized] public Quaternion stowRotation;
        }

        private const string WeaponParameter = "Weapon";
        private const string ArmsLayer = "Arms";
        private const float FadeSeconds = 0.1f;
        // The hand of the gun draw clips stops ~15 cm short of the stowed gun, so the gun glides instead of jumping.
        private const float GlideSeconds = 0.15f;
        private const float ArmsBlendSeconds = 0.2f;
        private const float CurlBlendSeconds = 0.15f;
        // Blade (forward grip): the wrist turns so the tip points this many degrees above the facing direction, edge down.
        private const float BladeRaise = 35f;

        [SerializeField] private Animator animator;
        [SerializeField] private Slot[] slots = Array.Empty<Slot>();
        [SerializeField] private SkinnedMeshRenderer shotgunSkin;
        [SerializeField] private string shotgunBone = "mixamorig:Spine2";

        // Every player shares one split of the same shotgun mesh.
        private static readonly Dictionary<Mesh, (Mesh gun, Mesh strap)> SplitCache = new();

        private Kind _armed;
        private Kind _pending;
        private Slot _busy;
        private bool _drawing;
        private bool _swapped;
        private float _elapsed;
        private float _length;
        private bool _hasWeaponParameter;
        private int _armsLayer = -1;
        private Transform _gliding;
        private Vector3 _glideFromPosition, _glideToPosition, _glideFromScale, _glideToScale;
        private Quaternion _glideFromRotation, _glideToRotation;
        private float _glideTime;
        // Clip finger poses are open hands; fingers are closed around the handle after the Animator each frame.
        private HandGrip _rightGrip, _leftGrip;
        private Slot _inHand;
        private float _rightCurl, _leftCurl, _reach;

        public Kind Armed => _armed;

        private void Awake()
        {
            if (animator == null) animator = GetComponentInChildren<Animator>();
            _hasWeaponParameter = animator != null && animator.parameters.Any(p => p.name == WeaponParameter);
            _armsLayer = animator != null ? animator.GetLayerIndex(ArmsLayer) : -1;
            Transform[] bones = GetComponentsInChildren<Transform>(true);
            _rightGrip = new HandGrip(bones.FirstOrDefault(t => t.name == "mixamorig:RightHand"), true);
            _leftGrip = new HandGrip(bones.FirstOrDefault(t => t.name == "mixamorig:LeftHand"), false);
            foreach (Slot slot in slots)
            {
                if (slot.kind == Kind.Shotgun) BuildShotgun(slot);
                if (slot.item == null) continue;
                slot.stowParent = slot.item.parent;
                slot.stowPosition = slot.item.localPosition;
                slot.stowRotation = slot.item.localRotation;
                slot.stowScale = slot.item.localScale;
            }
        }

        private void Update()
        {
            Keyboard keys = Keyboard.current;
            if (keys != null)
            {
                if (keys.digit1Key.wasPressedThisFrame) Toggle(Kind.Blade);
                else if (keys.digit2Key.wasPressedThisFrame) Toggle(Kind.Rifle);
                else if (keys.digit3Key.wasPressedThisFrame) Toggle(Kind.Shotgun);
            }
            Advance(Time.deltaTime);
            Glide(Time.deltaTime);
            BlendArms(Time.deltaTime);
        }

        private void LateUpdate()
        {
            float step = Time.deltaTime / CurlBlendSeconds;
            // Once drawn, guns get both hands by IK and the blade hand turns the tip forward; during draw/stow the clip moves the arms.
            bool holding = _inHand != null && _armed != Kind.None && _busy == null;
            _rightCurl = Mathf.MoveTowards(_rightCurl, _inHand != null && (!_inHand.twoHanded || holding) ? 1f : 0f, step);
            _leftCurl = Mathf.MoveTowards(_leftCurl, holding && _inHand.twoHanded ? 1f : 0f, step);
            _reach = Mathf.MoveTowards(_reach, holding ? 1f : 0f, step);
            _rightGrip.CurlFist(_rightCurl);
            _leftGrip.CurlSupport(_leftCurl);
            if (_reach > 0f && _inHand != null && !_inHand.twoHanded && _rightGrip.Fist(out Vector3 fist, out _, out _))
            {
                Vector3 tip = Quaternion.AngleAxis(-BladeRaise, transform.right) * transform.forward;
                _rightGrip.Reach(fist, tip, Vector3.ProjectOnPlane(-transform.up, tip), _reach);
            }
            else if (_reach > 0f && _inHand != null && _inHand.twoHanded)
            {
                Transform item = _inHand.item;
                _rightGrip.Reach(item.TransformPoint(_inHand.rightPoint), item.TransformDirection(_inHand.rightAcross), item.TransformDirection(_inHand.rightStraight), _reach);
                _leftGrip.Reach(item.TransformPoint(_inHand.leftPoint), item.TransformDirection(_inHand.leftAcross), item.TransformDirection(_inHand.leftStraight), _reach);
            }
        }

        // While a weapon is in hand the upper body keeps its hold pose over Run / back-walk legs; draw/stow clips play full body.
        private void BlendArms(float deltaTime)
        {
            if (_armsLayer < 0) return;
            float target = _armed != Kind.None && _busy == null ? 1f : 0f;
            float weight = Mathf.MoveTowards(animator.GetLayerWeight(_armsLayer), target, deltaTime / ArmsBlendSeconds);
            animator.SetLayerWeight(_armsLayer, weight);
        }

        /// <summary>Draws the weapon, stows it if already in hand, or swaps (stow, then draw).</summary>
        public void Toggle(Kind kind)
        {
            if (_busy != null || kind == Kind.None) return;
            if (_armed == kind)
            {
                Begin(Find(kind), false);
            }
            else if (_armed != Kind.None)
            {
                _pending = kind;
                Begin(Find(_armed), false);
            }
            else
            {
                Begin(Find(kind), true);
            }
        }

        private Slot Find(Kind kind) => slots.FirstOrDefault(s => s.kind == kind && s.item != null && s.hand != null);

        private void Begin(Slot slot, bool draw)
        {
            if (slot == null)
            {
                _pending = Kind.None;
                return;
            }
            _busy = slot;
            _drawing = draw;
            _swapped = false;
            _elapsed = 0f;
            string clip = $"08_{slot.kind}_{(draw ? "Draw" : "Stow")}";
            _length = ClipLength(clip);
            if (!draw) SetWeapon(Kind.None);
            if (_length > 0f) animator.CrossFadeInFixedTime(clip, FadeSeconds);
        }

        private void Advance(float deltaTime)
        {
            if (_busy == null) return;
            _elapsed += deltaTime;
            float progress = _length > 0f ? _elapsed / _length : 1f;
            if (!_swapped && progress >= (_drawing ? _busy.drawSwap : _busy.stowSwap))
            {
                _swapped = true;
                Attach(_busy, _drawing);
            }
            if (progress < 1f) return;

            Slot done = _busy;
            _busy = null;
            _armed = _drawing ? done.kind : Kind.None;
            // Clip ends into 05_Idle; Weapon then moves the Animator on to the 05_<Kind> hold pose.
            if (_drawing) SetWeapon(done.kind);
            if (!_drawing && _pending != Kind.None)
            {
                Kind next = _pending;
                _pending = Kind.None;
                Begin(Find(next), true);
            }
        }

        private void SetWeapon(Kind kind)
        {
            if (_hasWeaponParameter) animator.SetInteger(WeaponParameter, (int)kind);
        }

        private float ClipLength(string clip)
        {
            if (animator == null || animator.runtimeAnimatorController == null) return 0f;
            AnimationClip found = animator.runtimeAnimatorController.animationClips.FirstOrDefault(c => c.name == clip);
            return found != null ? found.length : 0f;
        }

        private void Attach(Slot slot, bool toHand)
        {
            FinishGlide();
            Transform item = slot.item;
            _inHand = toHand ? slot : null;
            item.SetParent(toHand ? slot.hand : slot.stowParent, true);
            _gliding = item;
            _glideTime = 0f;
            _glideFromPosition = item.localPosition;
            _glideFromRotation = item.localRotation;
            _glideFromScale = item.localScale;
            _glideToPosition = toHand ? slot.gripPosition : slot.stowPosition;
            _glideToRotation = toHand ? slot.gripRotation : slot.stowRotation;
            _glideToScale = toHand ? slot.gripScale : slot.stowScale;
        }

        private void Glide(float deltaTime)
        {
            if (_gliding == null) return;
            _glideTime += deltaTime;
            float t = Mathf.SmoothStep(0f, 1f, _glideTime / GlideSeconds);
            _gliding.localPosition = Vector3.Lerp(_glideFromPosition, _glideToPosition, t);
            _gliding.localRotation = Quaternion.Slerp(_glideFromRotation, _glideToRotation, t);
            _gliding.localScale = Vector3.Lerp(_glideFromScale, _glideToScale, t);
            if (t >= 1f) _gliding = null;
        }

        private void FinishGlide()
        {
            if (_gliding == null) return;
            _glideTime = GlideSeconds;
            Glide(0f);
        }

        // The shotgun and its strap are one mesh skinned to the body. Gun vertices are bound 100% to
        // Spine2, so they are baked into a rigid mesh parented to Spine2 (same look when stowed) that can
        // move to the hand; the strap keeps the rest of the skinned mesh.
        private void BuildShotgun(Slot slot)
        {
            if (shotgunSkin == null || slot.item != null) return;
            int bone = Array.FindIndex(shotgunSkin.bones, b => b != null && b.name == shotgunBone);
            Mesh source = shotgunSkin.sharedMesh;
            if (bone < 0 || source == null || !source.isReadable)
            {
                Debug.LogWarning($"{nameof(PlayerWeapons)} on '{name}': shotgun mesh is missing, not readable or has no '{shotgunBone}' bone. Shotgun stays on the back.", this);
                return;
            }
            if (!SplitCache.TryGetValue(source, out var parts))
            {
                parts = Split(source, bone);
                SplitCache[source] = parts;
            }
            shotgunSkin.sharedMesh = parts.strap;
            var gun = new GameObject("Shotgun_Gun", typeof(MeshFilter), typeof(MeshRenderer));
            gun.transform.SetParent(shotgunSkin.bones[bone], false);
            gun.GetComponent<MeshFilter>().sharedMesh = parts.gun;
            gun.GetComponent<MeshRenderer>().sharedMaterial = shotgunSkin.sharedMaterial;
            slot.item = gun.transform;
        }

        private static (Mesh gun, Mesh strap) Split(Mesh source, int bone)
        {
            BoneWeight[] weights = source.boneWeights;
            var rigid = new bool[weights.Length];
            for (int i = 0; i < weights.Length; i++)
                rigid[i] = weights[i].boneIndex0 == bone && weights[i].weight0 >= 0.999f;

            int[] triangles = source.triangles;
            var gun = new List<int>(triangles.Length);
            var strap = new List<int>();
            for (int t = 0; t < triangles.Length; t += 3)
            {
                List<int> target = rigid[triangles[t]] && rigid[triangles[t + 1]] && rigid[triangles[t + 2]] ? gun : strap;
                target.Add(triangles[t]);
                target.Add(triangles[t + 1]);
                target.Add(triangles[t + 2]);
            }
            return (Compact(source, gun, source.bindposes[bone], "Shotgun_Gun"), Compact(source, strap, null, "Shotgun_Strap"));
        }

        // Copies only the vertices the triangles use. bake != null: rigid mesh in that bone's space, else stays skinned.
        private static Mesh Compact(Mesh source, List<int> triangles, Matrix4x4? bake, string meshName)
        {
            var remap = new Dictionary<int, int>();
            var used = new List<int>();
            var indices = new int[triangles.Count];
            for (int i = 0; i < triangles.Count; i++)
            {
                if (!remap.TryGetValue(triangles[i], out int index))
                {
                    index = used.Count;
                    remap[triangles[i]] = index;
                    used.Add(triangles[i]);
                }
                indices[i] = index;
            }

            Matrix4x4 m = bake ?? Matrix4x4.identity;
            Vector3[] vertices = source.vertices;
            Vector3[] normals = source.normals;
            Vector4[] tangents = source.tangents;
            Vector2[] uv = source.uv;
            var mesh = new Mesh { name = meshName, indexFormat = used.Count > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16 };
            mesh.SetVertices(used.Select(i => m.MultiplyPoint3x4(vertices[i])).ToList());
            if (normals.Length > 0) mesh.SetNormals(used.Select(i => m.MultiplyVector(normals[i]).normalized).ToList());
            if (tangents.Length > 0)
                mesh.SetTangents(used.Select(i =>
                {
                    Vector3 d = m.MultiplyVector(tangents[i]).normalized;
                    return new Vector4(d.x, d.y, d.z, tangents[i].w);
                }).ToList());
            if (uv.Length > 0) mesh.SetUVs(0, used.Select(i => uv[i]).ToList());
            mesh.SetTriangles(indices, 0);
            if (bake == null)
            {
                BoneWeight[] weights = source.boneWeights;
                mesh.boneWeights = used.Select(i => weights[i]).ToArray();
                mesh.bindposes = source.bindposes;
            }
            mesh.RecalculateBounds();
            return mesh;
        }
    }
}
