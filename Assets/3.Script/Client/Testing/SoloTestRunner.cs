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
    /// 플레이어가 아레나에 들어옴 → startDelaySeconds → 일반 웨이브(총수·간격·동시 수·원거리 상한) → 이후는 맵에 따라 다름:
    /// stage_01_01 은 마지막 일반 웨이브 정리 시 문이 자동으로 열리고(AutoOpens, Success), 1-2 아레나에 들어가면 한 번만 1-2(_room = 2) 로 넘어가
    /// Resources/Balance/stage_01_02.json(StageMapJson) 웨이브를 앵커(MonsterSpawn_*)에서 스폰, 다 정리하면 S1_1_2_ExitGate 기믹 + Door_ExitGate 콜라이더를 엶 (ServerBattle 과 같은 흐름).
    /// 1-2 를 다 깨고 다리 끝 승강기에 타면 한 번만 내려가(LiftRide) 2스테이지(StageTwo)에 도착하고, 2-1 → 2-2 → 2-3 웨이브를 이어 합니다 (_room = 3, 4, 5. ServerBattle 과 같은 흐름).
    /// 그 밖의 맵은 목표 타이머 + 압박 스폰 → 문 기믹(E) 해결 시 성공, 시간 초과 시 실패.
    /// 플레이어·몬스터 수치 JSON 도 등록돼 있으면 그 값으로 전투합니다(SoloPlayer, SoloMonster). 없으면 전투 없이 Space 로 처치합니다.
    /// shortcut: 1-1 스폰 앵커가 JSON 에 없어 아레나 바닥 위 임의 위치.
    /// 서버 판정이 생기면 이 실행기는 지웁니다.
    /// </summary>
    public sealed class SoloTestRunner : MonoBehaviour
    {
        const string MeleePrefabPath = "Assets/2.Model/Prefabs/Monster_3/Monster_Melee.prefab";
        const string RangedPrefabPath = "Assets/2.Model/Prefabs/Monster_2/Monster_Ranged.prefab";
        const string TrialGroup = "GW_Stage1_1_1_Monsters_Trial";
        const string ArenaDeck = "GW_S1_01_Arena_Deck";
        const string ConnectorDoor = "Door_ConnectorGate"; // 1-1→1-2 통로 콜라이더 (ServerStage 와 같은 물체)
        // 1-2 (ServerStage 와 같은 물체 이름)
        const string SecondArea = "GW_Stage1_1_2", SecondDeck = "GW_S1_1_2_ArenaDeck", AnchorPrefix = "MonsterSpawn_";
        const string ExitDoor = "Door_ExitGate", ExitGimmick = "S1_1_2_ExitGate", LiftFloor = "Floor_Lift";
        const float AnchorSpread = 2f; // 스폰 앵커 둘레 반지름 (ServerBattle 과 같음)
        const float KillRange = 6f, InteractRange = 4f; // 몬스터 길이 4.5m 라 붙어 있어도 중심까지 3m 가까이 됨

        enum Phase { WaitingForPlayer, StartDelay, Waves, Objective, Success, Failure }

        /// <summary>남은 스폰 한 줄 (ServerBattle.WaveEntry 와 같음). Anchor 가 null 이면 아레나 안 아무 곳.</summary>
        internal sealed class WaveEntry
        {
            public string Kind, Anchor;
            public int Left;
        }

        MapDesignJson _map;
        StageMapJson _next; // 1-2 방 데이터, 없으면 1-1 에서 끝
        StageMapJson[] _rooms = new StageMapJson[0]; // 2스테이지의 방 (방 번호 3부터)
        List<(string name, Vector3 at)> _hallAnchors;
        float _noSpotSince = -1f; // 포획형이 나올 자리를 못 찾기 시작한 시각 (음수 = 아님)
        int _room = 1;      // 1 = 1-1(또는 등록 맵), 2 = 1-2, 3 = 2-1, 4 = 2-2, 5 = 2-3
        static bool _descending; // 승강기로 2스테이지에 가는 중. 그 씬이 열릴 때 한 번만 이어받음
        static int _rodeKills; // 그때까지의 처치 수
        Stage.LiftRide _ride;
        Collider _lift;
        Bounds _secondArena;
        readonly Dictionary<string, Vector3> _anchors = new Dictionary<string, Vector3>();
        readonly List<WaveEntry> _left = new List<WaveEntry>();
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
        int _wave;
        string _note = "";
        const float SlowScale = 0.65f; // 50킬 감속 (기획서 v01). 1인 테스트만: 네트워크 전투는 시간을 바꾸지 않음
        CombatCamera _camera;
        BattleHud _hud;
        List<Renderer> _nextArea;
        Transform[] _all;
        uint _tick, _hitsSeen, _attacksSeen;
        int _previewKills;
        float _previewRage; // 1인 판정에는 광폭화가 없어 단계 연출만 패널에서 확인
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
            var arriving = _descending && Stage.StageTwo.Is(scene);
            _descending = false;
            if (scene.name != Stage1ArenaPreview.SceneName && !arriving || FindAnyObjectByType<SoloTestRunner>() is { } old && old.gameObject.scene == scene) return;
            var path = MapDesignJson.RegisteredPath;
            var map = File.Exists(path) ? MapDesignJson.Parse(File.ReadAllText(path), out var error) : null;
            if (map == null)
            {
                Debug.LogError("[1인 테스트] 등록된 JSON 을 읽지 못했습니다. N3 > 로컬 1인 테스트 창에서 다시 등록하세요.");
                return;
            }
            if (arriving) Stage.StageTwo.Install(scene);
            var runner = new GameObject("N3 Solo Test").AddComponent<SoloTestRunner>();
            runner._map = map;
            if (arriving)
            {
                runner._room = StageTwoLayout.Room;
                runner._rooms = StageMapJson.LoadStageTwo();
                runner._previewKills = _rodeKills; // LAN 처럼 처치가 이어서 쌓임
            }
            else runner._next = NextRoom(map);
            runner._playerData = File.Exists(BalanceJson.PlayerPath)
                ? Load(BalanceJson.PlayerPath, BalanceJson.ParsePlayer) : BalanceJson.LoadPlayer();
            runner._monsterData = File.Exists(BalanceJson.MonsterPath)
                ? Load(BalanceJson.MonsterPath, BalanceJson.ParseMonsters) : BalanceJson.LoadMonsters();
        }

        /// <summary>1-1 다음 방(1-2) 데이터. BattleRoom 과 같은 조건(stage_01_01 → stage_01_02). 없거나 틀리면 null (1-1 성공에서 끝).</summary>
        internal static StageMapJson NextRoom(MapDesignJson map)
        {
            if (!AutoOpens(map)) return null;
            try
            {
                return StageMapJson.Load("stage_01_02");
            }
            catch (System.InvalidOperationException e)
            {
                Debug.LogError("[1인 테스트] " + e.Message + " → 1-2 없이 1-1 까지만 진행");
                return null;
            }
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
        RageAura _aura;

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
                _hud = BattleHud.Create(transform); // 전투 HUD 그대로 (킬 숫자·물결·50킬 색)
                if (_room >= StageTwoLayout.Room) _hud.ResetKills();
                _combat.HudShown = _hud;
                _aura = RageAura.Create(_player, _playerData.rage);
            }
            if (_room >= StageTwoLayout.Room) // 2스테이지: Stage1 의 문·앵커가 없음
            {
                _hallAnchors = StageTwoLayout.FindAnchors(gameObject.scene);
                _arena = StageTwoLayout.RoomArena(_room);
                _floorY = _arena.center.y;
                _phase = _rooms.Length > 0 ? Phase.WaitingForPlayer : Phase.Success;
                Debug.Log($"[1인 테스트] 2스테이지 도착: 방 {_rooms.Length}개");
                return;
            }
            var all = _all = StageDressing.Walk(gameObject.scene); // 씬은 한 번만 훑음
            _nextArea = StageDressing.Hide(StageDressing.NextAreaRoots(all)); // 1-1 동안 1-2 모습만 숨김, 문이 열리면 되돌림
            StageDressing.Haze(all);

            var trial = all.FirstOrDefault(t => t.name == TrialGroup);
            if (trial) trial.gameObject.SetActive(false); // 씬에 세워 둔 시범 몬스터는 테스트 중 숨김
            if (!TryDeck(all, ArenaDeck, out _arena)) _arena = new Bounds(Vector3.zero, new Vector3(30f, 2f, 30f));
            if (_next != null && !TryDeck(all, SecondDeck, out _secondArena))
            {
                Debug.LogError($"[1인 테스트] 1-2 바닥 '{SecondDeck}' 이 없어 1-2 없이 1-1 까지만 진행");
                _next = null;
            }
            var second = all.FirstOrDefault(t => t && t.name == SecondArea);
            if (_next != null && second)
                foreach (var anchor in second.GetComponentsInChildren<Transform>(true).Where(t => t.name.StartsWith(AnchorPrefix, System.StringComparison.Ordinal)))
                    _anchors[anchor.name] = anchor.position;
            if (_next != null)
                foreach (var missing in _next.map.waves.SelectMany(w => w.monsters).Select(s => s.anchorName).Distinct().Where(a => !_anchors.ContainsKey(a)))
                    Debug.LogWarning($"[1인 테스트] 1-2 스폰 앵커 '{missing}' 이 {SecondArea} 아래에 없어 1-2 아레나 임의 위치에 스폰합니다.");

            var lift = all.FirstOrDefault(t => t && t.name == LiftFloor);
            _lift = lift ? lift.GetComponent<Collider>() : null;

            // 1-2 출구 기믹은 1-2 를 깰 때만 (1-1 문 기믹으로 잘못 잡지 않음)
            _gimmick = Gimmick.All.FirstOrDefault(g => g.Kind == _map.GimmickKind && g.Id != ExitGimmick);
            if (_gimmick) _gimmick.Apply(GimmickState.Locked);
            _phase = Phase.WaitingForPlayer;
            Debug.Log($"[1인 테스트] {_map.mapId} 시작 대기: 아레나에 들어가면 {_map.startDelaySeconds}초 뒤 웨이브 시작"
                + (_next != null ? $". 1-1 정리 뒤 1-2({_next.map.mapId}, 웨이브 {_next.map.waves.Length}개)로 이어짐" : ""));
        }

        // 바닥 메시들의 범위 (모습을 숨긴 forceRenderingOff 렌더러도 bounds 는 그대로)
        static bool TryDeck(Transform[] all, string name, out Bounds bounds)
        {
            var deck = all.FirstOrDefault(t => t && t.name == name && t.gameObject.activeInHierarchy);
            var renderers = deck ? deck.GetComponentsInChildren<Renderer>() : new Renderer[0];
            bounds = renderers.Length > 0 ? renderers[0].bounds : default;
            foreach (var r in renderers) bounds.Encapsulate(r.bounds);
            return renderers.Length > 0;
        }

        void Update()
        {
            _monsters.RemoveAll(m => m == null);
            var keyboard = Keyboard.current;
            // 쓰러진 동안(실제·미리보기) Space·E 도 막음. 패널 버튼(복귀·처음부터 다시)은 그대로
            var act = !_previewDowned && (!_combat || _combat.CanAct) && _mover.StageReady;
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
                case Phase.Success:
                    // 1-1 성공 뒤 1-2 바닥에 실제로 들어가야 한 번만 넘어감 (_room 이 2 가 되면 다시 안 옴)
                    if (_room == 1 && _next != null && Inside(_secondArena, _player.position)) EnterSecondRoom();
                    if (_room == 2) Descend();
                    if (_room >= StageTwoLayout.Room && HasNextHall && Inside(StageTwoLayout.RoomArena(_room + 1), _player.position)) EnterNextHall();
                    break;
            }
            if (_phase == Phase.Success) CombatFx.ShowNextArea(_nextArea);
            FeedCamera();
            SlowMotion();
        }

        // 1-2 를 깬 뒤 승강기에 타면 한 번만 출발하고, 다 내려가면 2스테이지를 한 번만 부름
        void Descend()
        {
            if (_ride)
            {
                if (!_ride.Done || _descending) return;
                _descending = true;
                _rodeKills = (_combat ? _combat.Kills : 0) + _previewKills;
                UnityEditor.SceneManagement.EditorSceneManager.LoadSceneAsyncInPlayMode(Stage.StageTwo.ScenePath, new LoadSceneParameters(LoadSceneMode.Single));
                return;
            }
            if (!_lift || _combat && _combat.Downed || !_lift.bounds.Contains(new Vector3(_player.position.x, _lift.bounds.center.y, _player.position.z))) return;
            _ride = Stage.LiftRide.Begin(gameObject.scene, _mover.ViewCamera.GetComponentInParent<UnityEngine.Animations.PositionConstraint>(), _player);
            if (!_ride) return;
            _mover.Riding = true;
            if (_combat) _combat.Held = true;
            _note = "2스테이지로 내려가는 중";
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
                if (_combat.Attacks != _attacksSeen) _camera.Kick(_combat.Weapon, _player.forward, Time.unscaledTime);
                _attacksSeen = _combat.Attacks;
                if (_combat.HitsLanded != _hitsSeen) _camera.Strike(-_player.forward, Time.unscaledTime);
                _hitsSeen = _combat.HitsLanded;
            }
            // 1인 HP 0 = 전원 쓰러짐 실패와 같아 10_Down. 사망(10_Death)은 미리보기 사유가 있을 때만
            me.Rage = _previewRage;
            if (_combat && _combat.Hold != null)
            {
                me.BoundSecondsLeft = Mathf.Max(0.01f, _combat.Hold.SecondsLeft(Time.time, true));
                me.EscapePresses = (byte)_combat.Hold.Presses;
            }
            if (_previewDeath == CharacterMotion.RageDeathReason) me.Rage = _playerData != null ? _playerData.rage.maxGauge : 100f;
            var state = new LanSnapshot
            {
                Tick = ++_tick, Players = new[] { me }, TeamKills = me.Kills + (uint)_previewKills,
                Phase = _phase == Phase.Failure || _previewFailed ? LanPhase.Failed
                    : _phase == Phase.Success ? _ride ? LanPhase.Complete : LanPhase.Cleared
                    : _phase == Phase.Objective ? LanPhase.Objective
                    : _phase == Phase.Waves ? LanPhase.Waves
                    : _phase == Phase.StartDelay ? LanPhase.StartDelay : LanPhase.Waiting, // 콤보가 방 사이를 알아야 함
                FailReason = _previewDeath,
                UltimateSecondsLeft = _combat ? _combat.UltimateLeft : 0f, UltimatePoints = _combat ? _combat.UltimatePoints : 0f,
            };
            if (_aura) _aura.Show(me.Downed ? 0f : me.Rage);
            if (_mover) _mover.Pose = CharacterMotion.PoseOf(me.Downed, me.ReviveSecondsLeft, state.Phase == LanPhase.Failed, state.FailReason);
            _camera.Read(state, 1, Time.unscaledTime);
            if (!_hud) return;
            state.Tick = (uint)(Time.timeSinceLevelLoad * BattleNetwork.SimulationHz); // HUD 경과 시간
            _hud.Show(state, 1, _playerData, Time.time, !_combat || !_combat.CanDash);
            if (_combat) _hud.ShowReload(_combat.ReloadTimer, Time.time);
            _hud.ShowEscape(me.EscapePresses, me.Bound ? GrabHold.Needed(true) : 0, _combat ? _combat.NextEscape : "");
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
        /// 연출 미리보기 (패널 버튼·MCP). 0 처치, 1 피격(화면 피), 2 50킬(감속), 3 사망(쓰러짐 안내·실패 확대), 4 복귀 — 실제 처치 수·HP 와 무관합니다.
        /// 5 쓰러짐(나만: 확대·안내), 6 궁극기 흑백, 7 누적 처치 +50 (킬 숫자·물결 단계·50킬 줌·감속을 실제 경로로),
        /// 8 광폭화 100% 사망 (HUD 게이지 maxGauge, 10_Death. 1인 판정에는 광폭화가 없어 미리보기만). 3 사망은 10_Death, 5 는 10_Down. 4 복귀가 3·5·7·8 을 되돌립니다.
        /// </summary>
        internal void PreviewCamera(int index)
        {
            if (!_camera) return;
            if (index <= 2)
            {
                _camera.Preview(index, Time.unscaledTime);
                if (index == 1 && _player) BattleFx.CreatureHit(SoloPlayer.Chest(_player), _player.forward, 0.5f); // 피격 미리보기: 실제 피격과 같은 피
            }
            else if (index == 3 || index == 5 || index == 8) // 5 쓰러짐(10_Down), 3 사망(소생 시간 초과, 10_Death), 8 광폭화 100% 사망(10_Death)
            {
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
                _previewRage = 0f;
                StopSlowMotion();
                if (_hud) _hud.ResetKills();
                _camera.Restart(); // 흔들림·50킬 줌 해제, 다음 스냅샷부터 다시 기준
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

        string Record() => _combat == null ? "" : $"{RoomId} 웨이브 {_wave + 1}, 처치 {_combat.Kills}, 준 피해 {_combat.DamageDealt:0}, 받은 피해 {_combat.DamageTaken:0}({_combat.HitsTaken}회), 가드 {_combat.Guarded}, 회복 {_combat.Healed:0}";

        /// <summary>1-1 이 아닌 방의 데이터 (ServerBattle.RoomJson 과 같음).</summary>
        StageMapJson RoomJson => _room == 2 ? _next : _room - StageTwoLayout.Room < _rooms.Length ? _rooms[_room - StageTwoLayout.Room] : null;
        bool HasNextHall => _room - StageTwoLayout.Room + 1 < _rooms.Length;
        string RoomId => _room == 1 ? _map.mapId : RoomJson?.map.mapId ?? "2스테이지";
        int WaveCount => _room == 1 ? _map.spawnPolicy.waves.Length : RoomJson.map.waves.Length;
        // shortcut: 1-2 부터의 방 JSON 에 스폰 간격·동시 수가 없어 1-1 의 같은 번호 웨이브 값(없으면 마지막)을 씀 (ServerBattle.Pace 와 같음), 값이 오면 그 값
        MapDesignJson.Wave Pace => _map.spawnPolicy.waves[Mathf.Min(_wave, _map.spawnPolicy.waves.Length - 1)];
        int Remaining(string kind) => _left.Where(e => e.Kind == kind).Sum(e => e.Left);

        /// <summary>웨이브 index 의 스폰 목록. 1-1(room 1)은 총수를 원거리 비율로 나눔, 1-2 부터(room 2~)는 방 JSON(next)의 종류·수·앵커 그대로 (ServerBattle.BeginWave 와 같음).</summary>
        internal static List<WaveEntry> WaveEntries(MapDesignJson map, StageMapJson next, int room, int index)
        {
            var entries = new List<WaveEntry>();
            if (room >= 2)
            {
                foreach (var spawn in next.map.waves[index].monsters)
                    entries.Add(new WaveEntry { Kind = spawn.monsterType, Left = spawn.spawnCount, Anchor = spawn.anchorName });
                return entries;
            }
            var wave = map.spawnPolicy.waves[index];
            var ranged = Mathf.RoundToInt(wave.totalCount * map.RangedShare);
            entries.Add(new WaveEntry { Kind = "melee", Left = wave.totalCount - ranged });
            entries.Add(new WaveEntry { Kind = "ranged", Left = ranged });
            return entries;
        }

        void BeginWave(int index)
        {
            Debug.Log($"[1인 테스트] {RoomId} 웨이브 {index + 1}/{WaveCount} 시작 ({Time.timeSinceLevelLoad:0.0}초). " + Record());
            _wave = index;
            _left.Clear();
            _left.AddRange(WaveEntries(_map, RoomJson, _room, index));
            _spawnClock = 0f;
            _noSpotSince = -1f;
            _timer = 0f;
            _phase = Phase.Waves;
        }

        void UpdateWave(float dt)
        {
            var wave = Pace;
            var normals = _monsters.Where(m => !m.Dead && !m.Pressure).ToList();
            if (_left.Exists(e => e.Left > 0))
            {
                // 막혀 있는 동안은 시계가 0 에 머물러, 자리가 나면 바로 하나 스폰 후 간격을 다시 셈 (onCapacityReleased)
                _spawnClock = Mathf.Max(0f, _spawnClock - dt);
                if (_spawnClock > 0f || normals.Count >= wave.maxConcurrentMonsters) return;
                // 원거리 상한은 원거리만 (레이저는 데이터에 상한 없음, ServerBattle 과 같음)
                var rangedAlive = normals.Count(m => m.Kind == "ranged");
                // 포획형은 한 번에 한 마리이고 나올 자리가 있을 때만 (ServerBattle 과 같음)
                var grabber = normals.Exists(m => m.Kind == "grabber") ? null : _left.Find(e => e.Left > 0 && e.Kind == "grabber");
                Vector3 spot = default;
                if (grabber != null && !SpotFor(grabber.Anchor, out spot)) grabber = null;
                var open = _left.FindAll(e => e.Left > 0 && (e.Kind != "ranged" || rangedAlive < wave.maxConcurrentRanged) && (e.Kind != "grabber" || grabber != null));
                if (open.Count == 0) return;
                // 남은 수에 비례해 고르되 상한에 걸린 종류는 뺌 (selectEntry: weighted_remaining_count_excluding_capped_types)
                var roll = Random.Range(0, open.Sum(e => e.Left));
                var pick = open[0];
                foreach (var entry in open)
                {
                    pick = entry;
                    if ((roll -= entry.Left) < 0) break;
                }
                pick.Left--;
                if (pick.Kind == "grabber") _noSpotSince = -1f;
                Spawn(pick.Kind == "grabber" ? spot : pick.Anchor == null ? NormalSpawnPoint() : AnchorPoint(pick.Anchor), pick.Kind, false);
                _spawnClock = wave.globalSpawnIntervalSeconds;
                return;
            }
            if (normals.Count > 0) return;
            if (_wave + 1 < WaveCount)
            {
                if ((_timer += dt) >= _map.interWaveDelaySeconds) BeginWave(_wave + 1);
                return;
            }
            if (_room >= StageTwoLayout.Room) FinishHall();
            else if (_room == 2) OpenExit();
            else if (AutoOpens(_map)) OpenDoor(_next != null ? "웨이브 정리: 1-1 문 자동 개방, 1-2 아레나에 들어가면 1-2 시작" : "웨이브 정리: 1-1 문 자동 개방, 1-2 로 이동 가능");
            else BeginObjective();
        }

        // 2스테이지 방을 다 깸: 다음 방으로 가는 문을 엶. 마지막이면 성공
        void FinishHall()
        {
            _phase = Phase.Success;
            if (HasNextHall) Stage.StageTwo.OpenExit(gameObject.scene, _room);
            _note = HasNextHall ? $"문이 열렸습니다. 다리를 건너 2-{_room - StageTwoLayout.Room + 2} 로 가세요" : "2스테이지 마지막 방까지 정리";
            Debug.Log($"[1인 테스트] 성공: {RoomId}. " + Record());
        }

        void EnterNextHall()
        {
            _room++;
            _arena = StageTwoLayout.RoomArena(_room);
            _wave = 0;
            _left.Clear();
            _phase = Phase.WaitingForPlayer;
            _note = "";
            Debug.Log($"[1인 테스트] {RoomId} 진입: 웨이브 {WaveCount}개. " + Record());
        }

        // 포획형이 나올 자리 (ServerBattle.SpotFor 와 같음, 노릴 사람은 나뿐)
        bool SpotFor(string anchor, out Vector3 spot)
        {
            var spots = new List<Vector3>();
            if (_hallAnchors != null) StageTwoLayout.AnchorsIn(_hallAnchors, _room, spots);
            else spots.AddRange(_anchors.Values);
            var named = _hallAnchors != null ? StageTwoLayout.Anchor(_hallAnchors, _room, anchor) : AnchorPoint(anchor);
            var up = Vector3.up * SoloPlayer.ShotHeight;
            if (GrabHold.PickSpot(spots, named, new[] { _player.position }, MonsterData("grabber").attack.rangeUnits, (from, to) =>
                BattleMath.ClearDistance(from + up, Flat(to - from).normalized, Flat(to - from).magnitude) >= Flat(to - from).magnitude, out spot, out _)) return true;
            if (_noSpotSince < 0f) _noSpotSince = Time.time;
            if (Time.time - _noSpotSince < GrabHold.SpotWaitSeconds) return false;
            spot = AnchorPoint(anchor);
            return true;
        }

        // 예전에 등록한 수치 사본에 없는 종류는 빌드에 든 값
        MonsterBalance.Monster MonsterData(string kind) => _monsterData.Find(kind) ?? BalanceJson.LoadMonsters().Find(kind);

        // 1-1 Success 에서 1-2 바닥에 들어왔을 때 한 번. 아레나를 1-2 로 바꿔 기존 대기 → 시작 지연 → 웨이브 흐름을 그대로 탐
        void EnterSecondRoom()
        {
            _room = 2;
            _arena = _secondArena;
            _wave = 0;
            _left.Clear();
            _phase = Phase.WaitingForPlayer;
            _note = "";
            Debug.Log($"[1인 테스트] 1-2 진입: {_next.map.mapId} 웨이브 {_next.map.waves.Length}개, {_map.startDelaySeconds}초 뒤 시작. " + Record());
        }

        // 1-2 를 다 깨면: 출구 기믹 해결(석판문 연출) + 출구 콜라이더 끔 (ServerBattle 은 웨이브 정리 즉시 OpenExit)
        void OpenExit()
        {
            var gimmick = Gimmick.Find(ExitGimmick);
            if (gimmick) gimmick.Apply(GimmickState.Solved);
            OpenExitDoor(_all);
            _phase = Phase.Success;
            _note = "1-2 웨이브 정리: 출구 자동 개방" + (gimmick ? "" : $" (기믹 '{ExitGimmick}' 을 씬에서 찾지 못해 콜라이더만 끔)");
            Debug.Log("[1인 테스트] 성공: " + _note + ". " + Record());
        }

        Vector3 AnchorPoint(string anchor) =>
            _hallAnchors != null ? StageTwoLayout.Anchor(_hallAnchors, _room, anchor) + Flat(Random.insideUnitSphere).normalized * Random.Range(0f, AnchorSpread) :
            _anchors.TryGetValue(anchor, out var at) ? at + Flat(Random.insideUnitSphere).normalized * Random.Range(0f, AnchorSpread) : NormalSpawnPoint();

        // shortcut: 서버 testGate(BattleRoom.Begin)와 같은 조건. 로컬 1-1 은 기믹 판정 없이 열림, 기믹 판정이 준비되면 서버와 함께 제거
        internal static bool AutoOpens(MapDesignJson map) => map.mapId == "stage_01_01";

        // 통로 콜라이더는 문 애니메이션과 따로 서 있어 끄지 않으면 문이 열려도 막힘 (ServerStage.OpenConnector 와 같음)
        internal static void OpenConnector(Transform[] all) => OpenColliders(all, ConnectorDoor);

        /// <summary>1-2 → 다리 출구 콜라이더 (ServerStage.OpenExit 와 같음). 1-2 웨이브를 다 깨기 전에는 부르지 않음.</summary>
        internal static void OpenExitDoor(Transform[] all) => OpenColliders(all, ExitDoor);

        static void OpenColliders(Transform[] all, string door)
        {
            foreach (var t in all)
                if (t && t.name == door)
                    foreach (var c in t.GetComponents<Collider>()) c.enabled = false;
        }

        void OpenDoor(string note)
        {
            if (_gimmick) _gimmick.Apply(GimmickState.Solved); // 씬 onSolved: 연결문 열림 애니메이션
            OpenConnector(_all);
            _phase = Phase.Success;
            _note = note;
            Debug.Log("[1인 테스트] 성공: " + note + ". " + Record());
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
            OpenDoor(_map.GimmickKind + " 해결, 문 열림. 남은 압박 몬스터는 계속 쫓아옵니다");
        }

        void Spawn(Vector3 position, string kind, bool pressure)
        {
            position.y = _floorY;
            var go = MonsterArrival.Model(kind == "melee" ? _meleePrefab : kind == "ranged" ? _rangedPrefab : BattleAssets.Get.Monster(kind), position, Quaternion.LookRotation(Flat(_player.position - position) + Vector3.forward * 0.001f),
                null, _shadows, SoloMonster.IsRanged(kind), out var arrival).gameObject;
            go.name = "Solo_" + kind + (pressure ? "_Pressure" : "");
            var monster = go.AddComponent<SoloMonster>();
            monster.Init(_player, kind, pressure, arrival);
            if (_combat) monster.Fight(_combat, MonsterData(kind), _monsterData.common);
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
            foreach (var entry in _left) entry.Left = 0;
            foreach (var m in _monsters.Where(m => !m.Dead && !m.Pressure)) m.Kill();
        }

        Vector3 NormalSpawnPoint()
        {
            var angle = Random.Range(0f, Mathf.PI * 2f);
            var radius = Mathf.Min(_arena.extents.x, _arena.extents.z) * Random.Range(0.4f, 0.7f);
            return _arena.center + new Vector3(Mathf.Sin(angle), 0f, Mathf.Cos(angle)) * radius;
        }

        bool InsideArena(Vector3 p) => Inside(_arena, p);

        static bool Inside(Bounds area, Vector3 p) =>
            Mathf.Abs(p.x - area.center.x) < area.extents.x * 0.9f && Mathf.Abs(p.z - area.center.z) < area.extents.z * 0.9f;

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
            GUILayout.Label(flash > 0f ? $"<color=#FF4D33>1인 테스트 ({RoomId}) · 50킬!</color>" : $"1인 테스트 ({RoomId})");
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
            var alive = _monsters.Where(m => !m.Dead).ToList();
            switch (_phase)
            {
                case Phase.WaitingForPlayer: GUILayout.Label($"대기: {RoomId} 아레나 안으로 들어가면 시작"); break;
                case Phase.StartDelay: GUILayout.Label($"{RoomId} 시작까지 {_timer:0.0}초"); break;
                case Phase.Waves:
                    GUILayout.Label($"{RoomId} 웨이브 {_wave + 1}/{WaveCount}  남은 스폰 근거리 {Remaining("melee")} · 원거리 {Remaining("ranged")} · 레이저 {Remaining("laser")} · 돌진 {Remaining("charger")} · 포획 {Remaining("grabber")}");
                    GUILayout.Label($"동시 상한 {Pace.maxConcurrentMonsters} (원거리 {Pace.maxConcurrentRanged}), 간격 {Pace.globalSpawnIntervalSeconds}초");
                    break;
                case Phase.Objective:
                    GUILayout.Label(float.IsInfinity(_timer) ? "목표: 문 기믹을 해결하세요" : $"목표 남은 시간 {_timer:0.0}초 (압박 스폰 중)");
                    GUILayout.Label(_gimmick ? "문 근처에서 E: " + _map.GimmickKind : "기믹 '" + _map.GimmickKind + "' 을 씬에서 찾지 못함");
                    break;
                case Phase.Success: GUILayout.Label(_room == 1 && _next != null ? "1-1 성공: 1-2 아레나로 들어가면 1-2 시작" : $"{RoomId} 성공"); break;
                case Phase.Failure: GUILayout.Label($"{RoomId} 실패"); break;
            }
            GUILayout.Label($"생존 {alive.Count} (근거리 {alive.Count(m => m.Kind == "melee")}, 원거리 {alive.Count(m => m.Kind == "ranged")}, 레이저 {alive.Count(m => m.Kind == "laser")}, 돌진 {alive.Count(m => m.Kind == "charger")}, 포획 {alive.Count(m => m.Kind == "grabber")}, 압박 {alive.Count(m => m.Pressure)})");
            if (_note.Length > 0) GUILayout.Label(_note);
            // HUD 에 없는 시험 기록만 (HP·탄·궁극기·처치는 HUD). HUD 가 없으면 SoloPlayer 가 전부 그림
            if (_combat && _hud)
                GUILayout.Label($"스태미나 {_combat.Stamina:0}  준 피해 {_combat.DamageDealt:0}  받은 피해 {_combat.DamageTaken:0}({_combat.HitsTaken}회)\n가드 {_combat.Guarded}  회복 {_combat.Healed:0}");
            GUILayout.Space(4f);
            GUILayout.Label($"Space: {KillRange}m 안 가장 가까운 몬스터 처치\nE: 문 기믹 (목표 단계, stage_01_01 은 웨이브 정리 후 문 자동 개방, 1-2 정리 후 출구 자동 개방)");
            if (_combat)
            {
                GUILayout.Label("왼쪽 클릭 공격(재장전 중 금색 구간에서 누르면 즉시 장전), R 재장전, 왼쪽 Shift 대시, Q 궁극기");
                // 1-1 맵에는 레이저 몬스터가 없어 따로 불러 확인
                if (_monsterData.Find("laser") != null && GUILayout.Button("레이저 몬스터 1마리 부르기"))
                {
                    _floorY = _player.GetComponent<Collider>().bounds.min.y;
                    Spawn(NormalSpawnPoint(), "laser", true);
                }
                foreach (var (kind, label) in new[] { ("charger", "돌진"), ("grabber", "포획") }) // 2스테이지에만 나와 따로 불러 확인
                    if (GUILayout.Button(label + " 몬스터 1마리 부르기"))
                    {
                        _floorY = _player.GetComponent<Collider>().bounds.min.y;
                        Spawn(NormalSpawnPoint(), kind, true);
                    }
                GUILayout.Label($"광폭화 연출 {_previewRage:0} (단계 {RageAura.StageOf(_playerData.rage, _previewRage)})");
                _previewRage = GUILayout.HorizontalSlider(_previewRage, 0f, _playerData.rage.maxGauge);
            }
            if (GUILayout.Button("현재 웨이브 건너뛰기")) SkipWave();
            if (GUILayout.Button("생존 몬스터 전부 처치")) foreach (var m in alive) m.Kill();
            if (GUILayout.Button("처음부터 다시")) SceneManager.LoadScene(Stage1ArenaPreview.SceneName);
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
        // 돌진형(Monster04 3.6배)은 폭 4.1m(팔 포함), 길이 2.3m
        const float ChargerRadius = 1.4f, ChargerHalfLength = 0.2f;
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

        internal string Kind { get; private set; } // melee·ranged·laser·charger·grabber
        internal static bool IsRanged(string kind) => kind == "ranged" || kind == "laser" || kind == "grabber";
        internal bool Ranged { get; private set; }
        internal bool Pressure { get; private set; }
        internal bool Dead { get; private set; }
        internal float Hp { get; private set; }
        internal bool Invulnerable => _data != null && _common.invulnerableDuringEmergence && _clock < _common.spawnWarningSeconds + EmergeSeconds;
        internal float Radius => Ranged ? RangedRadius : Charger ? ChargerRadius : SpaceRadius;
        float HalfLength => Ranged ? RangedHalfLength : Charger ? ChargerHalfLength : SpaceHalfLength;
        bool Charger => Kind == "charger";
        bool Laser => Kind == "laser";
        bool Grabber => Kind == "grabber";
        float Stride => Laser ? LanMonsterView.LaserStride : Grabber ? LanMonsterView.GrabberStride : Ranged ? RangedStride : Charger ? LanMonsterView.ChargerStride : MeleeStride;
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
        GrabberArm _arm; // 포획형만
        float _clock, _attackAt = -1f, _readyAt, _lineUntil;
        MonsterBalance.Attack _attack; // 지금 하는 공격
        Vector3 _lunge;                // 이번 프레임 돌진 이동
        float _reach, _recoverAt, _stunUntil, _reachAt; // 돌진한 거리 또는 뻗은 팔 길이, 돌진 뒤 회복이 끝나는 시각(음수 = 달리는 중), 기절이 풀리는 시각, 팔을 뻗기 시작하는 시각
        bool _bit, _struck, _warned, _charging, _holding;
        Transform _mouth;
        float _hitShownAt = -1f;

        MonsterArrival _arrival;
        Vector3 _knock; // 이번 프레임 산탄 넉백 합 (ApplyKnock 에서 한 번에)

        internal void Init(Transform target, string kind, bool pressure, MonsterArrival arrival)
        {
            _arrival = arrival;
            _target = target;
            var ranged = IsRanged(kind);
            Kind = kind;
            Ranged = ranged;
            Pressure = pressure;
            _animator = GetComponentInChildren<Animator>();
            _born = Time.time;
            var mouth = Laser ? "Muzzle" : ranged ? "Neck4" : "Maw";
            _mouth = System.Array.Find(GetComponentsInChildren<Transform>(), t => t.name == mouth);
            // 맵 콜라이더에만 막힘. Character 레이어끼리는 충돌이 꺼져 있고, 몬스터끼리는 Separate 로 떼어 놓음
            gameObject.layer = LayerMask.NameToLayer("Character");
            var scale = transform.lossyScale.y;
            _body = gameObject.AddComponent<CharacterController>();
            _body.radius = BodyRadius / scale;
            _body.height = BodyHeight / scale;
            _body.center = Vector3.up * (BodyHeight * 0.5f / scale);
            _body.skinWidth = 0.05f / scale;
        }

        /// <summary>수치 JSON 으로 싸웁니다. 스폰 경고 동안은 바닥 원만 보이고, 그 뒤 등장합니다.</summary>
        internal void Fight(SoloPlayer player, MonsterBalance.Monster data, MonsterBalance.Common common)
        {
            _player = player;
            _data = data;
            _common = common;
            Hp = data.maxHp;
            _line = new BattleLine(transform);
            _arm = GetComponentInChildren<GrabberArm>();
            _readyAt = common.spawnWarningSeconds + EmergeSeconds + common.postEmergenceAttackDelaySeconds
                + Random.Range(data.attack.initialDelayMinSeconds, data.attack.initialDelayMaxSeconds);
            SetVisible(false);
            _line.Sector(transform.position + Vector3.up * 0.05f, Vector3.forward, Radius, 360f, new Color(1f, 0.3f, 0.2f));
        }

        void SetVisible(bool visible)
        {
            _warned = visible;
            _animator.enabled = visible; // 켜지는 순간 Spawn 동작이 처음부터 나옴
            if (visible && Laser) _animator.Play("Spawn"); // Monster05 는 기본 상태가 Idle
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
            _animator.speed = LanMonsterView.ArmPinned(_arm, _clock - _reachAt) ? 0f : TimeScale;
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
                var start = _data.attackStartRangeUnits + (Ranged || Charger ? 0f : BodyFront);
                if (_attackAt >= 0f)
                {
                    UpdateAttack(to, dt);
                    step = _lunge;
                }
                else
                {
                    if (distance > 0.01f) transform.rotation = Quaternion.LookRotation(to);
                    var sees = !_data.requiresLineOfSight || distance < 0.01f
                        || BattleMath.ClearDistance(SoloPlayer.Chest(transform), to / distance, distance) >= distance;
                    if (_clock < _stunUntil) { }
                    else if (distance <= start + 0.02f && sees) // 아주 짧은 이동은 CharacterController 가 무시해 경계에 걸려 멈출 수 있음
                    {
                        if (_clock >= _readyAt && (!Grabber || !_player.GrabImmune)) BeginAttack(_data.attack);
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
                if (_holding) Release(0f);
                if (_arm) _arm.Return();
                StopCharge();
                _line.Hide();
            }
            Vector3 before = transform.position;
            _fallSpeed = _body.isGrounded ? -2f : _fallSpeed + Physics.gravity.y * Time.deltaTime;
            step.y = _fallSpeed * Time.deltaTime;
            _body.Move(step);
            float actualSpeed = Time.deltaTime > 0f && speed > 0f
                ? BattleMath.Flat(transform.position - before).magnitude / Time.deltaTime : 0f;
            _animator.SetFloat(SpeedId, actualSpeed);
            if (actualSpeed > 0.05f) _animator.speed = actualSpeed / Stride;
        }

        void BeginAttack(MonsterBalance.Attack attack)
        {
            _attack = attack;
            _attackAt = _clock;
            _readyAt = _clock + attack.CycleSeconds;
            _bit = _struck = false;
            _reach = 0f;
            _recoverAt = -1f;
            _reachAt = _clock + attack.WindupSeconds;
            if (_arm) _animator.SetTrigger("Warn");
        }

        // 팔을 곧게 뻗어 붙잡고 끌어옴. 혼자라 구출은 없고 A·D 네 번이나 1.5초면 풀림 (피해 없음)
        void Grab(float elapsed, float dt, Color color)
        {
            var attack = _attack;
            var chest = SoloPlayer.Chest(transform);
            var forward = transform.forward;
            if (elapsed < attack.WindupSeconds)
            {
                var floor = transform.position + Vector3.up * 0.1f;
                _line.Lane(floor, floor + forward * BattleMath.ClearDistance(chest, forward, attack.rangeUnits + BodyFront), GrabHold.ArmRadius * 2f, color);
                return;
            }
            _line.Hide();
            if (_holding)
            {
                var hold = _player.Hold;
                _arm.Reach(SoloPlayer.Chest(_target));
                if (hold.Escaped(true)) Release(GrabHold.EscapeStunSeconds);
                else if (hold.Pulling(Time.time))
                {
                    if (!_player.Pull(transform.position + forward * GrabHold.HoldDistance, hold.PullLeft(Time.time))) Release(0f);
                }
                else if (hold.TimedOut(Time.time, true)) Release(0f);
                return;
            }
            var tip = chest + forward * (BodyFront + _reach);
            var step = Mathf.Min(attack.speedUnitsPerSecond * dt, attack.rangeUnits - _reach);
            var clear = BattleMath.ClearDistance(tip, forward, step);
            _arm.Reach(tip + forward * clear);
            if (_player.CanBeGrabbed && BattleMath.SegmentDistance(tip, tip + forward * clear, _target.position, _target.position) <= GrabHold.ArmRadius + SoloPlayer.BodyRadius)
            {
                _player.Hit(attack.damagePerHit);
                if (_player.Downed) return;
                _holding = true;
                _player.Bind();
                return;
            }
            _reach += clear;
            if (clear < step - 0.0001f || _reach >= attack.rangeUnits - 0.0001f) Stun(GrabHold.MissStunSeconds);
        }

        void Release(float stunSeconds)
        {
            _holding = false;
            _player.Unbind();
            Stun(Mathf.Max(stunSeconds, _data.attack.recoverySeconds));
        }

        void Stun(float seconds)
        {
            _attackAt = -1f;
            _stunUntil = _clock + seconds;
            _line.Hide();
            if (_arm) _arm.Return();
        }

        // 돌진이 끝남 (거리·벽·대상 쓰러짐): 멈추는 동작 한 번
        void StopCharge()
        {
            _lunge = Vector3.zero;
            if (!_charging) return;
            _charging = false;
            _animator.SetTrigger("Impact");
        }

        // 준비 동안 경로를 보이고(노랑 조준, 빨강 고정), 그 경로 그대로 사거리 끝이나 벽까지 달림. 경로 위에서 한 번만 맞음 (ServerMonster.Charge 와 같음)
        void Charge(float elapsed, float dt, Color color)
        {
            var attack = _attack;
            if (elapsed < attack.WindupSeconds)
            {
                var floor = transform.position + Vector3.up * 0.1f;
                _line.Lane(floor, floor + transform.forward * BattleMath.ClearDistance(SoloPlayer.Chest(transform), transform.forward, attack.rangeUnits + Radius), attack.radiusUnits * 2f, color);
                return;
            }
            _line.Hide();
            if (_recoverAt >= 0f)
            {
                if (_clock >= _recoverAt) _attackAt = -1f;
                return;
            }
            var step = Mathf.Min(attack.speedUnitsPerSecond * dt, attack.rangeUnits - _reach);
            var clear = Mathf.Clamp(BattleMath.ClearDistance(SoloPlayer.Chest(transform), transform.forward, step + BodyRadius) - BodyRadius, 0f, step);
            _lunge = transform.forward * clear;
            if (!_struck && BattleMath.SegmentDistance(transform.position, transform.position + _lunge, _target.position, _target.position) <= attack.radiusUnits + SoloPlayer.BodyRadius)
            {
                _struck = true;
                _player.Hit(attack.damagePerHit);
            }
            _reach += clear;
            if (clear >= step - 0.0001f && _reach < attack.rangeUnits - 0.0001f) return;
            _recoverAt = _clock + attack.recoverySeconds;
            StopCharge();
        }

        void UpdateAttack(Vector3 to, float dt)
        {
            var attack = _attack;
            var elapsed = _clock - _attackAt;
            if (elapsed < attack.TurnSeconds && to.sqrMagnitude > 0.0001f) transform.rotation = Quaternion.LookRotation(to);
            var charge = attack.kind == "charge";
            if (!_bit && elapsed >= attack.WindupSeconds - (charge ? LanMonsterView.ChargeStartSeconds : Laser ? LanMonsterView.LaserFireSeconds : Grabber ? 0f : BiteSeconds))
            {
                _bit = true;
                _charging = charge; // 여기서부터 끝날 때 Impact 가 있어야 돌진 반복 동작에서 빠져나옴
                _animator.SetTrigger(charge ? "ChargeStart" : "Attack");
            }
            var chest = SoloPlayer.Chest(transform);
            var mouth = chest + transform.forward * BodyFront;
            var aiming = elapsed < attack.WindupSeconds;
            var color = elapsed < attack.TurnSeconds ? new Color(1f, 0.8f, 0.2f) : new Color(1f, 0.2f, 0.1f); // 노랑: 조준 중, 빨강: 방향 고정
            if (charge)
            {
                Charge(elapsed, dt, color);
                return;
            }
            switch (attack.kind)
            {
                case "grab":
                    Grab(elapsed, dt, color);
                    return;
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
                    _line.Segment(Mouth, end, aiming ? 0.05f : attack.fullWidthUnits, color);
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

        Vector3 Mouth => _mouth ? _mouth.position + transform.forward * (Laser ? 0f : 0.3f) : SoloPlayer.Chest(transform);

        /// <summary>from 쪽 몸통 겉면에 맞은 이펙트. 산탄처럼 한꺼번에 맞으면 한 번만. bleed: 실제 피해(죽이는 피해 포함)일 때 몸에서 피가 튐.</summary>
        internal void ShowHit(Vector3 from, bool bleed = true)
        {
            if (Time.time - _hitShownAt < 0.05f) return;
            _hitShownAt = Time.time;
            var side = BattleMath.Flat(from - transform.position).normalized;
            BattleFx.Spark(SoloPlayer.Chest(transform) + side * Radius, side, 0.7f, 1f);
            if (bleed && !Dead) BattleFx.MonsterHit(SoloPlayer.Chest(transform) + side * Radius, side);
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

        /// <summary>산탄 넉백을 쌓습니다. 같은 프레임의 다른 펠릿이 옮기기 전 자리로 판정되게 바로 옮기지 않습니다. (LanMonster 와 같음)</summary>
        internal void Knock(Vector3 offset) => _knock += BattleMath.Flat(offset);

        /// <summary>쌓인 넉백을 CharacterController 로 옮겨 벽을 지나지 않습니다. 죽었으면(몸통 꺼짐) 버림.</summary>
        internal void ApplyKnock()
        {
            if (!Dead && _body.enabled && _knock.sqrMagnitude > 0f) _body.Move(_knock);
            _knock = Vector3.zero;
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
            if (_holding) _player.Unbind();
            _line?.Hide();
            var chest = SoloPlayer.Chest(transform);
            var push = MonsterDeath.Away(transform, _target.position);
            BattleFx.Burst(chest, transform.forward, 0.9f, 3f);
            BattleFx.MonsterHit(chest, push, true);
            if (!_animator.enabled) SetVisible(true); // 스폰 경고 중에 처치(Space·패널)
            _animator.speed = 1f;
            _animator.SetFloat(SpeedId, 0f);
            _animator.ResetTrigger("Attack"); // 죽은 뒤 공격·돌진 동작이 나오지 않게
            if (Charger) _animator.ResetTrigger("ChargeStart");
            if (_arm)
            {
                _animator.ResetTrigger("Warn");
                _arm.Return();
            }
            _animator.SetInteger("DeathIndex", MonsterDeath.Clip(Kind, transform.InverseTransformDirection(push)));
            _animator.SetTrigger("Die");
            _body.enabled = false; // 밀려나는 동안 자리를 되돌리지 않게
            MonsterDeath.Push(transform, chest, push, Radius);
            Destroy(gameObject, 2.5f);
        }
    }
}
#endif
