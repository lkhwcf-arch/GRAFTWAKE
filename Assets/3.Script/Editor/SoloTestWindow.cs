using System.IO;
using System.Linq;
using N3.Shared.Content;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace N3.EditorTools
{
    /// <summary>
    /// N3 > 로컬 1인 테스트. 기획 맵 설계 JSON 을 내 PC 에 등록(UserSettings/N3SoloTest/map.json, git 제외)하고
    /// 플레이어·몬스터 수치 JSON 도 같은 폴더에 player.json, monster.json 으로 등록할 수 있으며, 둘 다 있으면 그 값으로 전투합니다.
    /// Stage1 Play 때 서버 없이 클라이언트 혼자 그 JSON 대로 웨이브를 돌립니다 (실행: N3.Client.Testing.SoloTestRunner).
    /// stage_01_01 은 마지막 웨이브 정리 후 문 자동 개방 → 1-2 진입 시 stage_01_02 웨이브 → 정리 시 출구 개방, 그 밖의 맵은 목표 타이머 → 문 기믹(E).
    /// </summary>
    sealed class SoloTestWindow : EditorWindow
    {
        const string SourcePrefKey = "N3.SoloTest.Source";
        const string ScenePath = "Assets/1.Scene/Stage1_Casting_Cathedral.unity";

        MapDesignJson _map;
        PlayerBalance _player;
        MonsterBalance _monsters;
        string _error, _playerError, _monsterError;
        Vector2 _scroll;

        [MenuItem("N3/로컬 1인 테스트", false, 110)]
        static void Open() => GetWindow<SoloTestWindow>("로컬 1인 테스트");

        void OnEnable() => Reload();

        void Reload()
        {
            _map = null;
            _error = null;
            var path = MapDesignJson.RegisteredPath;
            if (File.Exists(path)) _map = MapDesignJson.Parse(File.ReadAllText(path), out _error);
            _player = null;
            _monsters = null;
            _playerError = _monsterError = null;
            if (File.Exists(BalanceJson.PlayerPath)) _player = BalanceJson.ParsePlayer(File.ReadAllText(BalanceJson.PlayerPath), out _playerError);
            else _player = BalanceJson.LoadPlayer();
            if (File.Exists(BalanceJson.MonsterPath)) _monsters = BalanceJson.ParseMonsters(File.ReadAllText(BalanceJson.MonsterPath), out _monsterError);
            else _monsters = BalanceJson.LoadMonsters();
        }

        void OnGUI()
        {
            _scroll = EditorGUILayout.BeginScrollView(_scroll);
            EditorGUILayout.HelpBox("맵 설계 JSON 을 등록하면 서버 없이 클라이언트 혼자 Stage1 1-1(→1-2) 흐름을 돌립니다.\n"
                + "아레나 진입 → 시작 지연 → 일반 웨이브.\n"
                + "stage_01_01: 마지막 일반 웨이브 정리 시 문 자동 개방 → 1-2 아레나에 들어가면 Resources/Balance/stage_01_02.json 웨이브(앵커·레이저 포함) → 정리 시 1-2 출구 자동 개방.\n"
                + "그 밖의 맵: 목표 타이머·압박 스폰 → 문 기믹(E) 해결 시 성공, 시간 초과 시 실패.\n"
                + "등록 파일은 UserSettings/N3SoloTest/map.json 으로 복사됩니다 (git 제외, 내 PC 전용).", MessageType.Info);

            var source = EditorPrefs.GetString(SourcePrefKey, "");
            EditorGUILayout.LabelField("원본", source.Length > 0 ? source : "(없음)", EditorStyles.wordWrappedLabel);
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("JSON 등록…")) Register(EditorUtility.OpenFilePanel("맵 설계 JSON 선택", DefaultFolder(source), "json"));
                using (new EditorGUI.DisabledScope(!File.Exists(source)))
                    if (GUILayout.Button("원본에서 다시 읽기")) Register(source);
            }

            EditorGUILayout.Space();
            if (_error != null) EditorGUILayout.HelpBox("등록된 JSON 오류: " + _error, MessageType.Error);
            else if (_map == null) EditorGUILayout.HelpBox("등록된 JSON 이 없습니다.", MessageType.Warning);
            else DrawSummary();

            EditorGUILayout.Space();
            DrawBalance();

            EditorGUILayout.Space();
            var enabled = EditorPrefs.GetBool(MapDesignJson.EnabledPrefKey, false);
            var next = EditorGUILayout.ToggleLeft("Stage1 Play 때 1인 테스트 켜기", enabled);
            if (next != enabled) EditorPrefs.SetBool(MapDesignJson.EnabledPrefKey, next);
            using (new EditorGUI.DisabledScope(_map == null || EditorApplication.isPlayingOrWillChangePlaymode))
                if (GUILayout.Button("1인 테스트 시작 (Stage1 열고 Play)", GUILayout.Height(28f))) StartTest();

            EditorGUILayout.HelpBox("조작: WASD 이동, Space 6m 안 가장 가까운 몬스터 처치, E 문 기믹(목표 단계, stage_01_01 제외).\n"
                + "수치 JSON 이 있으면: 왼쪽 클릭 공격, R 재장전, 왼쪽 Shift 대시, Q 궁극기, 1~3 무기(JSON slot 번호).\n"
                + "화면 오른쪽 위 패널: 진행 상태, 웨이브 건너뛰기, 전부 처치, 처음부터 다시.\n"
                + "임시: 소생·팀 거리·분노는 팀원이 있어야 해서 빠짐, 스폰 위치는 아레나 바닥 위 임의 위치(JSON 에 좌표 없음), 레이저 몬스터는 원거리 모델을 붉게 표시.", MessageType.None);
            EditorGUILayout.EndScrollView();
        }

        void DrawBalance()
        {
            EditorGUILayout.LabelField("전투 수치 (등록한 JSON 우선, 없으면 프로젝트 기본값)", EditorStyles.boldLabel);
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("플레이어 JSON 등록…")) RegisterBalance(BalanceJson.PlayerPath);
                if (GUILayout.Button("몬스터 JSON 등록…")) RegisterBalance(BalanceJson.MonsterPath);
                using (new EditorGUI.DisabledScope(!File.Exists(BalanceJson.PlayerPath) && !File.Exists(BalanceJson.MonsterPath)))
                    if (GUILayout.Button("빼기"))
                    {
                        File.Delete(BalanceJson.PlayerPath);
                        File.Delete(BalanceJson.MonsterPath);
                        Reload();
                    }
            }
            if (_playerError != null) EditorGUILayout.HelpBox("플레이어: " + _playerError, MessageType.Error);
            if (_monsterError != null) EditorGUILayout.HelpBox("몬스터: " + _monsterError, MessageType.Error);
            if (_player != null)
            {
                EditorGUILayout.LabelField("플레이어", $"{_player.sourceRevision} · HP {_player.health.maxHp} · 이동 {_player.movement.baseSpeedUnitsPerSecond}/초 · 대시 {_player.dash.distanceUnits}");
                foreach (var w in _player.weapons)
                    EditorGUILayout.LabelField($"  {w.slot}. {w.id}", w.IsBlade
                        ? $"피해 {w.damagePerSwing} · 간격 {w.attackIntervalSeconds}초 · 반경 {w.radiusUnits} · {w.arcDegrees}도"
                        : $"피해 {w.ProjectileDamage} × {w.Pellets} · 간격 {w.attackIntervalSeconds}초 · 탄창 {w.magazineSize} · 재장전 {w.reloadSeconds}초 · 사거리 {w.rangeUnits}");
            }
            if (_monsters == null) return;
            EditorGUILayout.LabelField("몬스터", _monsters.sourceRevision);
            foreach (var m in _monsters.monsters)
                EditorGUILayout.LabelField("  " + m.id, $"HP {m.maxHp} · 이동 {m.moveSpeedUnitsPerSecond}/초 · 시작 거리 {m.attackStartRangeUnits} · 준비 {m.attack.WindupSeconds:0.##}초 · 주기 {m.attack.CycleSeconds:0.##}초");
        }

        void RegisterBalance(string target)
        {
            var path = EditorUtility.OpenFilePanel(target == BalanceJson.PlayerPath ? "플레이어 수치 JSON 선택" : "몬스터 수치 JSON 선택", "", "json");
            if (string.IsNullOrEmpty(path)) return;
            var text = File.ReadAllText(path);
            string error;
            if (target == BalanceJson.PlayerPath) BalanceJson.ParsePlayer(text, out error);
            else BalanceJson.ParseMonsters(text, out error);
            if (error != null)
            {
                EditorUtility.DisplayDialog("로컬 1인 테스트", "등록하지 않았습니다.\n" + error, "확인");
                return;
            }
            Directory.CreateDirectory(Path.GetDirectoryName(target));
            File.WriteAllText(target, text);
            Reload();
            Debug.Log("[1인 테스트] 등록: " + path);
        }

        void DrawSummary()
        {
            EditorGUILayout.LabelField("등록된 맵", $"{_map.mapId}  ({_map.schemaVersion})", EditorStyles.boldLabel);
            EditorGUILayout.LabelField("시작 지연", _map.startDelaySeconds + "초, 웨이브 사이 " + _map.interWaveDelaySeconds + "초");
            foreach (var w in _map.spawnPolicy.waves)
                EditorGUILayout.LabelField($"웨이브 {w.waveNumber}",
                    $"{w.totalCount}마리 · 간격 {w.globalSpawnIntervalSeconds}초 · 동시 {w.maxConcurrentMonsters} (원거리 {w.maxConcurrentRanged})");
            EditorGUILayout.LabelField("근거리 : 원거리", $"{_map.validation.normalMeleeCount} : {_map.validation.normalRangedCount}  (원거리 {_map.RangedShare:P0})");
            var p = _map.objectivePressure;
            EditorGUILayout.LabelField("목표 단계 (설정값)", p.enabled
                ? $"{p.durationSeconds}초 · 압박 {p.spawnPointCount}지점 × {p.spawnIntervalSecondsPerPoint}초마다 {p.spawnCountPerPointPerTick}마리"
                : "타이머 없음");
            EditorGUILayout.LabelField("해결할 기믹 (설정값)",_map.GimmickKind.Length > 0 ? _map.GimmickKind : "(없음)");
        }

        void Register(string path)
        {
            if (string.IsNullOrEmpty(path)) return;
            var text = File.ReadAllText(path);
            if (MapDesignJson.Parse(text, out var error) == null)
            {
                EditorUtility.DisplayDialog("로컬 1인 테스트", "등록하지 않았습니다.\n" + error, "확인");
                return;
            }
            Directory.CreateDirectory(Path.GetDirectoryName(MapDesignJson.RegisteredPath));
            File.WriteAllText(MapDesignJson.RegisteredPath, text);
            EditorPrefs.SetString(SourcePrefKey, path);
            Reload();
            Debug.Log("[1인 테스트] 등록: " + path);
        }

        static void StartTest()
        {
            EditorPrefs.SetBool(MapDesignJson.EnabledPrefKey, true);
            var open = Enumerable.Range(0, SceneManager.sceneCount).Select(SceneManager.GetSceneAt).Any(s => s.path == ScenePath);
            if (!open)
            {
                if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
                EditorSceneManager.OpenScene(ScenePath);
            }
            EditorApplication.EnterPlaymode();
        }

        // N3_tsServer 저장소가 GRAFTWAKE 옆에 있으면 맵 JSON 폴더에서 시작
        static string DefaultFolder(string source)
        {
            if (File.Exists(source)) return Path.GetDirectoryName(source);
            var n3 = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "N3_tsServer", "content", "n3.v1.MapDefinition"));
            return Directory.Exists(n3) ? n3 : "";
        }
    }
}
