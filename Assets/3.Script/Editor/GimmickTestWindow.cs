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
            public string Label, Search;
            public string[] States;       // Animator.Play용 전체 경로 (예: "Base Layer.Transform")
            public AnimationClip[] Clips; // 상태의 모션이 클립이 아니면 null
            public int State, DefaultState;
            public bool Checked;
        }

        readonly List<Row> rows = new List<Row>();
        AnimationModeDriver driver;
        string filter = "";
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
            return new Row
            {
                Animator = animator,
                Label = animator.name + (animator.gameObject.activeInHierarchy ? "" : " (비활성)"),
                Search = (path + " " + runtime.name).ToLowerInvariant(),
                States = names.ToArray(),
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
            (filter.Length == 0 || r.Search.Contains(filter.ToLowerInvariant())));

        IEnumerable<Row> Targets() => rows.Where(r => r.Checked && r.Animator);

        float Longest() => Targets().Select(r => r.Clips[r.State]).Where(c => c).Select(c => c.length).DefaultIfEmpty(0f).Max();

        void OnGUI()
        {
            bool play = EditorApplication.isPlaying;
            using (new EditorGUILayout.HorizontalScope(EditorStyles.toolbar))
            {
                filter = EditorGUILayout.TextField(filter, EditorStyles.toolbarSearchField);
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
                (g.Id + " " + g.Kind + " " + g.name).ToLowerInvariant().Contains(filter.ToLowerInvariant())).ToArray();
            if (gimmicks.Length == 0) return;
            EditorGUILayout.LabelField("기믹 상태", EditorStyles.boldLabel);
            foreach (var gimmick in gimmicks)
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    if (GUILayout.Button(gimmick.Id.Length > 0 ? gimmick.Id : gimmick.name, EditorStyles.label, GUILayout.MinWidth(120)))
                        Selection.activeGameObject = gimmick.gameObject;
                    GUILayout.Label(gimmick.Kind, GUILayout.Width(190));
                    var next = (GimmickState)EditorGUILayout.EnumPopup(gimmick.State, GUILayout.Width(80));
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
            EditorGUILayout.HelpBox("이 PC에서만 재생됩니다. 서버·다른 클라이언트와 동기화되지 않습니다.", MessageType.None);
        }

        void DrawRow(Row row, bool play)
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUI.BeginChangeCheck();
                row.Checked = EditorGUILayout.Toggle(row.Checked, GUILayout.Width(16));
                if (GUILayout.Button(row.Label, EditorStyles.label, GUILayout.MinWidth(120)))
                {
                    Selection.activeGameObject = row.Animator.gameObject;
                    EditorGUIUtility.PingObject(row.Animator.gameObject);
                }
                row.State = EditorGUILayout.Popup(row.State, row.States, GUILayout.Width(170));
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
