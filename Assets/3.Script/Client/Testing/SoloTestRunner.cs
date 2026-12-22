#if UNITY_EDITOR
using System.Collections.Generic;
using System.IO;
using System.Linq;
using N3.Client.Battle;
using N3.Client.Lan;
using N3.Client.View;
using N3.Shared.Content;
using N3.Shared.Gimmicks;
using N3.Shared.Maps;
using N3.Shared.Network;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;

namespace N3.Client.Testing
{
    /// <summary>
    /// Temporary local test only (에디터 전용, 서버 없음). N3 > 로컬 1인 테스트 창에서 등록한 맵 설계 JSON 대로 Stage1 1-1 흐름을 클라이언트 혼자 돌립니다:
    /// 플레이어가 아레나에 들어옴 → startDelaySeconds → 일반 웨이브(총수·간격·동시 수·원거리 상한) → 목표 타이머 + 압박 스폰 → 문 기믹 해결 시 성공, 시간 초과 시 실패.
    /// 플레이어·몬스터 수치 JSON 도 등록돼 있으면 그 값으로 전투합니다(SoloPlayer, SoloMonster). 없으면 전투 없이 Space 로 처치합니다.
    /// shortcut: 스폰 앵커가 JSON 에 없어 아레나 바닥 위 임의 위치, 레이저 몬스터는 원거리 모델을 붉게 칠해 대신함.
    /// 서버 판정이 생기면 이 실행기는 지웁니다.
    /// </summary>
    public sealed class SoloTestRunner : MonoBehaviour
    {
        const string MeleePrefabPath = "Assets/2.Model/Prefabs/Monster_3/Monster_Melee.prefab";
        const string RangedPrefabPath = "Assets/2.Model/Prefabs/Monster_2/Monster_Ranged.prefab"; // 레이저 몬스터도 전용 모델이 올 때까지 같이 씀
        const string TrialGroup = "GW_Stage1_1_1_Monsters_Trial";
        const string ArenaDeck = "GW_S1_01_Arena_Deck";
        const float KillRange = 6f, InteractRange = 4f; // 몬스터 길이 4.5m 라 붙어 있어도 중심까지 3m 가까이 됨

        enum Phase { WaitingForPlayer, StartDelay, Waves, Objective, Success, Failure }

        MapDesignJson _map;
        PlayerBalance _playerData;
        MonsterBalance _monsterData;
        SoloPlayer _combat;
        Transform _player;
        GameObject _meleePrefab, _rangedPrefab;
        Gimmick _gimmick;
        Bounds _arena;
        float _floorY;
        readonly List<SoloMonster> _monsters = new List<SoloMonster>();
        Phase _phase;
        float _timer, _spawnClock, _pressureClock;
        int _wave, _meleeLeft, _rangedLeft;
        string _note = "";
        const float SlowScale = 0.65f; // 50킬 감속 (기획서 v01). 1인 테스트만: 네트워크 전투는 시간을 바꾸지 않음
        CombatCamera _camera;
        BattleHud _hud;
        List<Renderer> _nextArea;
        uint _tick, _hitsSeen;
        int _previewKills;
        bool _previewFailed, _previewDowned, _slow, _folded;
        string _previewDeath; // 미리보기 사망 사유 (CharacterMotion.ReviveTimeoutReason·RageDeathReason), null = 사망 아님
        TestCubeWasdMover _mover;
        Vector2 _scroll;
        /// <summary>테스트 패널 영역 (GUI 좌표, 왼쪽 위 기준). SoloPlayer 가 이 위의 클릭은 공격으로 보지 않습니다.</summary>
        internal static Rect PanelRect;
        float _milestone = float.NegativeInfinity, _slowFrom = float.NegativeInfinity;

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
            if (!UnityEditor.EditorPrefs.GetBool(MapDesignJson.EnabledPrefKey, false) || BattleClient.IsActive || LanSession.IsActive) return; // 실제 전투에서는 안 함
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
            runner._playerData = File.Exists(BalanceJson.PlayerPath)
                ? Load(BalanceJson.PlayerPath, BalanceJson.ParsePlayer) : BalanceJson.LoadPlayer();
            runner._monsterData = File.Exists(BalanceJson.MonsterPath)
                ? Load(BalanceJson.MonsterPath, BalanceJson.ParseMonsters) : BalanceJson.LoadMonsters();
        }

