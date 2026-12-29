using System;
using System.Collections.Generic;
using System.Linq;
using N3.Shared.Characters;
using UnityEngine;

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
        // Weapon change in battle (Equip), seconds: the right hand puts the old weapon away, moves over to the new one and brings it up.
        // Longer than weaponSwitchSeconds (when attacks are allowed again): an attack before the end hurries the rest (HurryDraw).
        private const float StowSeconds = 0.2f, GrabSeconds = 0.1f, CarrySeconds = 0.32f, HurrySeconds = 0.07f;
        private const float LetGoSeconds = 0.1f; // the left hand leaves the old gun
        // Guns lie on the back with the handle against the body: the hand holds them there from behind (right at least, forward at most),
        // and they go around the right side of the body by this much (character is 1 high).
        private const float GrabRight = 0.02f, GrabForward = -0.15f, CarrySide = 0.25f;
        // The 05_Blade clip keeps both hands close to the body: hold them this much further out (right, up, forward; character is 1 high).
        private static readonly Vector3 BladeExtend = new(0.035f, 0f, 0.06f), BladeGuardExtend = new(-0.01f, -0.03f, 0.085f);
        // 칼 휘두르기 (공격부터 초). 판정(0.08~0.18, balance)은 그대로 두고 동작은 베기 VFX(05_Crescent)에 맞춤:
        // 05_Cut1..5 가 0.023초 간격으로 +53,+11,-29,-56,-78도(캐릭터 정면 기준, 오른쪽 +)에 뜨고 0.20초까지 잔광.
        // 05_Blade 는 멈춘 대기 자세 하나뿐이라 오른손 HandGrip IK 로 칼끝을 그 방향 수평으로 돌리고, 상체를 조금 비틀어 팔이 몸을 가로지르지 않게 함
        internal const float SwingHitStart = 0.08f, SwingHitEnd = 0.18f, SwingSeconds = 0.38f;
        internal const float SwingRise = 0.023f, SwingHold = 0.20f; // 첫 조각까지 대기 자세에서 들어감, 잔광 끝까지 유지 후 SwingSeconds 까지 복귀
        // 칼끝 방향 키 (초, 도). 첫 키는 오른편 시작, 마지막은 잔광 끝에서 멈춤 (그 사이는 Hermite: 점점 느려짐)
        private static readonly float[] SwingKeyTimes = { 0f, 0.023f, 0.046f, 0.069f, 0.092f, 0.115f, 0.20f };
        private static readonly float[] SwingKeyYaws = { 92f, 53f, 11f, -29f, -56f, -78f, -88f }; // 마지막 구간이 넘쳤다 돌아오지 않는 값
        // 상체 비틀기 = 칼끝 × 0.3 - 3 (도). 오른손은 오른 어깨에서 칼끝보다 20도 왼쪽(손가락 쪽, 손목이 덜 꺾임), 가슴 기준 -45~50도로 제한(몸을 가로지르지 않게),
        // 팔 길이 × 0.8 앞, × 0.3 아래
        private const float SwingChestShare = 0.3f, SwingChestBias = -3f, SwingHandLag = 20f, SwingHandMin = -45f, SwingHandMax = 50f, SwingReach = 0.8f, SwingDrop = 0.3f;
        private const float SwingForearmRoll = 0.5f; // 손바닥을 위로 돌리는 몫 중 아래팔이 맡는 비율: 손목 뼈만 비틀리지 않게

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
        private float _glideTime, _glideSeconds, _glideSide, _glideShare; // share 0..1: how far the glide is
        private readonly N3.Client.View.WeaponTrail _trail = new();
        // Clip finger poses are open hands; fingers are closed around the handle after the Animator each frame.
        private HandGrip _rightGrip, _leftGrip;
        private Slot _inHand, _reachSlot;
        private float _rightCurl, _rightReach, _leftReach, _tip;
        private Transform _hips, _chest, _head, _rightHand; // _rightHand.parent = 아래팔, .parent.parent = 위팔(어깨)
        private Quaternion _aimChest = Quaternion.identity, _aimHead = Quaternion.identity;
        private float _aim, _legTurn;
        private float _reloadTime, _reloadSeconds; // seconds 0: not reloading
        private float _kick; // 1 right after a shot, falls to 0
        private Slot _stowing, _grab; // battle weapon change: put away by the right hand / to be taken next, still on the body
        private bool _carrying, _hurried; // the new weapon is on its way up / faster, because of an attack
        private float _grabTime;
        private float _handSeconds = ReachSeconds; // time for the hands to move onto a weapon
        private (Vector3 position, Quaternion rotation) _handPose; // where the right hand holds, in character space (rotation: fingers forward, thumb side up)
        private (Vector3 position, Quaternion rotation)? _grabFrom; // hand pose when it left the old weapon
        private float _swing = -1f; // 휘두른 뒤 지난 초. 음수: 휘두르지 않음

        public Kind Armed => _armed;

        /// <summary>Front end of the barrel of the gun in hand, for a shot. A gun still being drawn is hurried up, and the point is where its barrel ends up. False with the blade or empty hands.</summary>
        public bool TryGetMuzzle(out Vector3 point)
        {
            HurryDraw();
            point = default;
            if (_inHand == null || !_inHand.twoHanded) return false;
            _inHand.muzzle ??= FindMuzzle(_inHand);
            point = _carrying && _gliding != null
                ? _inHand.hand.TransformPoint(_inHand.gripPosition + _inHand.gripRotation * Vector3.Scale(_inHand.gripScale, _inHand.muzzle.Value))
                : _inHand.item.TransformPoint(_inHand.muzzle.Value);
            return true;
        }

        // Middle of the foremost 1% of the mesh while held, in item space.
        internal static Vector3 FindMuzzle(Slot slot)
        {
            // The gun hangs on the chest, so the hold pose gives its direction even while it is still moving into the hands.
            Vector3 forward = Quaternion.Inverse(slot.chest * slot.gripRotation) * Vector3.forward;
            MeshFilter filter = slot.item.GetComponentInChildren<MeshFilter>();
            Mesh mesh = filter != null ? filter.sharedMesh : null;
            if (mesh == null) return slot.leftPoint;
            Matrix4x4 toItem = slot.item.worldToLocalMatrix * filter.transform.localToWorldMatrix;
            // Read/Write off (import optimization): vertices are unreadable, so use the bounds corners (front face middle) instead of the left hand.
            Bounds box = mesh.bounds;
            Vector3[] local = mesh.isReadable ? mesh.vertices : Enumerable.Range(0, 8)
                .Select(i => box.center + Vector3.Scale(box.extents, new Vector3((i & 1) * 2 - 1, (i & 2) - 1, (i & 4) / 2 - 1))).ToArray();
            Vector3[] points = Array.ConvertAll(local, v => toItem.MultiplyPoint3x4(v));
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
            _rightHand = bones.FirstOrDefault(t => t.name == "mixamorig:RightHand");
            _rightGrip = new HandGrip(_rightHand, true);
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
            if (_stowing != null && _gliding == null)
            {
                _stowing = null;
                _grabFrom = _handPose;
            }
            if (_grab != null && _stowing == null && (_grabTime += Time.deltaTime) >= GrabSeconds) TakeGrabbed();
            BlendArms(Time.deltaTime);
            if (_reloadSeconds > 0f && (_reloadTime += Time.deltaTime) >= _reloadSeconds) StopReload();
        }

        private void LateUpdate()
        {
            bool holding = _armed != Kind.None && _busy == null && _inHand != null;
            bool gun = _busy != null ? _busy.twoHanded : holding && _inHand.twoHanded;
            // 칼을 손에 든 동안만 휘두름: 무기 교체가 시작되면 중단. 이번 프레임은 swingAt 시각으로 그림 (Swing 한 프레임 = 0초)
            if (!(holding && !gun)) _swing = -1f;
            float swingAt = _swing;
            if (_swing >= 0f && (_swing += Time.deltaTime) >= SwingSeconds) _swing = -1f;
            float swingWeight = SwingWeight(swingAt), swingYaw = SwingYaw(swingAt);

            _kick *= Mathf.Exp(-Time.deltaTime / Kick.seconds);
            if (_kick < 0.01f) _kick = 0f;
            PoseBody(Time.deltaTime, SwingChest(swingAt));
            if (holding && _inHand.twoHanded && _gliding == null) KickGun();

            // Guns: the right hand takes the handle just before the gun leaves the body and stays on it until it is put back.
            // Blade: the hand only meets the handle in the sheath, then the blade follows the hand.
            bool right = _stowing != null || _grab != null || (holding ? gun : _busy != null && (_drawing
                ? _elapsed >= SwapTime - ReachSeconds && (gun || !_swapped)
                : gun ? !_swapped || _gliding != null : !_swapped && _elapsed >= SwapTime - ReachSeconds));
            bool reloading = _reloadSeconds > 0f;
            bool left = gun && (holding || (_drawing && _swapped && _gliding == null)) && !(reloading && _reloadTime < ReloadHandBack * _reloadSeconds);
            if (right) _reachSlot = _stowing ?? _grab ?? _busy ?? _inHand;

            float step = Time.deltaTime / _handSeconds;
            if (_grab == null && _gliding == null) _handSeconds = ReachSeconds;
            if (_stowing != null) _leftReach = Mathf.MoveTowards(_leftReach, 0f, Time.deltaTime / LetGoSeconds);
            _rightReach = Mathf.MoveTowards(_rightReach, right ? 1f : 0f, step);
            _leftReach = Mathf.MoveTowards(_leftReach, left ? 1f : 0f, step);
            _tip = Mathf.MoveTowards(_tip, holding && !gun ? 1f : 0f, step);
            _rightCurl = Mathf.MoveTowards(_rightCurl, right || _inHand != null ? 1f : 0f, step);
            _rightGrip.CurlFist(_rightCurl);
            _leftGrip.CurlSupport(reloading ? 1f : _leftReach);

            if (_tip > 0f && _rightGrip.Fist(out Vector3 fist, out _, out _) && _leftGrip.Fist(out Vector3 guard, out Vector3 guardAcross, out _))
            {
                bool swinging = swingWeight > 0f && _rightHand.parent != null && _rightHand.parent.parent != null;
                fist += transform.TransformVector(BladeExtend);
                if (swinging) fist = Vector3.Lerp(fist, SwingFist(swingYaw), swingWeight);
                guard += transform.TransformVector(BladeGuardExtend);
                // Wrists stay straight (hand in line with the forearm). Moving the hand turns the forearm, so a second pass settles it.
                for (int pass = 0; pass < 2; pass++)
                {
                    _rightGrip.Reach(fist, Vector3.ProjectOnPlane(transform.up, _rightGrip.Forearm), _rightGrip.Forearm, _tip);
                    _leftGrip.Reach(guard, guardAcross, _leftGrip.Forearm, _tip);
                }
                if (swinging) AimBlade(swingYaw, swingWeight * _tip);
            }
            if (_reachSlot != null)
            {
                Matrix4x4 handle = _reachSlot.twoHanded || _reachSlot == _stowing ? _reachSlot.item.localToWorldMatrix : Stowed(_reachSlot);
                HoldPose(handle, out Vector3 grip, out Vector3 across, out Vector3 straight);
                _rightGrip.Reach(grip, across, straight, Mathf.SmoothStep(0f, 1f, _rightReach));
                if (_reachSlot.twoHanded)
                    _leftGrip.Reach(handle.MultiplyPoint3x4(_reachSlot.leftPoint), handle.MultiplyVector(_reachSlot.leftAcross), handle.MultiplyVector(_reachSlot.leftStraight), _leftReach);
            }
            // Motion blur: battle weapon change (Equip), and the blade while it cuts (not on the way back)
            bool cutting = swingAt >= 0f && swingAt <= SwingHold && _inHand != null;
            _trail.Step(_stowing != null || _carrying ? _gliding : cutting ? _inHand.item : null, transform, Time.time, _swing >= 0f ? 2.5f : 1f);
        }

        private static Matrix4x4 Stowed(Slot slot) => slot.stowParent.localToWorldMatrix * Matrix4x4.TRS(slot.stowPosition, slot.stowRotation, slot.stowScale);

        // Right hand on the handle of _reachSlot. During a battle weapon change also: behind the gun while it is on the back,
        // and on the way from the old weapon to the new one.
        private void HoldPose(Matrix4x4 handle, out Vector3 grip, out Vector3 across, out Vector3 straight)
        {
            grip = handle.MultiplyPoint3x4(_reachSlot.rightPoint);
            across = handle.MultiplyVector(_reachSlot.rightAcross);
            straight = handle.MultiplyVector(_reachSlot.rightStraight);
            float onBack = _stowing != null ? _glideShare : _grab != null ? 1f : _carrying ? 1f - _glideShare : 0f;
            if (_reachSlot.twoHanded && onBack > 0f)
            {
                Vector3 stowed = transform.InverseTransformPoint(Stowed(_reachSlot).MultiplyPoint3x4(_reachSlot.rightPoint));
                grip += transform.TransformVector(new Vector3(Mathf.Max(0f, GrabRight - stowed.x), 0f, Mathf.Min(0f, GrabForward - stowed.z)) * onBack);
            }
            Vector3 position = transform.InverseTransformPoint(grip);
            Quaternion rotation = Quaternion.Inverse(transform.rotation) * Quaternion.LookRotation(straight, across);
            if (_grab != null && _stowing == null && _grabFrom.HasValue)
            {
                float t = Mathf.SmoothStep(0f, 1f, _grabTime / GrabSeconds);
                position = Vector3.Lerp(_grabFrom.Value.position, position, t);
                rotation = Quaternion.Slerp(_grabFrom.Value.rotation, rotation, t);
                grip = transform.TransformPoint(position);
                across = transform.rotation * rotation * Vector3.up;
                straight = transform.rotation * rotation * Vector3.forward;
            }
            _handPose = (position, rotation);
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
        // twist: 칼 휘두르기 상체 비틀기 (도, 오른쪽 +). 머리는 그대로 정면
        private void PoseBody(float deltaTime, float twist)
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

            Quaternion chest = Quaternion.AngleAxis(-Kick.chest * _kick, transform.right) * Quaternion.AngleAxis(twist, transform.up)
                * Quaternion.Slerp(_chest.rotation, transform.rotation * _aimChest, _aim);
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
            if (_busy != null || _grab != null || Find(kind) == null) return;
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

        /// <summary>칼 한 번 휘두르기 (오른팔). 공격 시작 때 한 번. 칼을 들고 있지 않거나 꺼진 동안(쓰러짐·사망)은 무시합니다.</summary>
        public void Swing()
        {
            if (isActiveAndEnabled) HurryDraw();
            if (isActiveAndEnabled && _busy == null && _inHand != null && !_inHand.twoHanded) _swing = 0f;
        }

        // 쓰러짐·사망(CharacterMotion 이 끔): 휘두르던 팔은 이어지지 않고, 옮기던 무기는 공중에 멈추지 않게 제자리로
        private void OnDisable()
        {
            _swing = -1f;
            FinishGlide();
        }

        /// <summary>휘두르기 t 초의 자세 비중: 0 = 대기 자세(시작 프레임·끝·휘두르지 않음), 1 = 칼끝이 SwingYaw 를 따라감.</summary>
        internal static float SwingWeight(float t) =>
            t < 0f || t >= SwingSeconds ? 0f
            : t < SwingRise ? Mathf.SmoothStep(0f, 1f, t / SwingRise)
            : t <= SwingHold ? 1f
            : Mathf.SmoothStep(1f, 0f, (t - SwingHold) / (SwingSeconds - SwingHold));

        /// <summary>휘두르기 t 초의 칼끝 수평 방향 (캐릭터 정면 기준 도, 오른쪽 +). 키 사이는 Hermite, 범위 밖은 양 끝 값.</summary>
        internal static float SwingYaw(float t)
        {
            float[] k = SwingKeyTimes, y = SwingKeyYaws;
            int last = k.Length - 1, i = 0;
            t = Mathf.Clamp(t, 0f, k[last]);
            while (i < last - 1 && t > k[i + 1]) i++;
            // 기울기: 양옆 키를 잇는 선 (첫 키는 다음 키 쪽, 마지막 키는 멈춤)
            float Slope(int j) => j == 0 ? (y[1] - y[0]) / k[1] : j == last ? 0f : (y[j + 1] - y[j - 1]) / (k[j + 1] - k[j - 1]);
            float h = k[i + 1] - k[i], s = (t - k[i]) / h, s2 = s * s, s3 = s2 * s;
            return (2f * s3 - 3f * s2 + 1f) * y[i] + (s3 - 2f * s2 + s) * h * Slope(i) + (3f * s2 - 2f * s3) * y[i + 1] + (s3 - s2) * h * Slope(i + 1);
        }

        /// <summary>휘두르기 t 초의 상체 비틀기 (도, 오른쪽 +).</summary>
        internal static float SwingChest(float t) => SwingWeight(t) * (SwingChestShare * SwingYaw(t) + SwingChestBias);

        /// <summary>칼끝이 yaw 일 때 오른 어깨에서 주먹으로 가는 수평 방향 (캐릭터 정면 기준 도). 완전히 휘두른 자세의 상체 기준으로 제한.</summary>
        internal static float SwingHandYaw(float yaw)
        {
            float chest = SwingChestShare * yaw + SwingChestBias;
            return chest + Mathf.Clamp(yaw - SwingHandLag - chest, SwingHandMin, SwingHandMax);
        }

        // 휘두르는 주먹 자리: 오른 어깨(비틀린 상체 기준 위치)에서 SwingHandYaw 방향 수평으로 팔 길이 × SwingReach, 아래로 × SwingDrop
        private Vector3 SwingFist(float yaw)
        {
            Transform forearm = _rightHand.parent, upper = forearm.parent;
            float arm = (forearm.position - upper.position).magnitude + (_rightHand.position - forearm.position).magnitude;
            return upper.position + Quaternion.AngleAxis(SwingHandYaw(yaw), transform.up) * transform.forward * (SwingReach * arm) - transform.up * (SwingDrop * arm);
        }

        // 칼끝(아이템 축 rightAcross)을 수평 yaw 방향으로, 날(rightStraight)을 베는 쪽(칼끝의 왼쪽 수평)으로. 매 프레임 애니메이터 자세에서 다시 계산해 쌓이지 않음.
        // 손바닥이 위로 도는 몫(팔 축 비틀기)의 SwingForearmRoll 만큼은 아래팔이 먼저 돌고, 나머지는 손목 IK(Reach)가 맞춤. 주먹 중심은 그대로
        private void AimBlade(float yaw, float weight)
        {
            Transform item = _inHand.item, forearm = _rightHand.parent;
            Vector3 tip = Quaternion.AngleAxis(yaw, transform.up) * transform.forward;
            Quaternion turn = Quaternion.LookRotation(tip, Quaternion.AngleAxis(-90f, transform.up) * tip)
                * Quaternion.Inverse(Quaternion.LookRotation(item.TransformDirection(_inHand.rightAcross), item.TransformDirection(_inHand.rightStraight)));
            _rightGrip.Fist(out Vector3 center, out Vector3 across, out Vector3 fingers);
            Vector3 axis = _rightGrip.Forearm;
            float roll = Mathf.DeltaAngle(0f, 2f * Mathf.Atan2(Vector3.Dot(new Vector3(turn.x, turn.y, turn.z), axis), turn.w) * Mathf.Rad2Deg);
            forearm.rotation = Quaternion.AngleAxis(roll * SwingForearmRoll * weight, axis) * forearm.rotation;
            _rightGrip.Reach(center, turn * across, turn * fingers, weight);
        }

        /// <summary>Plays the reload motion (left hand only, the gun stays aimed) stretched to the given time.</summary>
        public void Reload(float seconds)
        {
            HurryDraw();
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

        /// <summary>
        /// Weapon change in battle: the right hand puts the old weapon back, takes the new one from the back or the sheath and brings it up.
        /// seconds is the balance weaponSwitchSeconds: only 0 matters here (first equip, resync: in hand at once).
        /// </summary>
        public void Equip(Kind kind, float seconds)
        {
            Slot next = Find(kind);
            if (next == null || (_armed == kind && _busy == null)) return;
            StopReload();
            _kick = 0f;
            _swing = -1f; // 무기 교체: 휘두르기 중단
            _pending = Kind.None;
            if (_busy != null) FinishGlide();
            _busy = null;
            SetWeapon(kind);
            _armed = kind;
            if (_armsLayer >= 0) animator.CrossFadeInFixedTime($"Hold_{kind}", seconds > 0f ? StowSeconds : 0f, _armsLayer, 0f);

            if (seconds <= 0f)
            {
                _stowing = _grab = null;
                FinishGlide();
                if (_inHand == next) return;
                if (_inHand != null) Attach(_inHand, false);
                Attach(next, true);
                FinishGlide();
                return;
            }
            _grab = null;
            if (_inHand == next) return;
            if (_stowing == next) // changed back before it was put away: up again from where it is
            {
                _grab = next;
                TakeGrabbed();
                return;
            }
            _grab = next;
            _grabTime = 0f;
            _grabFrom = _rightReach > 0f ? _handPose : null;
            _handSeconds = GrabSeconds;
            if (_inHand == null) return;
            Slot old = _inHand;
            _gliding = null; // still being drawn: back from where it is
            Attach(old, false);
            _stowing = old;
            _glideSeconds = StowSeconds;
            _glideSide = old.twoHanded ? CarrySide * transform.lossyScale.x : 0f;
            _rightReach = 1f; // the hand goes with it
        }

        // The hand is on the weapon on the body: it now comes up with the hand.
        private void TakeGrabbed()
        {
            Slot slot = _grab;
            if (_stowing == slot) _gliding = null;
            _grab = _stowing = null;
            Attach(slot, true);
            _carrying = true;
            _handSeconds = _glideSeconds = CarrySeconds;
            _glideSide = slot.twoHanded ? CarrySide * transform.lossyScale.x : 0f;
        }

        // Attack or reload before the draw has ended: the rest of the way to the hold pose takes HurrySeconds.
        private void HurryDraw()
        {
            if (_grab != null) TakeGrabbed(); // Attach puts the old weapon in its place
            if (!_carrying || _hurried || _gliding == null) return;
            _hurried = true;
            _glideSide *= 1f - _glideShare;
            _glideFromPosition = _gliding.localPosition;
            _glideFromRotation = _gliding.localRotation;
            _glideFromScale = _gliding.localScale;
            _glideTime = 0f;
            _handSeconds = _glideSeconds = HurrySeconds;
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
            _swing = -1f;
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
            _glideShare = 0f;
            _carrying = _hurried = false;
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
            float t = _glideShare = Mathf.SmoothStep(0f, 1f, _glideTime / _glideSeconds);
            Vector3 side = transform.right * (_glideSide * Mathf.Sin(t * Mathf.PI));
            _gliding.localPosition = Vector3.Lerp(_glideFromPosition, _glideToPosition, t) + _gliding.parent.InverseTransformVector(side);
            _gliding.localRotation = Quaternion.Slerp(_glideFromRotation, _glideToRotation, t);
            _gliding.localScale = Vector3.Lerp(_glideFromScale, _glideToScale, t);
            if (t < 1f) return;
            _gliding = null;
            _carrying = _hurried = false;
        }

        private void FinishGlide()
        {
            if (_gliding == null) return;
            _glideTime = _glideSeconds = 1f;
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
                parts = N3.Client.View.ShotgunMesh.Split(source, bone);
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
    }
}
