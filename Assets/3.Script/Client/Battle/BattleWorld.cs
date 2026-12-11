using System.Collections.Generic;
using N3.Client.Auth;
using N3.Client.Testing;
using N3.Protocol.V1;
using UnityEngine;
using UnityEngine.InputSystem;
using PlayerInput = N3.Protocol.V1.PlayerInput;

namespace N3.Client.Battle
{
    /// <summary>
    /// 전투 화면의 플레이어 표시 (서버 권한). 이동 입력(WASD·방향키)만 서버로 보내고, 위치는 서버 스냅샷대로 그립니다.
    /// - 내 플레이어는 초록, 다른 플레이어는 빨강 임시 큐브. 캐릭터 리소스가 오면 큐브 생성 부분만 교체합니다.
    /// - 서버 좌표는 전투 구역 기준점에서의 상대 좌표입니다. 기준점은 임시로 씬의 테스트 큐브(TestCubeWasdMover) 위치를 쓰고,
    ///   그 로컬 전용 테스트 큐브는 끕니다. 스테이지 데이터가 확정되면 기준점·스폰을 데이터로 옮깁니다.
    /// - 스냅샷은 전체 상태라서 받아들인 스냅샷에 없는 플레이어 표시는 지웁니다. 새 BattleStart를 받으면 이전 표시를 모두 지웁니다.
    /// - 켜질 때 BattleClient의 현재 전투·마지막 스냅샷으로 표시를 다시 만들고, 꺼진 동안 온 콜백은 무시합니다.
    /// - 전투가 비활성이면 보간·입력을 멈춥니다. 꺼질 때·포커스를 잃을 때 정지(0) 입력을 한 번 보내고(비신뢰, 도착 보장 없음),
    ///   포커스가 없는 동안에는 0만 보냅니다.
    /// SceneFlow가 전투 씬을 불러온 뒤 만듭니다.
    /// </summary>
    public sealed class BattleWorld : MonoBehaviour
    {
        const float InputInterval = 0.05f; // 초당 20회
        const float Smoothing = 15f;       // 스냅샷 사이 보간 속도

        static readonly Vector3 CubeScale = new Vector3(0.6f, 1.5f, 0.6f);

        readonly Dictionary<string, Transform> _players = new Dictionary<string, Transform>();
        readonly Dictionary<string, Vector3> _targets = new Dictionary<string, Vector3>();
        readonly HashSet<string> _seen = new HashSet<string>();
        readonly List<string> _absent = new List<string>();
        Vector3 _origin;
        InputAction _move;
        float _inputTimer;
        bool _subscribed;
        bool _live; // OnEnable 완료 ~ OnDisable 시작. 발행자가 미리 복사한 콜백도 이 값으로 거릅니다.
        Material _localMaterial;  // 이 인스턴스가 만든 색 재질 (OnDestroy에서 파괴)
        Material _remoteMaterial;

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
            if (!_subscribed)
            {
                BattleClient.SnapshotReceived += OnSnapshot;
                BattleClient.BattleStarted += OnBattleStarted;
                _subscribed = true;
            }
            _inputTimer = 0f;
            _live = true;
            Hydrate();
        }

        void OnDisable()
        {
            if (_live) SendStop();
            _live = false;
            _move?.Disable();
            Unsubscribe();
        }

        void OnDestroy()
        {
            _live = false;
            Unsubscribe();
            _move?.Dispose();
            _move = null;
            ClearPlayers();
            DestroyOwned(_localMaterial);
            DestroyOwned(_remoteMaterial);
            _localMaterial = _remoteMaterial = null;
        }

        void OnApplicationFocus(bool focused)
        {
            if (!focused && _live) SendStop();
        }

        void Update()
        {
            if (!BattleClient.IsBattleActive)
            {
                _inputTimer = 0f;
                return;
            }

            var t = 1f - Mathf.Exp(-Smoothing * Time.deltaTime);
            foreach (var pair in _players)
                if (pair.Value != null) pair.Value.position = Vector3.Lerp(pair.Value.position, _targets[pair.Key], t);

            if ((_inputTimer += Time.deltaTime) < InputInterval) return;
            _inputTimer = 0f;
            var direction = Application.isFocused ? CameraRelative(_move.ReadValue<Vector2>()) : Vector3.zero;
            BattleClient.SendInput(new PlayerInput { MoveX = direction.x, MoveZ = direction.z });
        }