        delegate T Parser<T>(string json, out string error);

        static T Load<T>(string path, Parser<T> parse) where T : class
        {
            if (!File.Exists(path)) return null;
            var data = parse(File.ReadAllText(path), out var error);
            if (data == null) Debug.LogError("[1인 테스트] " + Path.GetFileName(path) + ": " + error);
            return data;
        }

        GWShadowPool _shadows;

        void Start()
        {
            var mover = FindAnyObjectByType<TestCubeWasdMover>();
            _meleePrefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(MeleePrefabPath);
            _rangedPrefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(RangedPrefabPath);
            if (mover == null || _meleePrefab == null || _rangedPrefab == null)
            {
                Debug.LogError("[1인 테스트] 플레이어(TestCubeWasdMover) 또는 몬스터 프리팹(" + MeleePrefabPath + ", " + RangedPrefabPath + ")이 없어 시작하지 않습니다.");
                enabled = false;
                return;
            }
            _shadows = GWShadowPool.Create(transform);
            _player = mover.transform;
            _mover = mover;
            if (mover.ViewCamera) _camera = mover.ViewCamera.gameObject.AddComponent<CombatCamera>(); // 전투 화면(LanWorld)과 같은 연출
            if (_playerData != null && _monsterData != null)
            {
                _combat = mover.gameObject.AddComponent<SoloPlayer>();
                _combat.Init(_playerData, _monsters);
                mover.Drive = _combat.Velocity;
                mover.CanAct = () => _combat && _combat.CanAct;
                mover.CombatRunSpeed = _playerData.movement.baseSpeedUnitsPerSecond;
                Debug.Log($"[1인 테스트] 수치 적용: {_playerData.sourceRevision}, {_monsterData.sourceRevision}");
                if (BattleAssets.Get && BattleAssets.Get.battleHud) _hud = BattleHud.Create(transform); // 전투 HUD 그대로 (킬 숫자·물결·50킬 색)
                _combat.HudShown = _hud;
            }
            var all = StageDressing.Walk(gameObject.scene); // 씬은 한 번만 훑음
            _nextArea = StageDressing.Hide(StageDressing.NextAreaRoots(all)); // 1-1 동안 1-2 모습만 숨김, 문이 열리면 되돌림
            StageDressing.Haze(all);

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
            // 쓰러진 동안(실제·미리보기) Space·E 도 막음. 패널 버튼(복귀·처음부터 다시)은 그대로
            var act = !_previewDowned && (!_combat || _combat.CanAct);
            if (act && keyboard != null && keyboard.spaceKey.wasPressedThisFrame) KillNearest();
            if (act && keyboard != null && keyboard.eKey.wasPressedThisFrame) TrySolve();

            if (_combat && _combat.Downed && _phase != Phase.Failure)
            {
                _phase = Phase.Failure;
                _note = "플레이어 쓰러짐";
                Debug.Log("[1인 테스트] 실패: 플레이어 쓰러짐. " + Record());
            }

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
            if (_phase == Phase.Success) CombatFx.ShowNextArea(_nextArea);
            FeedCamera();
            SlowMotion();
        }

