using System.Collections.Generic;
using N3.Client.Auth;
using N3.Client.Testing;
using N3.Protocol.V1;
using UnityEngine;
using UnityEngine.InputSystem;

namespace N3.Client.Battle
{
    /// <summary>
    /// 전투 화면의 플레이어 표시 (서버 권한). 이동 입력(WASD·방향키)만 서버로 보내고, 위치는 서버 스냅샷대로 그립니다.
    /// - 내 플레이어는 초록, 다른 플레이어는 빨강 임시 큐브. 캐릭터 리소스가 오면 큐브 생성 부분만 교체합니다.
    /// - 서버 좌표는 전투 구역 기준점에서의 상대 좌표입니다. 기준점은 임시로 씬의 테스트 큐브(TestCubeWasdMover) 위치를 쓰고,
    ///   그 로컬 전용 테스트 큐브는 끕니다. 스테이지 데이터가 확정되면 기준점·스폰을 데이터로 옮깁니다.
    /// SceneFlow가 전투 씬을 불러온 뒤 만듭니다.
    /// </summary>
    public sealed class BattleWorld : MonoBehaviour
    {
        const float InputInterval = 0.05f; // 초당 20회
        const float Smoothing = 15f;       // 스냅샷 사이 보간 속도

        static readonly Vector3 CubeScale = new Vector3(0.6f, 1.5f, 0.6f);

        readonly Dictionary<string, Transform> _players = new Dictionary<string, Transform>();
        readonly Dictionary<string, Vector3> _targets = new Dictionary<string, Vector3>();
        Vector3 _origin;
        InputAction _move;
        float _inputTimer;

        void Awake()
        {
            var testCube = FindAnyObjectByType<TestCubeWasdMover>();
            if (testCube != null)
            {
                _origin = testCube.transform.position;
                testCube.gameObject.SetActive(false);
            }

            _move = new InputAction("Move", InputActionType.Value);
            _move.AddCompositeBinding("2DVector")
                .With("Up", "<Keyboard>/w").With("Down", "<Keyboard>/s")
                .With("Left", "<Keyboard>/a").With("Right", "<Keyboard>/d");
            _move.AddCompositeBinding("2DVector")
                .With("Up", "<Keyboard>/upArrow").With("Down", "<Keyboard>/downArrow")
                .With("Left", "<Keyboard>/leftArrow").With("Right", "<Keyboard>/rightArrow");
        }

        void OnEnable()
        {
            _move.Enable();
            BattleClient.SnapshotReceived += OnSnapshot;
            BattleClient.BattleStarted += OnBattleStarted;
        }

        void OnDisable()
        {
            _move.Disable();
            BattleClient.SnapshotReceived -= OnSnapshot;
            BattleClient.BattleStarted -= OnBattleStarted;
        }

        void OnDestroy() => _move.Dispose();

        void Update()
        {
            foreach (var pair in _players)
                pair.Value.position = Vector3.Lerp(pair.Value.position, _targets[pair.Key], 1f - Mathf.Exp(-Smoothing * Time.deltaTime));

            if ((_inputTimer += Time.deltaTime) < InputInterval) return;
            _inputTimer = 0f;
            var direction = CameraRelative(_move.ReadValue<Vector2>());
            BattleClient.SendInput(new N3.Protocol.V1.PlayerInput { MoveX = direction.x, MoveZ = direction.z });
        }

        // 메인 서버 → 전투 서버 → 클라이언트로 온 맵 데이터 확인용 로그 (맵 변화·웨이브 연출은 아직 없음)
        static void OnBattleStarted(BattleStart start)
        {
            var map = start.Map;
            Debug.Log(map == null || string.IsNullOrEmpty(map.MapId)
                ? "[BattleWorld] 맵 데이터 없음"
                : $"[BattleWorld] 맵 수신: {map.MapId} ({map.MapName}), 웨이브 {map.Waves.Count}개, 맵 변화 {map.MapChanges.Count}개, BGM {map.Bgm?.List.Count ?? 0}개");
        }

        void OnSnapshot(BattleSnapshot snapshot)
        {
            foreach (var state in snapshot.Players)
            {
                var position = _origin + new Vector3(state.Position.X, state.Position.Y, state.Position.Z);
                _targets[state.PlayerId] = position;
                if (!_players.ContainsKey(state.PlayerId)) _players[state.PlayerId] = CreateCube(state.PlayerId, position);
            }
        }

        Transform CreateCube(string playerId, Vector3 position)
        {
            var cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
            cube.name = "Player " + playerId;
            Destroy(cube.GetComponent<Collider>()); // 표시 전용. 충돌·판정은 서버가 함
            cube.transform.SetParent(transform, false);
            cube.transform.position = position;
            cube.transform.localScale = CubeScale;
            cube.GetComponent<Renderer>().material.color = playerId == PlayerSession.PlayerId ? Color.green : Color.red;
            return cube.transform;
        }

        // 카메라가 보는 방향 기준으로 입력을 월드 XZ 방향으로 바꿉니다 (카메라가 없으면 월드 기준).
        static Vector3 CameraRelative(Vector2 input)
        {
            var camera = Camera.main;
            if (camera == null) return new Vector3(input.x, 0f, input.y);
            var forward = Vector3.ProjectOnPlane(camera.transform.forward, Vector3.up).normalized;
            var right = Vector3.ProjectOnPlane(camera.transform.right, Vector3.up).normalized;
            return Vector3.ClampMagnitude(forward * input.y + right * input.x, 1f);
        }
    }
}