        void Unsubscribe()
        {
            if (!_subscribed) return;
            BattleClient.SnapshotReceived -= OnSnapshot;
            BattleClient.BattleStarted -= OnBattleStarted;
            _subscribed = false;
        }

        static void SendStop() => BattleClient.SendInput(new PlayerInput());

        // 꺼진 동안 바뀌었을 수 있으므로 기존 표시를 지우고 현재 전투의 마지막 스냅샷으로 다시 만듭니다.
        void Hydrate()
        {
            ClearPlayers();
            if (!BattleClient.IsBattleActive) return;
            var snapshot = BattleClient.LatestSnapshot;
            if (snapshot != null) Apply(snapshot, true);
        }

        // 메인 서버 → 전투 서버 → 클라이언트로 온 맵 데이터 확인용 로그 (맵 변화·웨이브 연출은 아직 없음)
        void OnBattleStarted(BattleStart start)
        {
            if (!_live) return;
            ClearPlayers(); // 새 전투·재접속: 이전 표시를 버리고 다음 스냅샷으로 다시 만듦
            var map = BattleClient.LatestMap; // 해시 확인을 통과한 맵만
            Debug.Log(map == null
                ? "[BattleWorld] 맵 데이터 없음 또는 확인 실패"
                : $"[BattleWorld] 맵 수신(해시 확인): 방 #{start.RoomNo}, {map.MapId}, 일반 웨이브 {map.SpawnPolicy?.Waves.Count ?? 0}개, " +
                  $"음악 레이어 {map.Music?.Layers.Count ?? 0}개, 압박 스폰 {(map.ObjectivePressure?.Enabled == true ? map.ObjectivePressure.DurationSeconds + "초" : "없음")}");
        }

        // BattleClient가 검사·순서 확인을 마친 스냅샷만 옵니다.
        void OnSnapshot(BattleSnapshot snapshot)
        {
            if (!_live || !BattleClient.IsBattleActive) return;
            Apply(snapshot, false);
        }

        void Apply(BattleSnapshot snapshot, bool snap)
        {
            _seen.Clear();
            foreach (var state in snapshot.Players)
            {
                var id = state.PlayerId;
                var position = _origin + new Vector3(state.Position.X, state.Position.Y, state.Position.Z);
                _seen.Add(id);
                _targets[id] = position;
                if (_players.TryGetValue(id, out var player) && player != null)
                {
                    if (snap) player.position = position;
                }
                else _players[id] = CreateCube(id, position);
            }

            _absent.Clear();
            foreach (var id in _players.Keys)
                if (!_seen.Contains(id)) _absent.Add(id);
            foreach (var id in _absent)
            {
                if (_players[id] != null) DestroyOwned(_players[id].gameObject);
                _players.Remove(id);
                _targets.Remove(id);
            }
        }

        void ClearPlayers()
        {
            foreach (var player in _players.Values)
                if (player != null) DestroyOwned(player.gameObject);
            _players.Clear();
            _targets.Clear();
        }

        Transform CreateCube(string playerId, Vector3 position)
        {
            var cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
            cube.name = "Player " + playerId;
            DestroyOwned(cube.GetComponent<Collider>()); // 표시 전용. 충돌·판정은 서버가 함
            cube.transform.SetParent(transform, false);
            cube.transform.position = position;
            cube.transform.localScale = CubeScale;
            var renderer = cube.GetComponent<Renderer>();
            renderer.sharedMaterial = PlayerMaterial(renderer.sharedMaterial, playerId == PlayerSession.PlayerId);
            return cube.transform;
        }

        // 큐브마다 재질 사본을 만들지 않고 색별 재질 하나를 이 인스턴스가 소유합니다.
        Material PlayerMaterial(Material source, bool local)
        {
            if (local)
            {
                if (_localMaterial == null) _localMaterial = new Material(source) { name = "N3 Local Player", color = Color.green };
                return _localMaterial;
            }
            if (_remoteMaterial == null) _remoteMaterial = new Material(source) { name = "N3 Remote Player", color = Color.red };
            return _remoteMaterial;
        }

        // 실행 중에는 Destroy, 에디터 정지 상태(격리 검사 등)에서는 즉시 파괴합니다.
        static void DestroyOwned(Object target)
        {
            if (target == null) return;
            if (Application.isPlaying) Destroy(target);
            else DestroyImmediate(target);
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
