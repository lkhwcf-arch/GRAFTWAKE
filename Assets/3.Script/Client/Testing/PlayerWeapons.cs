using System;
using System.Collections.Generic;
using System.Linq;
using N3.Shared.Characters;
using UnityEngine;
using UnityEngine.Rendering;

namespace N3.Client.Testing
{
    /// <summary>
    /// Weapon visuals: Toggle() draws, stows or swaps. Reads no input, so copies shown for other players stay still.
    /// Plays 08_*_Draw / 08_*_Stow on the arms only and moves the weapon between its body slot and the hand
    /// at the moment the hand reaches it. The legs keep following the movement (LegTurn, set by CharacterMotion)
    /// and the chest keeps aiming. Grip pose, aim pose and swap times are filled in by
    /// N3 > 플레이어 > 통합 FBX 연결 (PlayerSetup); tweak them in Play mode if a hand looks off.
    /// Local test keys 1/2/3 are in TestCubeWasdMover. Not networked yet: battle.proto has no weapon state.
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
            [Tooltip("Chest and head rotation of the hold pose, relative to the character root.")]
            public Quaternion chest = Quaternion.identity, head = Quaternion.identity;
            [Tooltip("Guns: both hands stay on the item by IK. Blade: only the right hand, when it meets the sheath. Points and axes are in item space (fist center, index-side axis, finger direction).")]
            public bool twoHanded;
            public Vector3 rightPoint, rightAcross, rightStraight;
            public Vector3 leftPoint, leftAcross, leftStraight;

