using N3.Client.Battle;
using N3.Shared.Maps;
using UnityEngine;
using UnityEngine.InputSystem;

namespace N3.Client.Testing
{
    /// <summary>
    /// Temporary local visual test only. Moves this object on the XZ plane
    /// relative to the assigned camera using Player/Move. Not a player controller.
    /// Keys 1 = blade, 2 = rifle, 3 = shotgun, same key again stows.
    /// Collides with the stage colliders. The server does not check them yet.
    /// </summary>
    [RequireComponent(typeof(CharacterController))]
    public sealed class TestCubeWasdMover : MonoBehaviour
    {
        private const string MoveActionPath = "Player/Move";

        [SerializeField] private InputActionAsset inputActions;
        [SerializeField] private Camera viewCamera;
        [SerializeField, Min(0f)] private float moveSpeed = 10f;

        private Stage1ArenaPreview _arenaPreview;
        private InputActionAsset _runtimeActions;
        private InputAction _moveAction;
        private CharacterMotion _motion;
        /// <summary>피격 움찔 (1인 테스트, LAN 과 같은 09_Hit).</summary>
        internal void ShowHit() => _motion?.ShowHit();
        private PlayerWeapons _weapons;
        private CharacterController _body;
        private float _fallSpeed;
        private bool _started;
        private StageGate _gate;
        private bool _waitRelease = true; // 준비 확인 전부터 누르고 있던 이동은 한 번 뗄 때까지 무시

        /// <summary>스테이지 준비 확인(StageGate)을 통과해 이동·조준·공격을 받음. 1인 테스트(SoloPlayer)도 이것을 봄.</summary>
        internal bool StageReady => _gate != null && _gate.Open;

        /// <summary>Set by the solo test: turns the input direction into a velocity (balance data). Weapon keys are then its job too.</summary>
        internal System.Func<Vector3, Vector3> Drive { get; set; }
        internal float? CombatRunSpeed { get; set; }
        /// <summary>Set by the solo test: false while downed, so the body stops turning toward the mouse.</summary>
        internal System.Func<bool> CanAct { get; set; }
        /// <summary>Set by the solo test: whole-body down/death pose (CharacterMotion.ShowPose, applied once per change).</summary>
        internal CharacterMotion.Pose Pose { get; set; }

        /// <summary>Set by the solo test while the lift carries the player: no input, no gravity.</summary>
        internal bool Riding { get; set; }

        /// <summary>The camera the player sees (not Camera.main). The LAN battle reads input through it.</summary>
        internal Camera ViewCamera => viewCamera;

        // Awake runs even when LanWorld disables this mover, so standalone preview, solo test and LAN all get the same follow.
        private void Awake()
        {
            if (viewCamera != null && !viewCamera.TryGetComponent(out View.CameraFollow _)) viewCamera.gameObject.AddComponent<View.CameraFollow>();
        }

        private void OnEnable()
        {
            if (!TryInitialize())
            {
                enabled = false;
                return;
            }

            _moveAction.Enable();

            // First creation stays in Start; re-enables after Start build a fresh phase-0 preview.
            if (_started && _arenaPreview == null)
            {
                _arenaPreview = Stage1ArenaPreview.Create(gameObject);
            }
        }

        private void OnDisable()
        {
            if (_moveAction != null)
            {
                _moveAction.Disable();
            }

            Stage1ArenaPreview preview = _arenaPreview;
            _arenaPreview = null;
            preview?.Release();
        }

        private void OnDestroy()
        {
            _moveAction = null;

            if (_runtimeActions != null)
            {
                Destroy(_runtimeActions);
                _runtimeActions = null;
            }
        }

        private void Start()
        {
            _started = true;
            Stage1ArenaPreview.PlaceAtStartDeck(transform);
            _motion = new CharacterMotion(transform);
            _weapons = GetComponentInChildren<PlayerWeapons>();
            _body = GetComponent<CharacterController>();
            _arenaPreview = Stage1ArenaPreview.Create(gameObject);
            _gate = new StageGate(gameObject.scene, "테스트 큐브");
        }