        // 1인 상태를 스냅샷 모양으로 넘겨 LAN 과 같은 규칙(처치·피격·50킬·궁극기·실패)으로 재생. HUD 도 같은 상태로
        void FeedCamera()
        {
            if (!_camera) return;
            var me = new LanPlayerState
            {
                Id = 1, Position = SoloPlayer.Chest(_player), Yaw = _player.eulerAngles.y,
                Hp = _previewDowned ? 0f : _combat ? _combat.Hp : 1f, Kills = _combat ? (uint)_combat.Kills : 0u, AttackCount = _combat ? _combat.Attacks : 0u,
            };
            if (_combat)
            {
                me.Stamina = _combat.Stamina;
                me.WeaponSlot = (byte)_combat.Weapon.slot;
                me.Ammo = (ushort)Mathf.Max(0, _combat.Ammo);
                me.Reloading = _combat.Reloading;
                // 1인 판정은 명중을 바로 알므로 처치가 아닌 명중마다 가볍게 (최소 간격·피격 우선은 카메라가 지킴)
                if (_combat.HitsLanded != _hitsSeen) _camera.Strike(-_player.forward, Time.unscaledTime);
                _hitsSeen = _combat.HitsLanded;
            }
            // 1인 HP 0 = 전원 쓰러짐 실패와 같아 10_Down. 사망(10_Death)은 미리보기 사유가 있을 때만
            if (_previewDeath == CharacterMotion.RageDeathReason) me.Rage = _playerData != null ? _playerData.rage.maxGauge : 100f;
            var state = new LanSnapshot
            {
                Tick = ++_tick, Players = new[] { me }, TeamKills = me.Kills + (uint)_previewKills,
                Phase = _phase == Phase.Failure || _previewFailed ? LanPhase.Failed : LanPhase.Waves,
                FailReason = _previewDeath,
                UltimateSecondsLeft = _combat ? _combat.UltimateLeft : 0f, UltimatePoints = _combat ? _combat.UltimatePoints : 0f,
            };
            if (_mover) _mover.Pose = CharacterMotion.PoseOf(me.Downed, me.ReviveSecondsLeft, state.Phase == LanPhase.Failed, state.FailReason);
            _camera.Read(state, 1, Time.unscaledTime);
            if (!_hud) return;
            state.Tick = (uint)(Time.timeSinceLevelLoad * BattleNetwork.SimulationHz); // HUD 경과 시간
            _hud.Show(state, 1, _playerData, Time.time, !_combat || !_combat.CanDash);
            _hud.Flash(Time.unscaledTime - _camera.MilestoneAt);
            // 머리 위 1P: LanWorld 와 같은 높이·흔들림 보정. 쓰러짐(실제·미리보기 HP 0)이면 숨김
            _hud.PlaceMarker(1, _mover.ViewCamera.WorldToScreenPoint(_player.position + Vector3.up * 1.6f) - (Vector3)_camera.ShakePixels, me.Hp > 0f);
        }

        // 50킬 단계가 오르면(미리보기 포함) 줌과 같은 길이 동안 게임 시간을 늦춤. 시계는 실시간이라 감속에 늘어나지 않음
        void SlowMotion()
        {
            if (_camera && _camera.MilestoneAt != _milestone)
            {
                _milestone = _camera.MilestoneAt;
                _slowFrom = Time.unscaledTime;
            }
            var slow = Time.unscaledTime - _slowFrom < CombatCamera.KillSeconds;
            if (slow == _slow) return;
            _slow = slow;
            Time.timeScale = slow ? SlowScale : 1f;
        }

        void StopSlowMotion()
        {
            _slowFrom = float.NegativeInfinity;
            if (_slow) Time.timeScale = 1f;
            _slow = false;
        }

        /// <summary>
        /// 연출 미리보기 (패널 버튼·MCP). 0 처치, 1 피격(화면 피), 2 50킬(감속), 3 사망(쓰러짐 안내·바닥 피·실패 확대), 4 복귀 — 실제 처치 수·HP 와 무관합니다.
        /// 5 쓰러짐(나만: 확대·안내·바닥 피), 6 궁극기 흑백, 7 누적 처치 +50 (킬 숫자·물결 단계·50킬 줌·감속을 실제 경로로),
        /// 8 광폭화 100% 사망 (HUD 게이지 maxGauge, 10_Death, 서버 계약에는 없는 로컬 미리보기). 3 사망은 10_Death, 5 는 10_Down. 4 복귀가 3·5·7·8 을 되돌립니다.
        /// </summary>
        internal void PreviewCamera(int index)
        {
            if (!_camera) return;
            if (index <= 2) _camera.Preview(index, Time.unscaledTime);
            else if (index == 3 || index == 5 || index == 8) // 5 쓰러짐(10_Down), 3 사망(소생 시간 초과, 10_Death), 8 광폭화 100% 사망(10_Death)
            {
                if (!_previewDowned) LanPlayerView.Splatter(_player.position);
                _previewDowned = true;
                _previewFailed = index != 5; // 3·8 뒤의 5 는 다시 쓰러짐으로
                _previewDeath = index == 5 ? null : index == 8 ? CharacterMotion.RageDeathReason : CharacterMotion.ReviveTimeoutReason;
            }
            else if (index == 6) _camera.Preview(3, Time.unscaledTime);
            else if (index == 7) _previewKills += 50;
            else
            {
                _previewFailed = _previewDowned = false;
                _previewDeath = null;
                _previewKills = 0;
                StopSlowMotion();
                if (_hud) _hud.ResetKills();
                _camera.Rejoin(false, 0); // 흔들림·50킬 줌 해제, 다음 스냅샷부터 다시 기준
            }
            if (_combat) _combat.Held = _previewDowned; // 미리보기 쓰러짐·복귀를 이 자리에서 바로 조작에 반영
        }

