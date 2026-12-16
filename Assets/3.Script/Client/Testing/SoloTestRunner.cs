#if UNITY_EDITOR
using System.Collections.Generic;
using System.IO;
using System.Linq;
using N3.Shared.Content;
using N3.Shared.Gimmicks;
using N3.Shared.Maps;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;

namespace N3.Client.Testing
{
    /// <summary>
    /// Temporary local test only (에디터 전용, 서버 없음). N3 > 로컬 1인 테스트 창에서 등록한 맵 설계 JSON 대로 Stage1 1-1 흐름을 클라이언트 혼자 돌립니다:
    /// 플레이어가 아레나에 들어옴 → startDelaySeconds → 일반 웨이브(총수·간격·동시 수·원거리 상한) → 목표 타이머 + 압박 스폰 → 문 기믹 해결 시 성공, 시간 초과 시 실패.
    /// shortcut: 전투·피해·원거리 투사체 없음(Space 로 가까운 몬스터 처치), 스폰 앵커가 JSON 에 없어 아레나 바닥 위 임의 위치, 원거리는 근거리 모델을 파랗게 칠해 대신함.
    /// 서버 판정이 생기면 이 실행기는 지웁니다.
    /// </summary>
    public sealed class SoloTestRunner : MonoBehaviour
    {
        const string MonsterPrefabPath = "Assets/2.Model/Prefabs/Monster_3/Monster_Melee.prefab";
        const string TrialGroup = "GW_Stage1_1_1_Monsters_Trial";
        const string ArenaDeck = "GW_S1_01_Arena_Deck";
        const float KillRange = 6f, InteractRange = 4f; // 몬스터 길이 4.5m 라 붙어 있어도 중심까지 3m 가까이 됨

        enum Phase { WaitingForPlayer, StartDelay, Waves, Objective, Success, Failure }

        MapDesignJson _map;
        Transform _player;
        GameObject _prefab;
        Gimmick _gimmick;
        Bounds _arena;
        float _floorY;
        readonly List<SoloMonster> _monsters = new List<SoloMonster>();
        Phase _phase;
        float _timer, _spawnClock, _pressureClock;
        int _wave, _meleeLeft, _rangedLeft;
        string _note = "";

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Boot()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded; // 도메인 리로드를 끈 설정에서 중복 등록 방지
            SceneManager.sceneLoaded += OnSceneLoaded;
            TryStart(SceneManager.GetActiveScene());
        }

        static void OnSceneLoaded(Scene scene, LoadSceneMode mode) => TryStart(scene);

        static void TryStart(Scene scene)
        {
            if (!UnityEditor.EditorPrefs.GetBool(MapDesignJson.EnabledPrefKey, false)) return;
            if (scene.name != Stage1ArenaPreview.SceneName || FindAnyObjectByType<SoloTestRunner>() != null) return;
            var path = MapDesignJson.RegisteredPath;
            var map = File.Exists(path) ? MapDesignJson.Parse(File.ReadAllText(path), out var error) : null;
            if (map == null)
            {
                Debug.LogError("[1인 테스트] 등록된 JSON 을 읽지 못했습니다. N3 > 로컬 1인 테스트 창에서 다시 등록하세요.");
                return;
            }
            var runner = new GameObject("N3 Solo Test").AddComponent<SoloTestRunner>();
            runner._map = map;
        }

        void Start()
        {
            var mover = FindAnyObjectByType<TestCubeWasdMover>();
            _prefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(MonsterPrefabPath);
            if (mover == null || _prefab == null)
            {
                Debug.LogError("[1인 테스트] 플레이어(TestCubeWasdMover) 또는 " + MonsterPrefabPath + " 가 없어 시작하지 않습니다.");
                enabled = false;
                return;
            }
            _player = mover.transform;

            var all = gameObject.scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<Transform>(true)).ToArray();
            var trial = all.FirstOrDefault(t => t.name == TrialGroup);
            if (trial) trial.gameObject.SetActive(false); // 씬에 세워 둔 시범 몬스터는 테스트 중 숨김
            var deck = all.FirstOrDefault(t => t.name == ArenaDeck && t.gameObject.activeInHierarchy);
            var renderers = deck ? deck.GetComponentsInChildren<Renderer>() : new Renderer[0];
            _arena = renderers.Length > 0 ? renderers[0].bounds : new Bounds(Vector3.zero, new Vector3(30f, 2f, 30f));
            foreach (var r in renderers) _arena.Encapsulate(r.bounds);