        private void Update()
        {
            if (viewCamera == null)
            {
                Debug.LogError($"{nameof(TestCubeWasdMover)} on '{name}': viewCamera is missing. Disabling.", this);
                enabled = false;
                return;
            }

            _arenaPreview?.Advance(Time.deltaTime);
            _arenaPreview?.UpdateThemeExit(Time.deltaTime, transform.position);
            Vector2 input = Vector2.ClampMagnitude(_moveAction.ReadValue<Vector2>(), 1f);
            Vector3 feet = new Vector3(transform.position.x, _body ? _body.bounds.min.y : transform.position.y, transform.position.z);
            if (!_gate.Check(feet, viewCamera, _motion != null && _body != null))
            {
                _motion?.Show(Vector3.zero, transform.forward);
                return;
            }
            if (Riding)
            {
                _motion.Show(Vector3.zero, transform.forward);
                return;
            }
            if (_waitRelease && input.sqrMagnitude > 0f) input = Vector2.zero;
            else _waitRelease = false;
            if (CanAct?.Invoke() ?? true) FaceMouse();
            if (Drive == null) SwitchWeapon();

            Transform cam = viewCamera.transform;

            Vector3 forward = cam.forward;
            forward.y = 0f;
            if (forward.sqrMagnitude < 1e-6f)
            {
                // Camera looking straight down/up: screen-up maps to camera up on the plane.
                forward = cam.up;
                forward.y = 0f;
            }
            forward.Normalize();

            Vector3 right = cam.right;
            right.y = 0f;
            right.Normalize();

            Vector3 direction = right * input.x + forward * input.y;
            Vector3 velocity = Drive?.Invoke(direction) ?? direction * moveSpeed;
            float dt = Time.deltaTime;
            Vector3 before = transform.position;
            Move(velocity * dt);
            Vector3 actualVelocity = dt > 0f ? BattleMath.Flat(transform.position - before) / dt : Vector3.zero;
            _motion.ShowPose(Pose);
            _motion.Show(Vector3.ClampMagnitude(actualVelocity, CombatRunSpeed ?? moveSpeed), transform.forward);
        }

        private void Move(Vector3 step)
        {
            Vector3 position = transform.position;
            step = (_arenaPreview?.Restrict(position, position + step) ?? position + step) - position;
            // A small constant push keeps the body on ramps; off the floor it falls.
            _fallSpeed = _body.isGrounded ? -2f : _fallSpeed + Physics.gravity.y * Time.deltaTime;
            step.y = _fallSpeed * Time.deltaTime;
            _body.Move(step);
        }

        private void OnTriggerEnter(Collider other)
        {
            if (!other.TryGetComponent(out DeadZone _)) return;
            Debug.LogWarning($"{name} fell out of the map at {transform.position}; returning to the start room.", this);
            _fallSpeed = 0f;
            Stage1ArenaPreview.PlaceAtStartDeck(transform);
        }

        private void SwitchWeapon()
        {
            Keyboard keys = Keyboard.current;
            if (keys == null || _weapons == null) return;
            if (keys.digit1Key.wasPressedThisFrame) _weapons.Toggle(PlayerWeapons.Kind.Blade);
            else if (keys.digit2Key.wasPressedThisFrame) _weapons.Toggle(PlayerWeapons.Kind.Rifle);
            else if (keys.digit3Key.wasPressedThisFrame) _weapons.Toggle(PlayerWeapons.Kind.Shotgun);
        }

        /// <summary>Last point under the mouse at shot height (BattleMath.AimPoint). The solo test joins the visible bullet to the shot path there.</summary>
        internal Vector3? Aim { get; private set; }

        // Turns the character toward the mouse cursor at the height bullets fly (feet + shot height), so shots pass under the cursor.
        private void FaceMouse()
        {
            Mouse mouse = Mouse.current;
            float feet = _body != null ? _body.bounds.min.y : transform.position.y;
            if (mouse == null || !BattleMath.AimPoint(viewCamera, mouse.position.ReadValue(), feet + Lan.LanPlayer.ShotHeight, out Vector3 aim))
            {
                return;
            }

            Aim = aim;
            Vector3 look = aim - transform.position;
            look.y = 0f;
            if (look.sqrMagnitude > 0.01f)
            {
                transform.rotation = Quaternion.LookRotation(look);
            }
        }

        private bool TryInitialize()
        {
            if (viewCamera == null)
            {
                Debug.LogError($"{nameof(TestCubeWasdMover)} on '{name}': viewCamera is not assigned. Disabling.", this);
                return false;
            }

            if (_moveAction != null)
            {
                return true;
            }

            if (inputActions == null)
            {
                Debug.LogError($"{nameof(TestCubeWasdMover)} on '{name}': inputActions is not assigned. Disabling.", this);
                return false;
            }

            _runtimeActions = Instantiate(inputActions);
            _moveAction = _runtimeActions.FindAction(MoveActionPath, false);

            if (_moveAction == null)
            {
                Destroy(_runtimeActions);
                _runtimeActions = null;
                Debug.LogError($"{nameof(TestCubeWasdMover)} on '{name}': action '{MoveActionPath}' not found in '{inputActions.name}'. Disabling.", this);
                return false;
            }

            return true;
        }
    }
}
