using System.Collections.Generic;
using System.Linq;
using N3.Shared.Gimmicks;
using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace N3.EditorTools
{
    /// <summary>
    /// 열린 씬의 Animator(문·게이트·상승 석판 등 기믹)를 골라 재생해 보는 테스트 창. 메뉴: N3 > 기믹 테스트
    /// - 편집 모드: AnimationMode 미리보기만 합니다. 씬을 수정·저장하지 않고, "원래대로"·창 닫기·Play 진입 시 원래 자세로 돌아갑니다.
    ///   체크한 Animator들을 같은 시각(초)에 맞춰 샘플링하므로 여러 기믹의 타이밍을 함께 볼 수 있습니다.
    /// - Play 모드: 고른 상태를 Animator.Play로 재생합니다. 씬에 Gimmick 컴포넌트가 있으면 상태(Locked/Active/Solved)도 바꿀 수 있습니다.
    ///   이 PC에서만 바뀌며 서버·다른 클라이언트와 동기화되지 않습니다.
    /// </summary>
    sealed class GimmickTestWindow : EditorWindow
    {
        sealed class Row
        {
            public Animator Animator;
            public string Label, Tooltip, Search;
            public string[] States;       // Animator.Play용 전체 경로 (예: "Base Layer.Transform")
            public string[] StateLabels;  // 창 표시용 한글 이름
            public AnimationClip[] Clips; // 상태의 모션이 클립이 아니면 null
            public int State, DefaultState;
            public bool Checked;
        }

        // 창에만 쓰는 한글 이름. 실제 오브젝트·프리팹 이름은 바꾸지 않습니다(참조·검색 코드가 영문 이름을 씀).
        static readonly Dictionary<string, string> Areas = new Dictionary<string, string>
        {
            { "GW_Stage1_1_1_ConnectorGate", "1-1→1-2 연결문" },
            { "S1A_013", "1-1 시작문" }, { "S1A_014", "1-1 시작문" },
            { "GW_Stage1_1_2_to_2_1_Lift", "1-2→2-1 리프트" },
            { "GW_Stage1_1_2", "1-2" }, { "GW_Stage1_1_3", "1-3" },
            { "GW_Stage1_1_1", "1-1" }, { "GW_Stage1_CastingCathedral_Visual", "1-1" },
        };
        static readonly (string Prefix, string Name)[] Parts =
        {
            ("GW_S1_13_", "왼쪽 문짝"), ("GW_S1_14_", "오른쪽 문짝"), ("GW_S1_19_", "출구 석판문"),
        };
        static readonly Dictionary<string, string> StateNames = new Dictionary<string, string>
        {
            { "Rest", "닫힘 (기본)" }, { "Transform", "열기" }, { "Departure", "출발" }, { "Descend", "하강" },
        };
        static readonly Dictionary<string, string> Kinds = new Dictionary<string, string>
        {
            { "door_interaction", "문 상호작용" }, { "elevator_interaction", "엘리베이터 상호작용" },
            { "simultaneous_pressure_plates", "동시 발판" }, { "elevator_power_supply", "엘리베이터 전력 공급" },
            { "elevator_details_undecided", "엘리베이터 (상세 미정)" },
        };
        static readonly string[] GimmickStateNames = { "잠김", "진행 중", "해결 (문 열림)" };

        static string Area(Transform t)
        {
            for (; t; t = t.parent)
                if (Areas.TryGetValue(t.name, out var area)) return area;
            return null;
        }

        readonly List<Row> rows = new List<Row>();
        AnimationModeDriver driver;
        string filter = "";
        bool hideInactive = true;
        float seconds;
        bool playing, restart;
        double lastTick;
        Vector2 scroll;

        [MenuItem("N3/기믹 테스트", false, 100)]
        static void Open() => GetWindow<GimmickTestWindow>("기믹 테스트");

        void OnEnable()
        {
            driver = CreateInstance<AnimationModeDriver>();
            driver.hideFlags = HideFlags.HideAndDontSave;
            Refresh();
            EditorApplication.update += Tick;
            EditorApplication.playModeStateChanged += OnPlayMode;
            EditorSceneManager.sceneOpened += OnSceneOpened;
        }

        void OnDisable()
        {
            EditorApplication.update -= Tick;
            EditorApplication.playModeStateChanged -= OnPlayMode;
            EditorSceneManager.sceneOpened -= OnSceneOpened;
            StopPreview();
            DestroyImmediate(driver);
        }

        void OnFocus() => Refresh();

        void OnPlayMode(PlayModeStateChange change)
        {
            if (change == PlayModeStateChange.ExitingEditMode) StopPreview();
            if (change == PlayModeStateChange.EnteredPlayMode || change == PlayModeStateChange.EnteredEditMode) Refresh();
        }

        void OnSceneOpened(Scene scene, OpenSceneMode mode)
        {
            StopPreview();
            Refresh();
        }

        // 체크·선택 상태는 같은 Animator면 유지합니다.
        void Refresh()
        {
            var old = rows.Where(r => r.Animator).ToDictionary(r => r.Animator);
            rows.Clear();
            for (int i = 0; i < SceneManager.sceneCount; i++)
            {
                var scene = SceneManager.GetSceneAt(i);
                if (!scene.isLoaded) continue;
                foreach (var root in scene.GetRootGameObjects())
                foreach (var animator in root.GetComponentsInChildren<Animator>(true))
                {
                    var row = Build(animator);
                    if (row == null) continue;
                    if (old.TryGetValue(animator, out var before) && before.States.SequenceEqual(row.States))
                    {
                        row.Checked = before.Checked;
                        row.State = before.State;
                    }
                    rows.Add(row);
                }
            }
            rows.Sort((a, b) => string.CompareOrdinal(a.Label, b.Label));
            Repaint();
        }

        static Row Build(Animator animator)
        {
            var runtime = animator.runtimeAnimatorController;
            var controller = runtime as AnimatorController;
            if (runtime is AnimatorOverrideController overrides) controller = overrides.runtimeAnimatorController as AnimatorController;
            if (!controller || controller.layers.Length == 0) return null;

            var names = new List<string>();
            var clips = new List<AnimationClip>();
            var layer = controller.layers[0];
            Collect(layer.stateMachine, layer.name, runtime, names, clips);
            if (names.Count == 0) return null;

            var defaultState = layer.stateMachine.defaultState;
            int defaultIndex = defaultState ? Mathf.Max(0, names.IndexOf(layer.name + "." + defaultState.name)) : 0;
            // 기본 상태는 보통 정지 자세(Rest)이므로, 처음 선택은 기본이 아닌 첫 상태로 둡니다.
            int first = Enumerable.Range(0, names.Count).FirstOrDefault(i => i != defaultIndex && clips[i]);

            var path = animator.transform.name;
            for (var t = animator.transform.parent; t; t = t.parent) path = t.name + "/" + path;
            var area = Area(animator.transform);
            var part = Parts.FirstOrDefault(p => runtime.name.StartsWith(p.Prefix, System.StringComparison.Ordinal)).Name;
            var label = area == null ? animator.name : area + " " + (part ?? animator.name);
            var stateLabels = names.Select(n =>
            {
                var shortName = n.Substring(n.LastIndexOf('.') + 1);
                return StateNames.TryGetValue(shortName, out var korean) ? korean : shortName;
            }).ToArray();
            return new Row
            {
                Animator = animator,
                Label = label + (animator.gameObject.activeInHierarchy ? "" : " (비활성)"),
                Tooltip = path,
                Search = (label + " " + path + " " + runtime.name).ToLowerInvariant(),
                States = names.ToArray(),
                StateLabels = stateLabels,
                Clips = clips.ToArray(),
                State = first,
                DefaultState = defaultIndex,
            };
        }

        static void Collect(AnimatorStateMachine machine, string prefix, RuntimeAnimatorController runtime,
            List<string> names, List<AnimationClip> clips)
        {
            foreach (var child in machine.states)
            {
                var clip = child.state.motion as AnimationClip;
                if (clip && runtime is AnimatorOverrideController overrides) clip = overrides[clip];
                names.Add(prefix + "." + child.state.name);
                clips.Add(clip);
            }
            foreach (var sub in machine.stateMachines)
                Collect(sub.stateMachine, prefix + "." + sub.stateMachine.name, runtime, names, clips);
        }

        IEnumerable<Row> Visible() => rows.Where(r => r.Animator &&
            (!hideInactive || r.Animator.gameObject.activeInHierarchy) &&
            (filter.Length == 0 || r.Search.Contains(filter.ToLowerInvariant())));

        IEnumerable<Row> Targets() => rows.Where(r => r.Checked && r.Animator);

        float Longest() => Targets().Select(r => r.Clips[r.State]).Where(c => c).Select(c => c.length).DefaultIfEmpty(0f).Max();

        void OnGUI()
        {
            bool play = EditorApplication.isPlaying;
            using (new EditorGUILayout.HorizontalScope(EditorStyles.toolbar))
            {
                filter = EditorGUILayout.TextField(filter, EditorStyles.toolbarSearchField);
                hideInactive = GUILayout.Toggle(hideInactive, "비활성 숨김", EditorStyles.toolbarButton, GUILayout.Width(72));
                if (GUILayout.Button("보이는 것 체크", EditorStyles.toolbarButton, GUILayout.Width(90))) SetChecked(true);
                if (GUILayout.Button("체크 해제", EditorStyles.toolbarButton, GUILayout.Width(64))) SetChecked(false);
                if (GUILayout.Button("새로고침", EditorStyles.toolbarButton, GUILayout.Width(60))) Refresh();
            }

            if (play)
            {
                DrawGimmicks();
                DrawPlayControls();
            }
            else DrawEditControls();

            scroll = EditorGUILayout.BeginScrollView(scroll);
            foreach (var row in Visible()) DrawRow(row, play);
            EditorGUILayout.EndScrollView();

            if (rows.Count == 0) EditorGUILayout.HelpBox("열린 씬에 AnimatorController가 연결된 Animator가 없습니다.", MessageType.Info);
        }

        void DrawEditControls()
        {
            float length = Longest();
            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUI.BeginChangeCheck();
                seconds = EditorGUILayout.Slider("시각(초)", Mathf.Min(seconds, length), 0f, Mathf.Max(length, 0.0001f));
                if (EditorGUI.EndChangeCheck())
                {
                    playing = false;
                    Sample();
                }
            }
            using (new EditorGUILayout.HorizontalScope())
            {
                using (new EditorGUI.DisabledScope(length <= 0f))
                {
                    if (GUILayout.Button(playing ? "정지" : "재생"))
                    {
                        playing = !playing;
                        if (playing && seconds >= length) seconds = 0f;
                        lastTick = EditorApplication.timeSinceStartup;
                        Sample();
                    }
                    if (GUILayout.Button("처음")) { playing = false; seconds = 0f; Sample(); }
                    if (GUILayout.Button("끝")) { playing = false; seconds = length; Sample(); }
                }
                using (new EditorGUI.DisabledScope(!AnimationMode.InAnimationMode(driver)))
                    if (GUILayout.Button("원래대로")) StopPreview();
            }
            EditorGUILayout.HelpBox("미리보기 중에는 씬이 저장되지 않는 임시 자세입니다. 다른 작업 전 \"원래대로\"를 누르세요.", MessageType.None);
        }

        // Gimmick 컴포넌트 상태를 직접 바꿔 연결된 연출을 확인합니다 (서버 판정 없이 이 PC에서만).
        void DrawGimmicks()
        {
            var gimmicks = Gimmick.All.Where(g => filter.Length == 0 ||
                (Area(g.transform) + " " + g.Id + " " + g.Kind + " " + g.name).ToLowerInvariant().Contains(filter.ToLowerInvariant())).ToArray();
            if (gimmicks.Length == 0) return;
            EditorGUILayout.LabelField("기믹 상태", EditorStyles.boldLabel);
            foreach (var gimmick in gimmicks)
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    var id = gimmick.Id.Length > 0 ? gimmick.Id : gimmick.name;
                    if (GUILayout.Button(new GUIContent(Area(gimmick.transform) ?? id, id), EditorStyles.label, GUILayout.MinWidth(120)))
                        Selection.activeGameObject = gimmick.gameObject;
                    GUILayout.Label(new GUIContent(Kinds.TryGetValue(gimmick.Kind, out var kind) ? kind : gimmick.Kind, gimmick.Kind), GUILayout.Width(150));
                    var next = (GimmickState)EditorGUILayout.Popup((int)gimmick.State, GimmickStateNames, GUILayout.Width(110));
                    if (next != gimmick.State) gimmick.Apply(next);
                }
            }
            EditorGUILayout.Space();
        }

        void DrawPlayControls()
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("체크한 것 재생")) PlayTargets(r => r.State, 0f);
                if (GUILayout.Button("끝 자세로")) PlayTargets(r => r.State, 1f);
                if (GUILayout.Button("기본 상태로")) PlayTargets(r => r.DefaultState, 0f);
            }
            EditorGUILayout.HelpBox("이 PC에서만 재생됩니다. 서버·다른 클라이언트와 동기화되지 않습니다. 1-1→1-2 연결문은 기믹을 \"해결\"로 바꾸면 열립니다.", MessageType.None);
        }

        void DrawRow(Row row, bool play)
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUI.BeginChangeCheck();
                row.Checked = EditorGUILayout.Toggle(row.Checked, GUILayout.Width(16));
                if (GUILayout.Button(new GUIContent(row.Label, row.Tooltip), EditorStyles.label, GUILayout.MinWidth(120)))
                {
                    Selection.activeGameObject = row.Animator.gameObject;
                    EditorGUIUtility.PingObject(row.Animator.gameObject);
                }
                row.State = EditorGUILayout.Popup(row.State, row.StateLabels, GUILayout.Width(110));
                var clip = row.Clips[row.State];
                GUILayout.Label(clip ? clip.length.ToString("0.00") + "초" : "클립 없음", GUILayout.Width(60));
                if (EditorGUI.EndChangeCheck() && !play)
                {
                    restart = true;
                    Sample();
                }
                if (play && GUILayout.Button("재생", GUILayout.Width(40)) && row.Animator.isActiveAndEnabled)
                    row.Animator.Play(row.States[row.State], 0, 0f);
            }
        }

        void SetChecked(bool value)
        {
            foreach (var row in Visible()) row.Checked = value;
            restart = true;
            if (!EditorApplication.isPlaying) Sample();
        }

        void PlayTargets(System.Func<Row, int> state, float normalizedTime)
        {
            foreach (var row in Targets())
                if (row.Animator.isActiveAndEnabled) row.Animator.Play(row.States[state(row)], 0, normalizedTime);
        }

        void Tick()
        {
            var now = EditorApplication.timeSinceStartup;
            var delta = (float)(now - lastTick);
            lastTick = now;
            if (!playing || EditorApplication.isPlaying) return;
            float length = Longest();
            seconds += delta;
            if (seconds >= length)
            {
                seconds = length;
                playing = false;
            }
            Sample();
            Repaint();
        }

        // 편집 모드 미리보기. 체크가 바뀌면 다시 시작해 체크를 푼 대상의 자세를 되돌립니다.
        void Sample()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) return;
            var targets = Targets().Where(r => r.Clips[r.State]).ToList();
            if (targets.Count == 0)
            {
                StopPreview();
                return;
            }
            if (restart && AnimationMode.InAnimationMode(driver)) AnimationMode.StopAnimationMode(driver);
            restart = false;
            if (!AnimationMode.InAnimationMode(driver)) AnimationMode.StartAnimationMode(driver);
            AnimationMode.BeginSampling();
            foreach (var row in targets)
            {
                var clip = row.Clips[row.State];
                AnimationMode.SampleAnimationClip(row.Animator.gameObject, clip, Mathf.Min(seconds, clip.length));
            }
            AnimationMode.EndSampling();
            SceneView.RepaintAll();
        }

        void StopPreview()
        {
            playing = false;
            if (driver && AnimationMode.InAnimationMode(driver)) AnimationMode.StopAnimationMode(driver);
            SceneView.RepaintAll();
        }
    }
}