            [NonSerialized] public Vector3? muzzle;
            [NonSerialized] public Transform stowParent;
            [NonSerialized] public Vector3 stowPosition, stowScale;
            [NonSerialized] public Quaternion stowRotation;
        }

        private const string WeaponParameter = "Weapon";
        private const string ArmsLayer = "Arms";
        private static readonly int Backward = Animator.StringToHash("Backward");
        private const float FadeSeconds = 0.15f;
        private const float BladeGlideSeconds = 0.15f;
        // The right hand carries a gun between the body and the shoulder in this time, swinging out to the side so it does not cut through the body.
        private const float GunGlideSeconds = 0.35f, GunGlideSide = 0.25f;
        private const float ArmsBlendSeconds = 0.2f;
        private const float AimBlendSeconds = 0.1f;
        private const float ReachSeconds = 0.2f;
        // Swapping skips the arms-down start of the draw clip: it begins this long before the hand takes the weapon.
        private const float SwapLeadSeconds = 2f * ReachSeconds;
        private const string ReloadClip = "02_Reload";
        private static readonly int ReloadSpeed = Animator.StringToHash("ReloadSpeed");
        // Part of the reload (0..1) after which the left hand goes back to the handguard.
        private const float ReloadHandBack = 0.8f;
        // Recoil: gun pushed back (character is 1 high), muzzle and chest tipped up (degrees), time to settle to a third.
        // The 06_* clips hold one still pose, so there is no recoil motion to play.
        private static readonly (float back, float muzzle, float chest, float seconds) RifleKick = (0.08f, 4f, 3f, 0.06f), ShotgunKick = (0.15f, 12f, 9f, 0.13f);
        private const float LegTurnSpeed = 600f; // degrees per second
        // Gun change (Equip with a switch time): the new gun does one full flip around the grip, drawn after the hands are placed so they stay put.
        private const float SpinSeconds = 0.3f;
        // The 05_Blade clip keeps both hands close to the body: hold them this much further out (right, up, forward; character is 1 high).
        private static readonly Vector3 BladeExtend = new(0.035f, 0f, 0.06f), BladeGuardExtend = new(-0.01f, -0.03f, 0.085f);

        [SerializeField] private Animator animator;
        [SerializeField] private Slot[] slots = Array.Empty<Slot>();
        [SerializeField] private SkinnedMeshRenderer shotgunSkin;
        [SerializeField] private string shotgunBone = "mixamorig:Spine2";
        [Tooltip("Size of the shotgun (back and hand) and the point of it that stays in place on the back, in shotgunBone space.")]
        [SerializeField] private float shotgunScale = 1f;
        [SerializeField] private Vector3 shotgunPivot;

        // Every player shares one split of the same shotgun mesh.
        private static readonly Dictionary<Mesh, (Mesh gun, Mesh strap)> SplitCache = new();

        private Kind _armed;
        private Kind _pending;
        private Kind _weapon; // what the body aims with: changes when the old weapon is back on the body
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
        private float _glideTime, _glideSeconds, _glideSide;
        // Clip finger poses are open hands; fingers are closed around the handle after the Animator each frame.
        private HandGrip _rightGrip, _leftGrip;
        private Slot _inHand, _reachSlot;
        private float _rightCurl, _rightReach, _leftReach, _tip;
        private Transform _hips, _chest, _head;
        private Quaternion _aimChest = Quaternion.identity, _aimHead = Quaternion.identity;
        private float _aim, _legTurn;
        private float _reloadTime, _reloadSeconds; // seconds 0: not reloading
        private float _kick; // 1 right after a shot, falls to 0
        private float _spin; // seconds of the gun-change flip left; visual only

        public Kind Armed => _armed;

        /// <summary>Front end of the barrel of the gun in hand. False with the blade or empty hands.</summary>
        public bool TryGetMuzzle(out Vector3 point)
        {
            point = default;
            if (_inHand == null || !_inHand.twoHanded) return false;
            _inHand.muzzle ??= FindMuzzle(_inHand);
            point = _inHand.item.TransformPoint(_inHand.muzzle.Value);
            return true;
        }

        // Middle of the foremost 1% of the mesh while held, in item space.
        private static Vector3 FindMuzzle(Slot slot)
        {
            // The gun hangs on the chest, so the hold pose gives its direction even while it is still moving into the hands.
            Vector3 forward = Quaternion.Inverse(slot.chest * slot.gripRotation) * Vector3.forward;
            MeshFilter filter = slot.item.GetComponentInChildren<MeshFilter>();
            if (filter == null || !filter.sharedMesh.isReadable) return slot.leftPoint;
            Matrix4x4 toItem = slot.item.worldToLocalMatrix * filter.transform.localToWorldMatrix;
            Vector3[] points = Array.ConvertAll(filter.sharedMesh.vertices, v => toItem.MultiplyPoint3x4(v));
            float front = points.Max(p => Vector3.Dot(p, forward)), back = points.Min(p => Vector3.Dot(p, forward));
            Vector3[] tip = points.Where(p => Vector3.Dot(p, forward) >= front - 0.01f * (front - back)).ToArray();
            return tip.Aggregate((a, b) => a + b) / tip.Length;
        }

        /// <summary>Degrees the legs turn from the facing direction (right is positive) to follow the movement.</summary>
        public float LegTurn { get; set; }

        private float SwapTime => _drawing ? _busy.drawSwap * _length : Mathf.Max(0f, _busy.stowSwap * _length - (_busy.twoHanded ? GunGlideSeconds : 0f));

        private void Awake()
        {
            if (animator == null) animator = GetComponentInChildren<Animator>();
            _hasWeaponParameter = animator != null && animator.parameters.Any(p => p.name == WeaponParameter);
            _armsLayer = animator != null ? animator.GetLayerIndex(ArmsLayer) : -1;
            Transform[] bones = GetComponentsInChildren<Transform>(true);
            _rightGrip = new HandGrip(bones.FirstOrDefault(t => t.name == "mixamorig:RightHand"), true);
            _leftGrip = new HandGrip(bones.FirstOrDefault(t => t.name == "mixamorig:LeftHand"), false);
            _hips = bones.FirstOrDefault(t => t.name == "mixamorig:Hips");
            _chest = bones.FirstOrDefault(t => t.name == "mixamorig:Spine2");
            _head = bones.FirstOrDefault(t => t.name == "mixamorig:Head");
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
            Advance(Time.deltaTime);
            Glide(Time.deltaTime);
            BlendArms(Time.deltaTime);
            if (_reloadSeconds > 0f && (_reloadTime += Time.deltaTime) >= _reloadSeconds) StopReload();
        }

        private void LateUpdate()
        {
            bool holding = _armed != Kind.None && _busy == null && _inHand != null;
            _kick *= Mathf.Exp(-Time.deltaTime / Kick.seconds);
            if (_kick < 0.01f) _kick = 0f;
            PoseBody(Time.deltaTime);
            if (holding && _inHand.twoHanded && _gliding == null) KickGun();

            bool gun = _busy != null ? _busy.twoHanded : holding && _inHand.twoHanded;
            // Guns: the right hand takes the handle just before the gun leaves the body and stays on it until it is put back.
            // Blade: the hand only meets the handle in the sheath, then the blade follows the hand.
            bool right = holding ? gun : _busy != null && (_drawing
                ? _elapsed >= SwapTime - ReachSeconds && (gun || !_swapped)
                : gun ? !_swapped || _gliding != null : !_swapped && _elapsed >= SwapTime - ReachSeconds);
            bool reloading = _reloadSeconds > 0f;
            bool left = gun && (holding || (_drawing && _swapped && _gliding == null)) && !(reloading && _reloadTime < ReloadHandBack * _reloadSeconds);
            if (right) _reachSlot = _busy ?? _inHand;

            float step = Time.deltaTime / ReachSeconds;
            _rightReach = Mathf.MoveTowards(_rightReach, right ? 1f : 0f, step);
            _leftReach = Mathf.MoveTowards(_leftReach, left ? 1f : 0f, step);
            _tip = Mathf.MoveTowards(_tip, holding && !gun ? 1f : 0f, step);
            _rightCurl = Mathf.MoveTowards(_rightCurl, right || _inHand != null ? 1f : 0f, step);
            _rightGrip.CurlFist(_rightCurl);
            _leftGrip.CurlSupport(reloading ? 1f : _leftReach);

            if (_tip > 0f && _rightGrip.Fist(out Vector3 fist, out _, out _) && _leftGrip.Fist(out Vector3 guard, out Vector3 guardAcross, out _))
            {
                fist += transform.TransformVector(BladeExtend);
                guard += transform.TransformVector(BladeGuardExtend);
                // Wrists stay straight (hand in line with the forearm). Moving the hand turns the forearm, so a second pass settles it.
                for (int pass = 0; pass < 2; pass++)
                {
                    _rightGrip.Reach(fist, Vector3.ProjectOnPlane(transform.up, _rightGrip.Forearm), _rightGrip.Forearm, _tip);
                    _leftGrip.Reach(guard, guardAcross, _leftGrip.Forearm, _tip);
                }
            }
            if (_reachSlot != null)
            {
                Matrix4x4 handle = _reachSlot.twoHanded ? _reachSlot.item.localToWorldMatrix
                    : _reachSlot.stowParent.localToWorldMatrix * Matrix4x4.TRS(_reachSlot.stowPosition, _reachSlot.stowRotation, _reachSlot.stowScale);
                _rightGrip.Reach(handle.MultiplyPoint3x4(_reachSlot.rightPoint), handle.MultiplyVector(_reachSlot.rightAcross), handle.MultiplyVector(_reachSlot.rightStraight), _rightReach);
                if (_reachSlot.twoHanded)
                    _leftGrip.Reach(handle.MultiplyPoint3x4(_reachSlot.leftPoint), handle.MultiplyVector(_reachSlot.leftAcross), handle.MultiplyVector(_reachSlot.leftStraight), _leftReach);
            }
            Spin(Time.deltaTime);
        }

        // Guns only: Glide (while moving to the hand) or KickGun (once held) rewrite the local pose every frame, so the flip never accumulates.
        private void Spin(float deltaTime)
        {
            if (_spin <= 0f) return;
            _spin -= deltaTime;
            if (_inHand == null || !_inHand.twoHanded || (_gliding != _inHand.item && !(_armed != Kind.None && _busy == null)))
            {
                _spin = 0f;
                return;
            }
            float t = Mathf.SmoothStep(0f, 1f, 1f - Mathf.Max(0f, _spin) / SpinSeconds);
            _inHand.item.RotateAround(_inHand.item.TransformPoint(_inHand.rightPoint), transform.right, -360f * t);
        }

        private (float back, float muzzle, float chest, float seconds) Kick => _inHand != null && _inHand.kind == Kind.Shotgun ? ShotgunKick : RifleKick;

        // Moves the held gun from its grip pose: back along the aim and muzzle up around the handle. The hands follow by IK.
        private void KickGun()
        {
            Transform item = _inHand.item;
            item.localPosition = _inHand.gripPosition;
            item.localRotation = _inHand.gripRotation;
            if (_kick <= 0f) return;
            item.RotateAround(item.TransformPoint(_inHand.rightPoint), transform.right, -Kick.muzzle * _kick);
            item.position -= transform.TransformVector(Vector3.forward * (Kick.back * _kick));
        }

        // Legs turn toward the movement; chest and head keep the aim pose of the weapon (also while swapping), so only the arms act.
        private void PoseBody(float deltaTime)
        {
            if (_hips == null || _chest == null || _head == null) return;
            Slot aimed = _weapon != Kind.None ? Find(_weapon) : null;
            if (aimed != null)
            {
                float blend = _aim <= 0f ? 1f : 1f - Mathf.Exp(-deltaTime / AimBlendSeconds);
                _aimChest = Quaternion.Slerp(_aimChest, aimed.chest, blend);
                _aimHead = Quaternion.Slerp(_aimHead, aimed.head, blend);
            }
            _aim = Mathf.MoveTowards(_aim, aimed != null ? 1f : 0f, deltaTime / ArmsBlendSeconds);
            _legTurn = Mathf.MoveTowards(_legTurn, LegTurn, LegTurnSpeed * deltaTime);

            Quaternion chest = Quaternion.AngleAxis(-Kick.chest * _kick, transform.right) * Quaternion.Slerp(_chest.rotation, transform.rotation * _aimChest, _aim);
            Quaternion head = Quaternion.Slerp(_head.rotation, transform.rotation * _aimHead, _aim);
            _hips.rotation = Quaternion.AngleAxis(_legTurn, transform.up) * _hips.rotation;
            // Spread the twist between hips and chest over the three spine bones
            Transform middle = _chest.parent, lower = middle.parent;
            lower.rotation = Quaternion.Slerp(Quaternion.identity, chest * Quaternion.Inverse(_chest.rotation), 1f / 3f) * lower.rotation;
            middle.rotation = Quaternion.Slerp(Quaternion.identity, chest * Quaternion.Inverse(_chest.rotation), 0.5f) * middle.rotation;
            _chest.rotation = chest;
            _head.rotation = head;
        }

        // The Arms layer covers the upper body while a weapon is in hand, drawn or stowed, so the legs never stop for it.
        // It also covers unarmed back-walk: that clip has reload arms.
        private void BlendArms(float deltaTime)
        {
            if (_armsLayer < 0) return;
            bool cover = _armed != Kind.None || _busy != null || animator.GetBool(Backward);
            float weight = Mathf.MoveTowards(animator.GetLayerWeight(_armsLayer), cover ? 1f : 0f, deltaTime / ArmsBlendSeconds);
            animator.SetLayerWeight(_armsLayer, weight);
        }

        /// <summary>Draws the weapon, stows it if already in hand, or swaps (stow, then draw).</summary>
        public void Toggle(Kind kind)
        {
            if (_busy != null || Find(kind) == null) return;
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

        /// <summary>Kicks the gun in hand. Call once per shot.</summary>
        public void Recoil()
        {
            if (_inHand != null && _inHand.twoHanded) _kick = 1f;
        }

        /// <summary>Plays the reload motion (left hand only, the gun stays aimed) stretched to the given time.</summary>
        public void Reload(float seconds)
        {
            float length = ClipLength(ReloadClip);
            if (seconds <= 0f || length <= 0f || _armsLayer < 0 || _busy != null || _inHand == null || !_inHand.twoHanded) return;
            _reloadTime = 0f;
            _reloadSeconds = seconds;
            animator.SetFloat(ReloadSpeed, length / seconds);
            animator.CrossFadeInFixedTime(ReloadClip, 0.1f, _armsLayer, 0f);
        }

        /// <summary>Ends the reload motion early, or at its end, and returns to the hold pose.</summary>
        public void StopReload()
        {
            if (_reloadSeconds <= 0f) return;
            _reloadSeconds = 0f;
            animator.CrossFadeInFixedTime($"Hold_{_armed}", FadeSeconds, _armsLayer);
        }

        /// <summary>Puts the weapon in hand within the given time, without the draw/stow motion (balance data: weaponSwitchSeconds).</summary>
        public void Equip(Kind kind, float seconds)
        {
            Slot next = Find(kind);
            if (next == null || (_armed == kind && _busy == null)) return;
            StopReload();
            _kick = 0f;
            _spin = seconds > 0f ? SpinSeconds : 0f; // 0 = first equip / resync, no flip
            _busy = null;
            _pending = Kind.None;
            if (_inHand != null && _inHand != next)
            {
                Attach(_inHand, false);
                FinishGlide();
            }
            SetWeapon(kind);
            if (_inHand != next) Attach(next, true);
            _glideSeconds = Mathf.Max(0.01f, seconds);
            _armed = kind;
            if (_armsLayer >= 0) animator.CrossFadeInFixedTime($"Hold_{kind}", seconds, _armsLayer, 0f);
        }

        private Slot Find(Kind kind) => slots.FirstOrDefault(s => s.kind == kind && s.item != null && s.hand != null);

        private void Begin(Slot slot, bool draw, bool swapping = false)
        {
            if (slot == null)
            {
                _pending = Kind.None;
                return;
            }
            StopReload();
            _kick = 0f;
            _busy = slot;
            _drawing = draw;
            _swapped = false;
            string clip = $"08_{slot.kind}_{(draw ? "Draw" : "Stow")}";
            _length = ClipLength(clip);
            _elapsed = swapping ? Mathf.Max(0f, SwapTime - SwapLeadSeconds) : 0f;
            if (draw) SetWeapon(slot.kind);
            if (_length > 0f && _armsLayer >= 0) animator.CrossFadeInFixedTime(clip, FadeSeconds, _armsLayer, _elapsed);
        }

        private void Advance(float deltaTime)
        {
            if (_busy == null) return;
            _elapsed += deltaTime;
            float progress = _length > 0f ? _elapsed / _length : 1f;
            if (!_swapped && _elapsed >= SwapTime)
            {
                _swapped = true;
                Attach(_busy, _drawing);
                if (!_drawing) SetWeapon(_pending);
            }
            bool putAway = !_drawing && _pending != Kind.None && _swapped && _gliding == null;
            if (progress < 1f && !putAway) return;

            Slot done = _busy;
            _busy = null;
            _armed = _drawing ? done.kind : Kind.None;
            if (!_drawing && _pending != Kind.None)
            {
                Kind next = _pending;
                _pending = Kind.None;
                Begin(Find(next), true, true);
            }
        }

        private void SetWeapon(Kind kind)
        {
            _weapon = kind;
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
            _glideSeconds = slot.twoHanded ? GunGlideSeconds : BladeGlideSeconds;
            _glideSide = slot.twoHanded ? GunGlideSide : 0f;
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
            float t = Mathf.SmoothStep(0f, 1f, _glideTime / _glideSeconds);
            Vector3 side = transform.right * (_glideSide * Mathf.Sin(t * Mathf.PI));
            _gliding.localPosition = Vector3.Lerp(_glideFromPosition, _glideToPosition, t) + _gliding.parent.InverseTransformVector(side);
            _gliding.localRotation = Quaternion.Slerp(_glideFromRotation, _glideToRotation, t);
            _gliding.localScale = Vector3.Lerp(_glideFromScale, _glideToScale, t);
            if (t >= 1f) _gliding = null;
        }

        private void FinishGlide()
        {
            if (_gliding == null) return;
            _glideTime = _glideSeconds;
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
            gun.transform.localScale = Vector3.one * shotgunScale;
            gun.transform.localPosition = shotgunPivot * (1f - shotgunScale);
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
