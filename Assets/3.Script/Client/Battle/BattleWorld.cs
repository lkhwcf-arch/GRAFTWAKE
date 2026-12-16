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
    /// - 씬의 테스트 큐브(TestCubeWasdMover)에 붙은 캐릭터를 복제해 씁니다. 상대는 붉은색을 입힙니다. 캐릭터가 없는 씬은 임시 큐브(초록/빨강)입니다.
    /// - 위치는 SnapshotPlayback으로 서버보다 0.1초 늦게 재생하고, 이동 속도는 그 위치 변화로 구해 애니메이션에 씁니다.
    /// - 바라보는 방향·무기는 아직 계약(battle.proto)에 없어, 방향은 이동 방향으로 보여 주고 무기는 표시하지 않습니다.
    /// - 서버 좌표는 전투 구역 기준점에서의 상대 좌표입니다. 기준점은 임시로 테스트 큐브 위치를 쓰고,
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
        const float TurnDegreesPerSecond = 720f;

        static readonly Vector3 CubeScale = new Vector3(0.6f, 1.5f, 0.6f);
        static readonly int BaseColor = Shader.PropertyToID("_BaseColor");

        sealed class PlayerView
        {
            public Transform Root;
            public CharacterMotion Motion;
        }

        readonly Dictionary<string, PlayerView> _players = new Dictionary<string, PlayerView>();
        readonly SnapshotPlayback _playback = new SnapshotPlayback();
        readonly HashSet<string> _seen = new HashSet<string>();
        readonly List<string> _absent = new List<string>();
        Vector3 _origin;
        InputAction _move;
        float _inputTimer;
        bool _subscribed;
        bool _live; // OnEnable 완료 ~ OnDisable 시작. 발행자가 미리 복사한 콜백도 이 값으로 거릅니다.
        Transform _character;     // 복제할 씬 캐릭터 (없으면 null). 아래는 큐브 기준 배치
        Vector3 _characterPosition, _characterScale;
        Quaternion _characterRotation;

        void Awake()
        {
            var testCube = FindAnyObjectByType<TestCubeWasdMover>();
            if (testCube != null)
            {
                _origin = testCube.transform.position;
                FindCharacter(testCube.transform);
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
                foreach (var player in _players.Values) player.Motion.Show(Vector3.zero, player.Root.forward); // 끊긴 동안 제자리 달리기 방지
                return;
            }

            ShowPlayers();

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
            if (snapshot != null) Apply(snapshot);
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
            Apply(snapshot);
        }

        void Apply(BattleSnapshot snapshot)
        {
            _playback.Add(snapshot, Time.unscaledTimeAsDouble);
            _seen.Clear();
            foreach (var state in snapshot.Players)
            {
                _seen.Add(state.PlayerId);
                if (!_players.ContainsKey(state.PlayerId)) _players[state.PlayerId] = CreatePlayer(state.PlayerId, World(state.Position));
            }

            _absent.Clear();
            foreach (var id in _players.Keys)
                if (!_seen.Contains(id)) _absent.Add(id);
            foreach (var id in _absent)
            {
                DestroyOwned(_players[id].Root.gameObject);
                _players.Remove(id);
            }
        }

        void ShowPlayers()
        {
            if (!_playback.Step(Time.unscaledDeltaTime, out var from, out var to, out var t, out var seconds)) return;
            foreach (var state in to.Players)
            {
                if (!_players.TryGetValue(state.PlayerId, out var player)) continue;
                var end = World(state.Position);
                var start = end;
                foreach (var previous in from.Players)
                    if (previous.PlayerId == state.PlayerId) { start = World(previous.Position); break; }
                var velocity = seconds > 0f ? (end - start) / seconds : Vector3.zero;

                var root = player.Root;
                root.position = Vector3.Lerp(start, end, t);
                var heading = new Vector3(velocity.x, 0f, velocity.z);
                if (heading.sqrMagnitude > 0.01f)
                    root.rotation = Quaternion.RotateTowards(root.rotation, Quaternion.LookRotation(heading), TurnDegreesPerSecond * Time.deltaTime);
                player.Motion.Show(velocity, heading.normalized); // 방향 계약이 없어 항상 앞으로 이동
            }
        }

        Vector3 World(Vec3 position) => _origin + new Vector3(position.X, position.Y, position.Z);

        void ClearPlayers()
        {
            foreach (var player in _players.Values)
                if (player.Root != null) DestroyOwned(player.Root.gameObject);
            _players.Clear();
            _playback.Clear();
        }

        // 큐브 바로 아래 자식 중 PlayerWeapons가 있는 캐릭터와, 큐브에서 본 위치·회전·크기를 기억합니다.
        void FindCharacter(Transform cube)
        {
            var weapons = cube.GetComponentInChildren<PlayerWeapons>();
            if (weapons == null) return;
            _character = weapons.transform;
            while (_character.parent != cube) _character = _character.parent;
            var toCube = Quaternion.Inverse(cube.rotation);
            _characterPosition = toCube * (_character.position - cube.position);
            _characterRotation = toCube * _character.rotation;
            _characterScale = _character.lossyScale;
        }

        // 표시 전용. 충돌·판정은 서버가 함
        PlayerView CreatePlayer(string playerId, Vector3 position)
        {
            var local = playerId == PlayerSession.PlayerId;
            var root = new GameObject("Player " + playerId).transform;
            root.SetParent(transform, false);
            root.position = position;
            if (_character != null)
            {
                var body = Instantiate(_character, root);
                body.localPosition = _characterPosition;
                body.localRotation = _characterRotation;
                body.localScale = _characterScale;
                if (!local) Tint(root, new Color(1f, 0.55f, 0.55f));
            }
            else
            {
                var cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
                DestroyOwned(cube.GetComponent<Collider>());
                cube.transform.SetParent(root, false);
                cube.transform.localScale = CubeScale;
                Tint(root, local ? Color.green : Color.red);
            }
            return new PlayerView { Root = root, Motion = new CharacterMotion(root) };
        }

        // 재질 사본을 만들지 않고 렌더러에만 색을 덮어씁니다.
        static void Tint(Transform root, Color color)
        {
            var block = new MaterialPropertyBlock();
            block.SetColor(BaseColor, color);
            foreach (var renderer in root.GetComponentsInChildren<Renderer>()) renderer.SetPropertyBlock(block);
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