            _gimmick = Gimmick.All.FirstOrDefault(g => g.Kind == _map.GimmickKind);
            if (_gimmick) _gimmick.Apply(GimmickState.Locked);
            _phase = Phase.WaitingForPlayer;
            Debug.Log($"[1인 테스트] {_map.mapId} 시작 대기: 아레나에 들어가면 {_map.startDelaySeconds}초 뒤 웨이브 시작");
        }

        void Update()
        {
            _monsters.RemoveAll(m => m == null);
            var keyboard = Keyboard.current;
            if (keyboard != null && keyboard.spaceKey.wasPressedThisFrame) KillNearest();
            if (keyboard != null && keyboard.eKey.wasPressedThisFrame) TrySolve();

            var dt = Time.deltaTime;
            switch (_phase)
            {
                case Phase.WaitingForPlayer:
                    if (InsideArena(_player.position))
                    {
                        // 플레이어 발 높이를 스폰 높이로 씀. 바닥보다 조금 높으면 몬스터가 내려앉음
                        var body = _player.GetComponent<Collider>();
                        _floorY = body ? body.bounds.min.y : _player.position.y;
                        _phase = Phase.StartDelay;
                        _timer = _map.startDelaySeconds;
                    }
                    break;
                case Phase.StartDelay:
                    if ((_timer -= dt) <= 0f) BeginWave(0);
                    break;
                case Phase.Waves:
                    UpdateWave(dt);
                    break;
                case Phase.Objective:
                    UpdateObjective(dt);
                    break;
            }
        }

        void BeginWave(int index)
        {
            var wave = _map.spawnPolicy.waves[index];
            _wave = index;
            _rangedLeft = Mathf.RoundToInt(wave.totalCount * _map.RangedShare);
            _meleeLeft = wave.totalCount - _rangedLeft;
            _spawnClock = 0f;
            _timer = 0f;
            _phase = Phase.Waves;
        }

        void UpdateWave(float dt)
        {
            var wave = _map.spawnPolicy.waves[_wave];
            var normals = _monsters.Where(m => !m.Dead && !m.Pressure).ToList();
            if (_meleeLeft + _rangedLeft > 0)
            {
                // 막혀 있는 동안은 시계가 0 에 머물러, 자리가 나면 바로 하나 스폰 후 간격을 다시 셈 (onCapacityReleased)
                _spawnClock = Mathf.Max(0f, _spawnClock - dt);
                if (_spawnClock > 0f || normals.Count >= wave.maxConcurrentMonsters) return;
                var rangedOpen = _rangedLeft > 0 && normals.Count(m => m.Ranged) < wave.maxConcurrentRanged;
                if (_meleeLeft == 0 && !rangedOpen) return;
                // 남은 수에 비례해 고르되 상한에 걸린 종류는 뺌 (selectEntry: weighted_remaining_count_excluding_capped_types)
                var ranged = rangedOpen && Random.Range(0, _meleeLeft + _rangedLeft) < _rangedLeft;
                if (ranged) _rangedLeft--; else _meleeLeft--;
                Spawn(NormalSpawnPoint(), ranged, false);
                _spawnClock = wave.globalSpawnIntervalSeconds;
                return;
            }
            if (normals.Count > 0) return;
            if (_wave + 1 < _map.spawnPolicy.waves.Length)
            {
                if ((_timer += dt) >= _map.interWaveDelaySeconds) BeginWave(_wave + 1);
                return;
            }
            BeginObjective();
        }

        void BeginObjective()
        {
            if (_gimmick) _gimmick.Apply(GimmickState.Active);
            _phase = Phase.Objective;
            _timer = _map.objectivePressure.enabled ? _map.objectivePressure.durationSeconds : float.PositiveInfinity;
            _pressureClock = 0f; // firstTick: immediate_at_state_entry
        }

        void UpdateObjective(float dt)
        {
            if ((_timer -= dt) <= 0f)
            {
                _phase = Phase.Failure;
                _note = "목표 시간 초과";
                Debug.Log("[1인 테스트] 실패: 목표 시간 초과");
                return;
            }
            var pressure = _map.objectivePressure;
            if (!pressure.enabled || (_pressureClock -= dt) > 0f) return;
            _pressureClock += Mathf.Max(0.1f, pressure.spawnIntervalSecondsPerPoint);
            var e = _arena.extents * 0.6f; // 모서리가 깎인 바닥이라 더 크면 투명 벽 밖에 스폰됨
            for (int point = 0; point < pressure.spawnPointCount; point++)
            {
                // PressureSpawn_01~ 위치가 JSON 에 없어 아레나 네 모서리 쪽을 차례로 씀
                var corner = _arena.center + new Vector3((point & 1) == 0 ? -e.x : e.x, 0f, (point & 2) == 0 ? -e.z : e.z);
                for (int i = 0; i < Mathf.Max(1, pressure.spawnCountPerPointPerTick); i++)
                    Spawn(corner + Flat(Random.insideUnitSphere) * 3f, Random.value < 0.5f, true);
            }
        }

        void TrySolve()
        {
            if (_phase != Phase.Objective || _gimmick == null) return;
            if (Vector3.Distance(Flat(_player.position), Flat(_gimmick.transform.position)) > InteractRange)
            {
                _note = $"문에서 {InteractRange}m 안으로 가서 E";
                return;
            }
            _gimmick.Apply(GimmickState.Solved);
            _phase = Phase.Success;
            _note = "문 열림. 남은 압박 몬스터는 계속 쫓아옵니다";
            Debug.Log("[1인 테스트] 성공: " + _map.GimmickKind + " 해결");
        }

        void Spawn(Vector3 position, bool ranged, bool pressure)
        {
            position.y = _floorY;
            var go = Instantiate(_prefab, position, Quaternion.LookRotation(Flat(_player.position - position) + Vector3.forward * 0.001f));
            go.name = (ranged ? "Solo_Ranged" : "Solo_Melee") + (pressure ? "_Pressure" : "");
            var monster = go.AddComponent<SoloMonster>();
            monster.Init(_player, ranged, pressure);
            _monsters.Add(monster);
        }

        void KillNearest()
        {
            var target = _monsters.Where(m => !m.Dead)
                .OrderBy(m => (m.transform.position - _player.position).sqrMagnitude).FirstOrDefault();
            if (target && Vector3.Distance(target.transform.position, _player.position) <= KillRange) target.Kill();
        }

        void SkipWave()
        {
            if (_phase != Phase.Waves && _phase != Phase.StartDelay) return;
            if (_phase == Phase.StartDelay) BeginWave(0);
            _meleeLeft = _rangedLeft = 0;
            foreach (var m in _monsters.Where(m => !m.Dead && !m.Pressure)) m.Kill();
        }

        Vector3 NormalSpawnPoint()
        {
            var angle = Random.Range(0f, Mathf.PI * 2f);
            var radius = Mathf.Min(_arena.extents.x, _arena.extents.z) * Random.Range(0.4f, 0.7f);
            return _arena.center + new Vector3(Mathf.Sin(angle), 0f, Mathf.Cos(angle)) * radius;
        }

        bool InsideArena(Vector3 p) =>
            Mathf.Abs(p.x - _arena.center.x) < _arena.extents.x * 0.9f && Mathf.Abs(p.z - _arena.center.z) < _arena.extents.z * 0.9f;

        static Vector3 Flat(Vector3 v) => new Vector3(v.x, 0f, v.z);

        // 몬스터 이동(Update)이 끝난 뒤 겹친 몸통을 떼어 놓음
        void LateUpdate()
        {
            for (int i = 0; i < _monsters.Count; i++)
                for (int j = i + 1; j < _monsters.Count; j++)
                    if (_monsters[i] && _monsters[j]) SoloMonster.Separate(_monsters[i], _monsters[j], _player.position);
        }

        void OnGUI()
        {
            if (_map == null || _player == null) return;
            GUILayout.BeginArea(new Rect(Screen.width - 330f, 10f, 320f, 330f), GUI.skin.box);
            GUILayout.Label($"로컬 1인 테스트 ({_map.mapId})");
            var waves = _map.spawnPolicy.waves;
            var alive = _monsters.Where(m => !m.Dead).ToList();
            switch (_phase)
            {
                case Phase.WaitingForPlayer: GUILayout.Label("대기: 아레나 안으로 들어가면 시작"); break;
                case Phase.StartDelay: GUILayout.Label($"시작까지 {_timer:0.0}초"); break;
                case Phase.Waves:
                    GUILayout.Label($"웨이브 {_wave + 1}/{waves.Length}  남은 스폰 근거리 {_meleeLeft} · 원거리 {_rangedLeft}");
                    GUILayout.Label($"동시 상한 {waves[_wave].maxConcurrentMonsters} (원거리 {waves[_wave].maxConcurrentRanged}), 간격 {waves[_wave].globalSpawnIntervalSeconds}초");
                    break;
                case Phase.Objective:
                    GUILayout.Label(float.IsInfinity(_timer) ? "목표: 문 기믹을 해결하세요" : $"목표 남은 시간 {_timer:0.0}초 (압박 스폰 중)");
                    GUILayout.Label(_gimmick ? "문 근처에서 E: " + _map.GimmickKind : "기믹 '" + _map.GimmickKind + "' 을 씬에서 찾지 못함");
                    break;
                case Phase.Success: GUILayout.Label("성공"); break;
                case Phase.Failure: GUILayout.Label("실패"); break;
            }
            GUILayout.Label($"생존 {alive.Count} (근거리 {alive.Count(m => !m.Ranged)}, 원거리 {alive.Count(m => m.Ranged)}, 압박 {alive.Count(m => m.Pressure)})");
            if (_note.Length > 0) GUILayout.Label(_note);
            GUILayout.Space(4f);
            GUILayout.Label($"Space: {KillRange}m 안 가장 가까운 몬스터 처치\nE: 문 기믹 (목표 단계)");
            if (GUILayout.Button("현재 웨이브 건너뛰기")) SkipWave();
            if (GUILayout.Button("생존 몬스터 전부 처치")) foreach (var m in alive) m.Kill();
            if (GUILayout.Button("처음부터 다시")) SceneManager.LoadScene(gameObject.scene.name);
            GUILayout.EndArea();
        }
    }

    /// <summary>1인 테스트용 몬스터: 등장 연출 뒤 가장 가까운 플레이어를 쫓고 가까우면 공격 동작만 합니다 (피해 없음).</summary>
    sealed class SoloMonster : MonoBehaviour
    {
        // 몬스터 프리팹 4.5배 기준: Run 클립 보폭(원본 0.66 유닛/초 × 4.5 ≈ 3m/s)에 맞춘 속도, 멈춤 거리는 몸 길이 절반 + 여유
        const float BodyRadius = 1f, BodyHeight = 2f; // 미터
        // 서로 겹치지 않게 떼어 놓을 때 쓰는 몸통: 길이 4.6m, 폭 3m 모델을 앞뒤로 긴 캡슐로 봄 (다리 끝은 조금 겹칠 수 있음)
        const float SpaceRadius = 1.3f, SpaceHalfLength = 1f, SeparateSpeed = 6f;
        const float ChaseSpeed = 3f, MeleeStop = 2.8f, RangedStop = 8f, EmergeSeconds = 1f, AttackEvery = 1.5f;
        static readonly int SpeedId = Animator.StringToHash("Speed");

        internal bool Ranged { get; private set; }
        internal bool Pressure { get; private set; }
        internal bool Dead { get; private set; }

        Transform _target;
        Animator _animator;
        CharacterController _body;
        float _born, _nextAttack, _fallSpeed;

        internal void Init(Transform target, bool ranged, bool pressure)
        {
            _target = target;
            Ranged = ranged;
            Pressure = pressure;
            _animator = GetComponentInChildren<Animator>();
            _born = Time.time;
            // 맵 콜라이더에만 막힘. Character 레이어끼리는 충돌이 꺼져 있고, 몬스터끼리는 Separate 로 떼어 놓음
            gameObject.layer = LayerMask.NameToLayer("Character");
            var scale = transform.lossyScale.y;
            _body = gameObject.AddComponent<CharacterController>();
            _body.radius = BodyRadius / scale;
            _body.height = BodyHeight / scale;
            _body.center = Vector3.up * (BodyHeight * 0.5f / scale);
            _body.skinWidth = 0.05f / scale;
            if (!ranged) return;
            var block = new MaterialPropertyBlock();
            block.SetColor("_BaseColor", new Color(0.55f, 0.75f, 1.4f));
            foreach (var r in GetComponentsInChildren<Renderer>()) r.SetPropertyBlock(block);
        }

        void Update()
        {
            if (Dead || _target == null) return;
            var speed = 0f;
            var step = Vector3.zero;
            if (Time.time - _born >= EmergeSeconds)
            {
                var to = _target.position - transform.position;
                to.y = 0f;
                var distance = to.magnitude;
                var stop = Ranged ? RangedStop : MeleeStop;
                if (distance > 0.01f) transform.rotation = Quaternion.LookRotation(to);
                if (distance > stop)
                {
                    speed = ChaseSpeed;
                    step = to / distance * Mathf.Min(ChaseSpeed * Time.deltaTime, distance - stop);
                }
                else if (Time.time >= _nextAttack)
                {
                    _animator.SetTrigger("Attack");
                    _nextAttack = Time.time + AttackEvery;
                }
            }
            _animator.SetFloat(SpeedId, speed);
            _fallSpeed = _body.isGrounded ? -2f : _fallSpeed + Physics.gravity.y * Time.deltaTime;
            step.y = _fallSpeed * Time.deltaTime;
            _body.Move(step);
        }

        /// <summary>두 몸통이 겹치면 player에게서 먼 쪽이 비켜섭니다. 가까운 쪽까지 밀면 뒤에서 오는 몬스터가 앞줄을 플레이어 쪽으로 밀어 넣습니다.</summary>
        internal static void Separate(SoloMonster a, SoloMonster b, Vector3 player)
        {
            if (a.Dead || b.Dead) return;
            var push = Overlap(a.transform.position, a.transform.forward, b.transform.position, b.transform.forward);
            if (push == Vector3.zero) return;
            var bYields = (b.transform.position - player).sqrMagnitude >= (a.transform.position - player).sqrMagnitude;
            var (far, near) = bYields ? (b, a) : (a, b);
            push = Vector3.ClampMagnitude(bYields ? push : -push, SeparateSpeed * Time.deltaTime);
            var before = far.transform.position;
            far._body.Move(push);
            // 벽에 막혀 못 비킨 만큼은 가까운 쪽이 비켜섬
            var left = push - (far.transform.position - before);
            left.y = 0f;
            if (left.sqrMagnitude > 0.000001f) near._body.Move(-left);
        }

        /// <summary>b가 a에서 떨어지려면 움직여야 하는 수평 거리와 방향. 겹치지 않으면 0.</summary>
        internal static Vector3 Overlap(Vector3 a, Vector3 aForward, Vector3 b, Vector3 bForward)
        {
            a.y = b.y = 0f;
            if ((b - a).sqrMagnitude > 4f * (SpaceRadius + SpaceHalfLength) * (SpaceRadius + SpaceHalfLength)) return Vector3.zero;
            // 몸통 가운데 선분 둘의 가장 가까운 점. 교대로 투영하면 몇 번 만에 모임
            var onB = b;
            var onA = a;
            for (int i = 0; i < 4; i++)
            {
                onA = a + aForward * Mathf.Clamp(Vector3.Dot(onB - a, aForward), -SpaceHalfLength, SpaceHalfLength);
                onB = b + bForward * Mathf.Clamp(Vector3.Dot(onA - b, bForward), -SpaceHalfLength, SpaceHalfLength);
            }
            var gap = onB - onA;
            var distance = gap.magnitude;
            if (distance >= SpaceRadius * 2f) return Vector3.zero;
            // 가운데 선이 서로 지나가면 중심끼리의 방향, 그것도 같으면(같은 곳에 스폰) 옆으로
            if (distance < 0.01f) gap = b - a;
            if (gap.sqrMagnitude < 0.0001f) gap = new Vector3(aForward.z, 0f, -aForward.x);
            return gap.normalized * (SpaceRadius * 2f - distance);
        }

        void OnTriggerEnter(Collider other)
        {
            if (!other.TryGetComponent(out DeadZone _)) return;
            Debug.LogWarning($"[1인 테스트] {name} 이 맵 밖으로 떨어져 제거합니다: {transform.position}");
            Destroy(gameObject);
        }

        internal void Kill()
        {
            if (Dead) return;
            Dead = true;
            _animator.SetFloat(SpeedId, 0f);
            _animator.SetInteger("DeathIndex", Random.Range(0, 2));
            _animator.SetTrigger("Die");
            Destroy(gameObject, 2.5f);
        }
    }
}
#endif
