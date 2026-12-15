using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace N3.EditorTools
{
    /// <summary>
    /// GH 통합 FBX(스킨 메시 + 손가락 리그 + 애니메이션 20개)를 플레이어에 연결. 메뉴: N3 > 플레이어 > 통합 FBX 연결
    /// Rig Generic + Create From This Model, 반복 클립 설정 → Player.controller(5.Animation/Player_Animation) → 프리팹 Player_Character.prefab
    /// → 열린 씬의 P1_Character(정적 Player.fbx)를 새 프리팹으로 교체(위치·배율 유지, 씬 저장은 직접).
    /// 컨트롤러는 현재 FBX 클립을 쓰고 있으면 그대로 두고(수동 수정 보존), FBX 가 바뀌어 클립이 빠졌으면 다시 만듭니다. 프리팹은 GUID를 유지한 채 다시 만듭니다.
    /// 게임 코드는 Speed(float, 유닛/초)만 바꾸면 05_Idle ↔ 01_Run 이 바뀌고, 나머지는 Animator.CrossFade("클립 이름") 으로 재생합니다.
    /// </summary>
    [InitializeOnLoad]
    static class PlayerSetup
    {
        // 프리팹이 없거나 현재 FBX 를 쓰지 않으면(FBX 교체) 컴파일 직후 한 번 자동 실행. 메뉴를 따로 누르지 않아도 되게
        static PlayerSetup() => EditorApplication.delayCall += () =>
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || BuildPipeline.isBuildingPlayer) return;
            if (AssetImporter.GetAtPath(Fbx) == null) return;
            if (AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath) != null && AssetDatabase.GetDependencies(PrefabPath, true).Contains(Fbx) && ControllerUpToDate()) return;
            Connect();
        };

        const string Folder = "Assets/2.Model/Prefabs/Player_Character";
        const string Fbx = Folder + "/GRAFTWAKE_Player_WithSkin_Animations_Fixed.fbx";
        const string MaterialPath = Folder + "/P1.mat";
        const string PrefabPath = Folder + "/Player_Character.prefab";
        const string ControllerPath = "Assets/5.Animation/Player_Animation/Player.controller";
        const string IdleClip = "05_Idle", RunClip = "01_Run";
        const float RunFrom = 0.1f;
        // 3초짜리 무기별 대기(05_*)와 이동(Run·Sprint)만 반복. 장전·사격·꺼내기/넣기·피격은 한 번 재생 후 05_Idle, 사망·다운은 마지막 자세 유지
        static readonly string[] Loops = { "01_Run", "03_Sprint", "04_BackReload", "05_Idle", "05_Blade", "05_Rifle", "05_Shotgun" };
        // 뒤로 걷기 전용 클립이 없어 뒤로 걸으며 장전하는 04_BackReload 를 씀 (팔은 장전 동작). shortcut: 순수 뒷걸음 클립이 오면 교체
        const string BackClip = "04_BackReload";
        static readonly string[] Holds = { "10_Death", "10_Down" };
        // shortcut: _Fixed.fbx 에서도 06_Rifle·06_Shotgun 만 몸 뼈가 예전 Z-up 값(Hips X 90°, T-pose)이라 그대로 재생하면 캐릭터가 눕는다.
        // 반동 노드 FX_Recoil 만 남기고 몸 커브는 마스크로 뺌. GH 가 06_* 를 Y-up 으로 다시 bake 하면 이 마스크 제거
        static readonly string[] RecoilOnly = { "06_Rifle", "06_Shotgun" };

        [MenuItem("N3/플레이어/통합 FBX 연결 (GRAFTWAKE_Player_WithSkin_Animations_Fixed)", false, 210)]
        static void Connect()
        {
            var model = (ModelImporter)AssetImporter.GetAtPath(Fbx);
            if (model == null)
            {
                Debug.LogError("플레이어 연결: " + Fbx + " 이 없습니다.");
                return;
            }
            model.animationType = ModelImporterAnimationType.Generic;
            model.avatarSetup = ModelImporterAvatarSetup.CreateFromThisModel;
            var source = AssetDatabase.LoadAssetAtPath<GameObject>(Fbx);
            var recoilMask = RecoilMask(source);
            var clips = model.clipAnimations.Length > 0 ? model.clipAnimations : model.defaultClipAnimations;
            foreach (var clip in clips)
            {
                clip.loopTime = Loops.Contains(clip.name);
                if (RecoilOnly.Contains(clip.name)) clip.ConfigureClipFromMask(recoilMask);
            }
            model.clipAnimations = clips;
            model.SaveAndReimport();
            Object.DestroyImmediate(recoilMask);
            source = AssetDatabase.LoadAssetAtPath<GameObject>(Fbx);

            var controller = AssetDatabase.LoadAssetAtPath<AnimatorController>(ControllerPath);
            // FBX 가 바뀌면 예전 클립 참조가 빈 칸이 되므로 다시 만듦
            if (controller != null && !ControllerUpToDate())
            {
                AssetDatabase.DeleteAsset(ControllerPath);
                controller = null;
            }
            if (controller == null) controller = BuildController();

            var material = AssetDatabase.LoadAssetAtPath<Material>(MaterialPath);
            var root = new GameObject("Player_Character");
            try
            {
                var instance = (GameObject)PrefabUtility.InstantiatePrefab(source);
                instance.transform.SetParent(root.transform, false);
                // _Fixed.fbx 는 애니메이션 뼈가 Y-up 이라 회전 보정 없이 섬(바인드 포즈만 Z-up, 스킨은 뼈를 따라감). 정면 +Z
                var animator = instance.GetComponent<Animator>();
                if (animator == null) animator = instance.AddComponent<Animator>();
                animator.runtimeAnimatorController = controller;
                animator.applyRootMotion = false; // 클립은 제자리 동작, 이동은 코드가 담당
                if (material != null)
                    foreach (var renderer in instance.GetComponentsInChildren<Renderer>(true))
                        renderer.sharedMaterials = Enumerable.Repeat(material, renderer.sharedMaterials.Length).ToArray();
                PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
            AssetDatabase.SaveAssets();

            var replaced = ReplaceInOpenScene(AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath));
            Debug.Log("플레이어 연결 완료: " + PrefabPath + ", 컨트롤러 " + ControllerPath
                + (replaced ? ". 씬의 P1_Character 를 교체했습니다. 씬을 저장해야 남습니다." : ". 열린 씬에 P1_Character 가 없어 교체하지 않았습니다."));
        }

        static AvatarMask RecoilMask(GameObject source)
        {
            var mask = new AvatarMask();
            var nodes = source.GetComponentsInChildren<Transform>(true);
            mask.transformCount = nodes.Length;
            for (int i = 0; i < nodes.Length; i++)
            {
                var path = AnimationUtility.CalculateTransformPath(nodes[i], source.transform);
                mask.SetTransformPath(i, path);
                mask.SetTransformActive(i, path == "FX_Recoil");
            }
            return mask;
        }

        static AnimatorController BuildController()
        {
            var clips = AssetDatabase.LoadAllAssetsAtPath(Fbx).OfType<AnimationClip>()
                .Where(c => !c.name.StartsWith("__preview__")).OrderBy(c => c.name).ToArray();
            var controller = AnimatorController.CreateAnimatorControllerAtPath(ControllerPath);
            controller.AddParameter("Speed", AnimatorControllerParameterType.Float);
            controller.AddParameter("Backward", AnimatorControllerParameterType.Bool); // 마우스를 보며 반대로 이동 (TestCubeWasdMover)
            var machine = controller.layers[0].stateMachine;
            var states = clips.ToDictionary(c => c.name, c =>
            {
                var state = machine.AddState(c.name);
                state.motion = c;
                return state;
            });
            var idle = states[IdleClip];
            var run = states[RunClip];
            machine.defaultState = idle;
            var back = states[BackClip];
            When(idle, run, AnimatorConditionMode.Greater, AnimatorConditionMode.IfNot);
            When(idle, back, AnimatorConditionMode.Greater, AnimatorConditionMode.If);
            When(run, back, AnimatorConditionMode.Greater, AnimatorConditionMode.If);
            When(back, run, AnimatorConditionMode.Greater, AnimatorConditionMode.IfNot);
            When(run, idle, AnimatorConditionMode.Less, null);
            When(back, idle, AnimatorConditionMode.Less, null);
            foreach (var pair in states)
            {
                if (Loops.Contains(pair.Key) || Holds.Contains(pair.Key)) continue;
                var toIdle = pair.Value.AddTransition(idle);
                toIdle.hasExitTime = true;
                toIdle.exitTime = 1f;
                toIdle.duration = 0.1f;
            }
            return controller;
        }

        static void When(AnimatorState from, AnimatorState to, AnimatorConditionMode speed, AnimatorConditionMode? backward)
        {
            var t = from.AddTransition(to);
            t.hasExitTime = false;
            t.duration = 0.15f;
            t.AddCondition(speed, RunFrom, "Speed");
            if (backward.HasValue) t.AddCondition(backward.Value, 0f, "Backward");
        }

        // 현재 FBX 클립을 다 쓰고, 뒤로 걷기 파라미터까지 있는 컨트롤러인지
        static bool ControllerUpToDate()
        {
            var controller = AssetDatabase.LoadAssetAtPath<AnimatorController>(ControllerPath);
            return controller != null
                && controller.parameters.Any(p => p.name == "Backward")
                && controller.layers[0].stateMachine.states.All(s => s.state.motion != null && AssetDatabase.GetAssetPath(s.state.motion) == Fbx);
        }

        static bool ReplaceInOpenScene(GameObject prefab)
        {
            var scene = SceneManager.GetActiveScene();
            var old = scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<Transform>(true))
                .FirstOrDefault(t => t.name == "P1_Character");
            if (old == null) return false;
            var instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab, scene);
            Undo.RegisterCreatedObjectUndo(instance, "플레이어 연결");
            instance.name = "P1_Character";
            instance.transform.SetParent(old.parent, false);
            instance.transform.SetSiblingIndex(old.GetSiblingIndex());
            instance.transform.localPosition = old.localPosition;
            instance.transform.localRotation = old.localRotation;
            instance.transform.localScale = old.localScale; // 부모(0.6, 1.5, 0.6) 배율을 상쇄해 전체 키 1.5 유지
            Undo.DestroyObjectImmediate(old.gameObject);
            EditorSceneManager.MarkSceneDirty(scene);
            return true;
        }
    }
}