        void OnDisable() => StopSlowMotion();

        void OnDestroy()
        {
            PanelRect = default;
            StopSlowMotion();
            CombatFx.ShowNextArea(_nextArea);
            if (_camera) Destroy(_camera); // 꺼지며 기본 투영으로 복귀
        }

        string Record() => _combat == null ? "" : $"웨이브 {_wave + 1}, 처치 {_combat.Kills}, 준 피해 {_combat.DamageDealt:0}, 받은 피해 {_combat.DamageTaken:0}({_combat.HitsTaken}회), 가드 {_combat.Guarded}, 회복 {_combat.Healed:0}";

        void BeginWave(int index)
        {
            Debug.Log($"[1인 테스트] 웨이브 {index + 1} 시작 ({Time.timeSinceLevelLoad:0.0}초). " + Record());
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
                Spawn(NormalSpawnPoint(), ranged ? "ranged" : "melee", false);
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
                    Spawn(corner + Flat(Random.insideUnitSphere) * 3f, Random.value < 0.5f ? "ranged" : "melee", true);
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
            Debug.Log("[1인 테스트] 성공: " + _map.GimmickKind + " 해결. " + Record());
        }

        void Spawn(Vector3 position, string kind, bool pressure)
        {
            position.y = _floorY;
            var go = MonsterArrival.Model(kind == "melee" ? _meleePrefab : _rangedPrefab, position, Quaternion.LookRotation(Flat(_player.position - position) + Vector3.forward * 0.001f),
                null, _shadows, kind != "melee", out var arrival).gameObject;
            go.name = "Solo_" + kind + (pressure ? "_Pressure" : "");
            var monster = go.AddComponent<SoloMonster>();
            monster.Init(_player, kind, pressure, arrival);
            if (_combat) monster.Fight(_combat, _monsterData.Find(kind), _monsterData.common);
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
            var flash = _camera ? _camera.FlashShare(Time.unscaledTime) : 0f;
            GUI.backgroundColor = Color.Lerp(Color.white, new Color(1f, 0.3f, 0.2f), flash); // 50킬 HUD 색 전환
            // 왼쪽, HUD 위쪽 HP 아래 ~ 아래쪽 무기 위 (화면 높이 20%~75%). 오른쪽 위 킬 물결·아래 무기와 겹치지 않음
            var area = PanelRect = new Rect(10f, Screen.height * 0.2f, 320f, _folded ? 30f : Screen.height * 0.55f);
            GUILayout.BeginArea(area, GUI.skin.box);
            GUI.backgroundColor = Color.white;
            GUILayout.BeginHorizontal();
            GUILayout.Label(flash > 0f ? $"<color=#FF4D33>1인 테스트 ({_map.mapId}) · 50킬!</color>" : $"1인 테스트 ({_map.mapId})");
            if (GUILayout.Button(_folded ? "펼치기" : "접기", GUILayout.Width(60f))) _folded = !_folded;
            GUILayout.EndHorizontal();
            if (_folded)
            {
                GUILayout.EndArea();
                return;
            }
            _scroll = GUILayout.BeginScrollView(_scroll);
            GUILayout.BeginHorizontal();
            string[] previews = { "처치", "피격", "50킬", "사망", "복귀" };
            for (int i = 0; i < previews.Length; i++)
                if (GUILayout.Button(previews[i])) PreviewCamera(i);
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            string[] more = { "쓰러짐", "궁극기", "누적 +50", "광폭화 100% 사망" };
            for (int i = 0; i < more.Length; i++)
                if (GUILayout.Button(more[i])) PreviewCamera(previews.Length + i);
            GUILayout.EndHorizontal();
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
            // HUD 에 없는 시험 기록만 (HP·탄·궁극기·처치는 HUD). HUD 가 없으면 SoloPlayer 가 전부 그림
            if (_combat && _hud)
                GUILayout.Label($"스태미나 {_combat.Stamina:0}  준 피해 {_combat.DamageDealt:0}  받은 피해 {_combat.DamageTaken:0}({_combat.HitsTaken}회)\n가드 {_combat.Guarded}  회복 {_combat.Healed:0}");
            GUILayout.Space(4f);
            GUILayout.Label($"Space: {KillRange}m 안 가장 가까운 몬스터 처치\nE: 문 기믹 (목표 단계)");
            if (_combat)
            {
                GUILayout.Label("왼쪽 클릭 공격, R 재장전, 왼쪽 Shift 대시, Q 궁극기");
                // 1-1 맵에는 레이저 몬스터가 없어 따로 불러 확인
                if (_monsterData.Find("laser") != null && GUILayout.Button("레이저 몬스터 1마리 부르기"))
                {
                    _floorY = _player.GetComponent<Collider>().bounds.min.y;
                    Spawn(NormalSpawnPoint(), "laser", true);
                }
            }
            if (GUILayout.Button("현재 웨이브 건너뛰기")) SkipWave();
            if (GUILayout.Button("생존 몬스터 전부 처치")) foreach (var m in alive) m.Kill();
            if (GUILayout.Button("처음부터 다시")) SceneManager.LoadScene(gameObject.scene.name);
            GUILayout.EndScrollView();
            GUILayout.EndArea();
        }
    }

    /// <summary>1인 테스트용 몬스터: 등장 연출 뒤 플레이어를 쫓습니다. 수치 JSON 이 있으면(Fight) 그 값으로 싸우고, 없으면 공격 동작만 합니다.</summary>
    sealed class SoloMonster : MonoBehaviour
    {
        // 멈춤 거리는 몸 길이 절반 + 여유
        const float BodyRadius = 1f, BodyHeight = 2f; // 미터
        // 서로 겹치지 않게 떼어 놓을 때 쓰는 몸통: 길이 4.6m, 폭 3m 모델을 앞뒤로 긴 캡슐로 봄 (다리 끝은 조금 겹칠 수 있음)
        const float SpaceRadius = 1.3f, SpaceHalfLength = 1f;
        // 원거리 모델(Monster02 3배)은 길이 약 3m, 폭 약 1.8m
        const float RangedRadius = 0.9f, RangedHalfLength = 0.6f;
        // 재생 속도 1일 때 Run 클립의 이동 속도(Unity_KR.txt 값 × 프리팹 배율). 실제 속도에 맞춰 재생 속도를 바꿈
        const float MeleeStride = 0.66f * 4.5f, RangedStride = 1.05f * 3f;
        const float SeparateSpeed = 6f;
        const float ChaseSpeed = 3f, MeleeStop = 2.8f, RangedStop = 8f, EmergeSeconds = 1f, AttackEvery = 1.5f;
        // 모델이 커서(길이 4.6m) JSON 의 근거리 거리를 중심에서 재면 플레이어가 몸 안에 들어감 → 몸 앞쪽에서 잼
        const float BodyFront = 1.4f;
        const float BiteSeconds = 0.45f; // Attack 클립에서 입이 가장 앞에 나오는 시점. 판정(발사) 순간에 맞춤
        static readonly int SpeedId = Animator.StringToHash("Speed");

        /// <summary>궁극기 동안 몬스터와 몬스터 탄에만 걸리는 시간 배율.</summary>
        internal static float TimeScale = 1f;

        internal bool Ranged { get; private set; }
        internal bool Pressure { get; private set; }
        internal bool Dead { get; private set; }
        internal float Hp { get; private set; }
        internal bool Invulnerable => _data != null && _common.invulnerableDuringEmergence && _clock < _common.spawnWarningSeconds + EmergeSeconds;
        internal float Radius => Ranged ? RangedRadius : SpaceRadius;
        float HalfLength => Ranged ? RangedHalfLength : SpaceHalfLength;
        internal (Vector3, Vector3) Body => (transform.position - transform.forward * HalfLength, transform.position + transform.forward * HalfLength);

        Transform _target;
        Animator _animator;
        CharacterController _body;
        float _born, _nextAttack, _fallSpeed;
        // 전투 (Fight 를 부른 뒤에만). 시계는 TimeScale 을 곱해 쌓음
        SoloPlayer _player;
        MonsterBalance.Monster _data;
        MonsterBalance.Common _common;
        BattleLine _line;
        float _clock, _attackAt = -1f, _readyAt, _lineUntil;
        bool _bit, _struck, _warned;
        Transform _mouth;
        float _hitShownAt = -1f;

        MonsterArrival _arrival;

        internal void Init(Transform target, string kind, bool pressure, MonsterArrival arrival)
        {
            _arrival = arrival;
            _target = target;
            var ranged = kind != "melee";
            Ranged = ranged;
            Pressure = pressure;
            _animator = GetComponentInChildren<Animator>();
            _born = Time.time;
            var mouth = ranged ? "Neck4" : "Maw";
            _mouth = System.Array.Find(GetComponentsInChildren<Transform>(), t => t.name == mouth);
            // 맵 콜라이더에만 막힘. Character 레이어끼리는 충돌이 꺼져 있고, 몬스터끼리는 Separate 로 떼어 놓음
            gameObject.layer = LayerMask.NameToLayer("Character");
            var scale = transform.lossyScale.y;
            _body = gameObject.AddComponent<CharacterController>();
            _body.radius = BodyRadius / scale;
            _body.height = BodyHeight / scale;
            _body.center = Vector3.up * (BodyHeight * 0.5f / scale);
            _body.skinWidth = 0.05f / scale;
            if (kind != "laser") return;
            var block = new MaterialPropertyBlock();
            block.SetColor("_BaseColor", new Color(1.5f, 0.5f, 0.45f)); // 임시: 원거리 모델을 붉게
            foreach (var r in GetComponentsInChildren<Renderer>()) r.SetPropertyBlock(block);
        }

        /// <summary>수치 JSON 으로 싸웁니다. 스폰 경고 동안은 바닥 원만 보이고, 그 뒤 등장합니다.</summary>
        internal void Fight(SoloPlayer player, MonsterBalance.Monster data, MonsterBalance.Common common)
        {
            _player = player;
            _data = data;
            _common = common;
            Hp = data.maxHp;
            _line = new BattleLine(transform);
            _readyAt = common.spawnWarningSeconds + EmergeSeconds + common.postEmergenceAttackDelaySeconds
                + Random.Range(data.attack.initialDelayMinSeconds, data.attack.initialDelayMaxSeconds);
            SetVisible(false);
            _line.Sector(transform.position + Vector3.up * 0.05f, Vector3.forward, Radius, 360f, new Color(1f, 0.3f, 0.2f));
        }

        void SetVisible(bool visible)
        {
            _warned = visible;
            _animator.enabled = visible; // 켜지는 순간 Spawn 동작이 처음부터 나옴
            foreach (var r in GetComponentsInChildren<Renderer>())
                if (!(r is LineRenderer)) r.enabled = visible;
        }

        void Update()
        {
            if (Dead || _target == null) return;
            if (_data != null)
            {
                UpdateFight();
                return;
            }
            var speed = 0f;
            var step = Vector3.zero;
            _arrival.Advance(Time.deltaTime);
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

        void UpdateFight()
        {
            var dt = Time.deltaTime * TimeScale;
            _clock += dt;
            _animator.speed = TimeScale;
            if (_clock < _common.spawnWarningSeconds)
            {
                _arrival.Warn(dt);
                return;
            }
            _arrival.Advance(dt);
            if (!_warned)
            {
                SetVisible(true);
                _line.Hide();
            }
            if (_clock >= _lineUntil && _attackAt < 0f) _line.Hide();

            var speed = 0f;
            var step = Vector3.zero;
            if (_clock >= _common.spawnWarningSeconds + EmergeSeconds && !_player.Downed)
            {
                var to = BattleMath.Flat(_target.position - transform.position);
                var distance = to.magnitude;
                var attack = _data.attack;
                var start = _data.attackStartRangeUnits + (Ranged ? 0f : BodyFront);
                if (_attackAt >= 0f) UpdateAttack(to);
                else
                {
                    if (distance > 0.01f) transform.rotation = Quaternion.LookRotation(to);
                    var sees = !_data.requiresLineOfSight || distance < 0.01f
                        || BattleMath.ClearDistance(SoloPlayer.Chest(transform), to / distance, distance) >= distance;
                    if (distance <= start + 0.02f && sees) // 아주 짧은 이동은 CharacterController 가 무시해 경계에 걸려 멈출 수 있음
                    {
                        if (_clock >= _readyAt) BeginAttack(attack);
                    }
                    else if (distance > 0.01f)
                    {
                        speed = _data.moveSpeedUnitsPerSecond;
                        // 사거리 안인데 가려져 있으면 보일 때까지 다가감
                        step = to / distance * Mathf.Min(speed * dt, sees ? distance - start : distance);
                    }
                }
            }
            else if (_player.Downed)
            {
                _attackAt = -1f;
                _line.Hide();
            }
            Vector3 before = transform.position;
            _fallSpeed = _body.isGrounded ? -2f : _fallSpeed + Physics.gravity.y * Time.deltaTime;
            step.y = _fallSpeed * Time.deltaTime;
            _body.Move(step);
            float actualSpeed = Time.deltaTime > 0f && speed > 0f
                ? BattleMath.Flat(transform.position - before).magnitude / Time.deltaTime : 0f;
            _animator.SetFloat(SpeedId, actualSpeed);
            if (actualSpeed > 0.05f) _animator.speed = actualSpeed / (Ranged ? RangedStride : MeleeStride);
        }

        void BeginAttack(MonsterBalance.Attack attack)
        {
            _attackAt = _clock;
            _readyAt = _clock + attack.CycleSeconds;
            _bit = _struck = false;
        }

        void UpdateAttack(Vector3 to)
        {
            var attack = _data.attack;
            var elapsed = _clock - _attackAt;
            if (elapsed < attack.TurnSeconds && to.sqrMagnitude > 0.0001f) transform.rotation = Quaternion.LookRotation(to);
            if (!_bit && elapsed >= attack.WindupSeconds - BiteSeconds)
            {
                _bit = true;
                _animator.SetTrigger("Attack");
            }
            var chest = SoloPlayer.Chest(transform);
            var mouth = chest + transform.forward * BodyFront;
            var aiming = elapsed < attack.WindupSeconds;
            var color = elapsed < attack.TurnSeconds ? new Color(1f, 0.8f, 0.2f) : new Color(1f, 0.2f, 0.1f); // 노랑: 조준 중, 빨강: 방향 고정
            switch (attack.kind)
            {
                case "sector":
                    var radius = attack.radiusUnits + BodyFront;
                    if (elapsed <= attack.WindupSeconds + attack.activeSeconds) _line.Sector(chest, transform.forward, radius, attack.arcDegrees, color);
                    else _line.Hide();
                    // 판정 구간 동안 플레이어당 한 번. 프레임이 길어 구간을 넘어가도 첫 프레임은 판정함
                    if (aiming || _struck) break;
                    if (BattleMath.InSector(transform.position, transform.forward, radius, attack.arcDegrees, _target.position, _target.position, SoloPlayer.BodyRadius))
                    {
                        _struck = true;
                        _player.Hit(attack.damagePerHit);
                    }
                    else if (elapsed > attack.WindupSeconds + attack.activeSeconds) _struck = true;
                    break;
                case "projectileFan":
                    if (aiming || _struck) break;
                    _struck = true;
                    BattleFx.Spark(Mouth, transform.forward, 0.9f);
                    foreach (var angle in attack.projectileAnglesDegrees)
                        _player.AddMonsterShot(mouth, Quaternion.AngleAxis(angle, Vector3.up) * transform.forward, attack);
                    break;
                case "instantBeam":
                    if (_struck) break;
                    var length = attack.blockedByCover ? BattleMath.ClearDistance(mouth, transform.forward, attack.rangeUnits) : attack.rangeUnits;
                    var end = mouth + transform.forward * length;
                    _line.Segment(mouth, end, aiming ? 0.05f : attack.fullWidthUnits, color);
                    if (aiming) break;
                    _struck = true;
                    _lineUntil = _clock + attack.afterimageSeconds;
                    BattleFx.Burst(Mouth, transform.forward, 0.7f);
                    BattleFx.Spark(end, -transform.forward, 0.9f);
                    if (BattleMath.SegmentDistance(mouth, end, _target.position, _target.position) <= attack.fullWidthUnits * 0.5f + SoloPlayer.BodyRadius)
                        _player.Hit(attack.damagePerHit);
                    break;
            }
            if (_struck && attack.kind == "instantBeam" && _clock >= _lineUntil) _line.Hide();
            if (elapsed >= attack.WindupSeconds + attack.activeSeconds + attack.recoverySeconds) _attackAt = -1f;
        }

        Vector3 Mouth => _mouth ? _mouth.position + transform.forward * 0.3f : SoloPlayer.Chest(transform);

        /// <summary>from 쪽 몸통 겉면에 맞은 이펙트. 산탄처럼 한꺼번에 맞으면 한 번만.</summary>
        internal void ShowHit(Vector3 from)
        {
            if (Time.time - _hitShownAt < 0.05f) return;
            _hitShownAt = Time.time;
            var side = BattleMath.Flat(from - transform.position).normalized;
            BattleFx.Spark(SoloPlayer.Chest(transform) + side * Radius, side, 0.7f, 1f);
            CombatFx.Blood(transform.position + side * Radius, 1.4f, false, 4f);
        }

        /// <summary>피해를 주고, 이번에 죽었으면 true.</summary>
        internal bool Hurt(float amount)
        {
            if (Dead || Invulnerable) return false;
            if (amount > 0f) HitFlash.Play(gameObject);
            Hp -= amount;
            if (Hp > 0f)
            {
                _animator.SetTrigger("Hit");
                return false;
            }
            Kill();
            return true;
        }

        /// <summary>두 몸통이 겹치면 player에게서 먼 쪽이 비켜섭니다. 가까운 쪽까지 밀면 뒤에서 오는 몬스터가 앞줄을 플레이어 쪽으로 밀어 넣습니다.</summary>
        internal static void Separate(SoloMonster a, SoloMonster b, Vector3 player)
        {
            if (a.Dead || b.Dead) return;
            var push = Overlap(a.transform.position, a.transform.forward, b.transform.position, b.transform.forward, a.Radius, a.HalfLength, b.Radius, b.HalfLength);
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
        internal static Vector3 Overlap(Vector3 a, Vector3 aForward, Vector3 b, Vector3 bForward,
            float aRadius = SpaceRadius, float aHalf = SpaceHalfLength, float bRadius = SpaceRadius, float bHalf = SpaceHalfLength) =>
            BattleMath.Overlap(a, aForward, aRadius, aHalf, b, bForward, bRadius, bHalf);

        void OnTriggerEnter(Collider other)
        {
            if (!other.TryGetComponent(out DeadZone _)) return;
            Debug.LogWarning($"[1인 테스트] {name} 이 맵 밖으로 떨어져 제거합니다: {transform.position}");
            Destroy(gameObject);
        }

        internal void Kill()
        {
            if (Dead) return;
            _arrival.Stop();
            Dead = true;
            _line?.Hide();
            BattleFx.Burst(SoloPlayer.Chest(transform), transform.forward, 0.9f, 3f);
            CombatFx.Blood(transform.position, 3.2f, true, 8f);
            if (!_animator.enabled) SetVisible(true); // 스폰 경고 중에 처치(Space·패널)
            _animator.speed = 1f;
            _animator.SetFloat(SpeedId, 0f);
            _animator.SetInteger("DeathIndex", Random.Range(0, 2));
            _animator.SetTrigger("Die");
            Destroy(gameObject, 2.5f);
        }
    }
}
#endif
