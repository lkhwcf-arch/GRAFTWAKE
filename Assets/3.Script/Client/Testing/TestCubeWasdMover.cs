using UnityEngine;
using UnityEngine.InputSystem;

namespace N3.Client.Testing
{
    /// <summary>
    /// Temporary local visual test only. Moves this object on the XZ plane
    /// relative to the assigned camera using Player/Move. Not a player controller.
    /// </summary>
    public sealed class TestCubeWasdMover : MonoBehaviour
    {
        private const string MoveActionPath = "Player/Move";

        [SerializeField] private InputActionAsset inputActions;
        [SerializeField] private Camera viewCamera;
        [SerializeField, Min(0f)] private float moveSpeed = 6f;

        private Stage1ArenaPreview _arenaPreview;
        private InputActionAsset _runtimeActions;
        private InputAction _moveAction;
        private bool _started;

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
            _arenaPreview = Stage1ArenaPreview.Create(gameObject);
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
            if (input.sqrMagnitude <= 0f)
            {
                return;
            }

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

            Vector3 delta = (right * input.x + forward * input.y) * (moveSpeed * Time.deltaTime);

            Vector3 position = transform.position;
            position.x += delta.x;
            position.z += delta.z;
            transform.position = _arenaPreview?.Restrict(transform.position, position) ?? position;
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