using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace N3.EditorTools
{
    /// <summary>
    /// 1-1 JSON(spawnPolicy.monsterReferences)의 planningType "melee"(근거리)는 Monster03, "ranged"(원거리)는 Monster02 로 쓰기 위한 준비. 메뉴: N3 > 몬스터
    /// 각 모델의 Unity_KR.txt 순서대로: Rig Generic + Create From This Model → 클립 8개를 5.Animation 으로 추출(Idle·Walk·Run 반복)
    /// → Animator Controller(Root Motion 끔) → URP/Lit 재질 → 프리팹 → 육안 확인용 씬 <모델>_AnimTest.unity(클립 폴더).
    /// 여러 번 실행해도 됩니다. 컨트롤러는 이미 있으면 그대로 두고(수동 수정 보존), 재질·프리팹·테스트 씬은 GUID를 유지한 채 다시 만듭니다.
    /// 웨이브 스폰·AI·피해 판정은 없습니다. 게임 코드는 Animator 파라미터만 바꾸면 됩니다:
    /// Speed(float, 유닛/초), Attack(trigger), Hit(trigger), Die(trigger) + DeathIndex(int 0/1, Death01/Death02).
    /// </summary>
    static class MonsterSetup
    {
        sealed class Kind
        {
            internal string Root, Name, Texture, Planning;
            internal float Scale, Walk, Run; // Walk·Run: Unity_KR.txt 의 기본 크기 이동 속도(유닛/초)
            internal string[] HitBones;
            internal string Folder => Root + "/" + Name + "_8Motions/" + Name;
            internal string Fbx => Folder + "/" + Name + ".fbx";
            internal string MaterialPath => Root + "/" + Name + "_" + Planning + ".mat";
            internal string PrefabPath => Root + "/Monster_" + Planning + ".prefab";
            internal string Map(string map) => Folder + "/Textures/" + Texture + "_" + map + ".jpg";
        }

        // 원본은 키 0.39·길이 1.0·폭 0.63. 몬스터는 플레이어(키 1.5)보다 커야 해서 4.5배 → 키 약 1.76·길이 4.5
        static readonly Kind Melee = new Kind
        {
            Root = "Assets/2.Model/Prefabs/Monster_3", Name = "Monster03", Texture = "M03", Planning = "Melee",
            Scale = 4.5f, Walk = 0.23f, Run = 0.66f, HitBones = new[] { "Maw", "Jaw" },
        };
        // 원본은 키 약 0.75·길이 약 1.0. 목이 길어 3배면 키 약 2.2·길이 약 3
        static readonly Kind Ranged = new Kind
        {
            Root = "Assets/2.Model/Prefabs/Monster_2", Name = "Monster02", Texture = "M02", Planning = "Ranged",
            Scale = 3f, Walk = 0.31f, Run = 1.05f, HitBones = new[] { "Neck0", "Neck1", "Neck2", "Neck3", "Neck4" },
        };
        const float WalkFrom = 0.05f;

        [MenuItem("N3/몬스터/1-1 근거리 몬스터 준비 (Monster03)", false, 200)]
        static void PrepareMelee() => Prepare(Melee);

        [MenuItem("N3/몬스터/1-1 원거리 몬스터 준비 (Monster02)", false, 201)]
        static void PrepareRanged() => Prepare(Ranged);

        static void Prepare(Kind kind)
        {
            var model = (ModelImporter)AssetImporter.GetAtPath(kind.Fbx);
            if (model == null)
            {
                Debug.LogError("몬스터 준비: " + kind.Fbx + " 이 없습니다.");
                return;
            }
            if (model.animationType != ModelImporterAnimationType.Generic || model.avatarSetup != ModelImporterAvatarSetup.CreateFromThisModel)
            {
                model.animationType = ModelImporterAnimationType.Generic;
                model.avatarSetup = ModelImporterAvatarSetup.CreateFromThisModel;
                model.SaveAndReimport();
            }
            SetTexture(kind.Map("normal"), t => t.textureType = TextureImporterType.NormalMap);
            SetTexture(kind.Map("metallic"), t => t.sRGBTexture = false);

            var clipFolder = AnimationClipExtractor.Extract(kind.Fbx);
            var controllerPath = clipFolder + "/" + kind.Name + ".controller";
            var controller = AssetDatabase.LoadAssetAtPath<AnimatorController>(controllerPath);
            var source = AssetDatabase.LoadAssetAtPath<GameObject>(kind.Fbx);
            if (controller == null) controller = BuildController(kind, controllerPath, clipFolder, source);

            var material = AssetDatabase.LoadAssetAtPath<Material>(kind.MaterialPath);
            if (material == null)
            {
                material = new Material(Shader.Find("Universal Render Pipeline/Lit"));
                AssetDatabase.CreateAsset(material, kind.MaterialPath);
            }
            material.SetTexture("_BaseMap", Load<Texture2D>(kind.Map("basecolor")));
            material.SetTexture("_BumpMap", Load<Texture2D>(kind.Map("normal")));
            material.SetTexture("_MetallicGlossMap", Load<Texture2D>(kind.Map("metallic")));
            material.EnableKeyword("_NORMALMAP");
            material.EnableKeyword("_METALLICSPECGLOSSMAP");
            // Roughness 맵은 Smoothness 반대값. URP/Lit 는 Metallic 맵 알파를 쓰는데 jpg 라 알파가 없어 고정값으로 둡니다.
            material.SetFloat("_Smoothness", 0.3f);
            EditorUtility.SetDirty(material);

            var instance = (GameObject)PrefabUtility.InstantiatePrefab(source);
            try
            {
                instance.name = "Monster_" + kind.Planning;
                instance.transform.localScale = Vector3.one * kind.Scale;
                var animator = instance.GetComponent<Animator>();
                if (animator == null) animator = instance.AddComponent<Animator>();
                animator.runtimeAnimatorController = controller;
                animator.applyRootMotion = false; // 이동은 AI(서버)가 제어
                foreach (var renderer in instance.GetComponentsInChildren<Renderer>(true))
                    renderer.sharedMaterials = Enumerable.Repeat(material, renderer.sharedMaterials.Length).ToArray();
                PrefabUtility.SaveAsPrefabAsset(instance, kind.PrefabPath);
            }
            finally
            {
                Object.DestroyImmediate(instance);
            }
            AssetDatabase.SaveAssets();
            var scenePath = clipFolder + "/" + kind.Name + "_AnimTest.unity";
            BuildPreviewScene(kind, scenePath);
            Debug.Log("몬스터 준비 완료: " + kind.PrefabPath + ", 컨트롤러 " + controllerPath + ", 테스트 씬 " + scenePath);
        }

        // 뒷줄: 클립 8개를 하나씩 반복 재생. 앞줄: 조작 패널로 컨트롤러 전환 확인. 열려 있는 씬은 건드리지 않게 추가로 열어 저장 후 닫음.
        static void BuildPreviewScene(Kind kind, string path)
        {
            // MonsterAnimPreview 는 N3.Client(!UNITY_SERVER) 에 있어 N3.Editor 가 직접 참조하지 않음
            var preview = System.Type.GetType("N3.Client.Testing.MonsterAnimPreview, N3.Client");
            if (preview == null)
            {
                Debug.LogError("테스트 씬: N3.Client 의 MonsterAnimPreview 를 찾지 못했습니다. 빌드 대상이 Dedicated Server 인지 확인하세요.");
                return;
            }
            for (int i = 0; i < SceneManager.sceneCount; i++)
            {
                var open = SceneManager.GetSceneAt(i).path;
                if (string.IsNullOrEmpty(open) || open == path)
                {
                    Debug.LogError("테스트 씬: Untitled 씬 또는 테스트 씬이 열려 있어 다시 만들 수 없습니다. 다른 씬을 열고 다시 실행하세요.");
                    return;
                }
            }

            var prefab = Load<GameObject>(kind.PrefabPath);
            var scale = kind.Scale;
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
            GameObject Add(string name, params System.Type[] components)
            {
                var go = new GameObject(name, components);
                SceneManager.MoveGameObjectToScene(go, scene);
                return go;
            }

            var cam = Add("Main Camera", typeof(Camera));
            cam.tag = "MainCamera";
            // 몬스터는 길이 약 1, 높이 약 0.4 로 작아서 4×2 로 모아 가까이서 봄
            cam.transform.position = new Vector3(0f, 1.9f, -4.6f) * scale;
            cam.transform.LookAt(new Vector3(0f, 0.2f, 0.3f) * scale);
            cam.GetComponent<Camera>().fieldOfView = 40f;
            var light = Add("Directional Light", typeof(Light));
            light.GetComponent<Light>().type = LightType.Directional;
            light.transform.rotation = Quaternion.Euler(50f, -30f, 0f);
            var ground = GameObject.CreatePrimitive(PrimitiveType.Plane);
            ground.name = "Ground";
            ground.transform.localScale = Vector3.one * scale;
            SceneManager.MoveGameObjectToScene(ground, scene);

            // (상태, 레이어, Speed). Walk·Run 은 Unity_KR.txt 기준 이동 속도를 넣어야 Idle 로 돌아가지 않음
            var rows = new (string state, int layer, float speed)[]
            {
                ("Spawn", 0, 0f), ("Idle", 0, 0f), ("Walk", 0, kind.Walk), ("Run", 0, kind.Run),
                ("Attack", 0, 0f), ("Hit", 1, 0f), ("Death01", 0, 0f), ("Death02", 0, 0f),
            };
            for (int i = 0; i < rows.Length; i++)
                Place(prefab, scene, preview, rows[i].state, new Vector3((i % 4 - 1.5f) * 1.4f, 0f, i < 4 ? 1.6f : 0f) * scale, rows[i].state, rows[i].layer, rows[i].speed);
            Place(prefab, scene, preview, "Control", new Vector3(0f, 0f, -1.6f) * scale, "", 0, 0f);

            EditorSceneManager.SaveScene(scene, path);
            EditorSceneManager.CloseScene(scene, true);
        }

        static void Place(GameObject prefab, Scene scene, System.Type preview, string name, Vector3 position, string state, int layer, float speed)
        {
            var go = (GameObject)PrefabUtility.InstantiatePrefab(prefab, scene);
            go.name = "Monster_" + name;
            // 모델 정면은 +Z (바인드 포즈에서 머리 Maw z +0.34, 꼬리 Tail4 z -0.39). 카메라(-Z) 쪽으로 돌림
            go.transform.SetPositionAndRotation(position, Quaternion.Euler(0f, 180f, 0f));
            var so = new SerializedObject(go.AddComponent(preview));
            so.FindProperty("state").stringValue = state;
            so.FindProperty("layer").intValue = layer;
            so.FindProperty("speed").floatValue = speed;
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        static AnimatorController BuildController(Kind kind, string path, string clipFolder, GameObject source)
        {
            var runFrom = (kind.Walk + kind.Run) * 0.5f; // 중간값에서 Walk↔Run 전환
            AnimationClip Clip(string name) => Load<AnimationClip>(clipFolder + "/" + name + ".anim");
            var controller = AnimatorController.CreateAnimatorControllerAtPath(path);
            controller.AddParameter("Speed", AnimatorControllerParameterType.Float);
            controller.AddParameter("Attack", AnimatorControllerParameterType.Trigger);
            controller.AddParameter("Hit", AnimatorControllerParameterType.Trigger);
            controller.AddParameter("Die", AnimatorControllerParameterType.Trigger);
            controller.AddParameter("DeathIndex", AnimatorControllerParameterType.Int);

            var body = controller.layers[0].stateMachine;
            var spawn = body.AddState("Spawn");
            spawn.motion = Clip("Spawn");
            body.defaultState = spawn; // JSON: spawn_warning → emerging → alive. 등장 연출 뒤 Idle
            var idle = body.AddState("Idle"); idle.motion = Clip("Idle");
            var walk = body.AddState("Walk"); walk.motion = Clip("Walk");
            var run = body.AddState("Run"); run.motion = Clip("Run");
            var attack = body.AddState("Attack"); attack.motion = Clip("Attack");
            var death01 = body.AddState("Death01"); death01.motion = Clip("Death01");
            var death02 = body.AddState("Death02"); death02.motion = Clip("Death02");

            AfterClip(spawn, idle);
            AfterClip(attack, idle);
            When(idle, walk, AnimatorConditionMode.Greater, WalkFrom);
            When(walk, idle, AnimatorConditionMode.Less, WalkFrom);
            When(walk, run, AnimatorConditionMode.Greater, runFrom);
            When(run, walk, AnimatorConditionMode.Less, runFrom);
            // 근접 시 이동을 멈추고 Attack (Unity_KR.txt: 두 모델 모두 0.45초에 판정·발사)
            foreach (var from in new[] { idle, walk, run })
            {
                var t = from.AddTransition(attack);
                t.hasExitTime = false;
                t.duration = 0.05f;
                t.AddCondition(AnimatorConditionMode.If, 0, "Attack");
            }
            // 사망은 두 클립 중 하나, 마지막 자세 유지(나가는 전환 없음) 후 풀 반환
            Die(body, death01, 0);
            Die(body, death02, 1);

            // Hit 는 전신 클립이라 이동·공격을 끊지 않게 머리(목) 본만 마스크한 레이어에서 재생 (Unity_KR.txt 권장)
            var mask = new AvatarMask { name = kind.Name + "_HitMask" };
            var bones = source.GetComponentsInChildren<Transform>(true);
            mask.transformCount = bones.Length;
            for (int i = 0; i < bones.Length; i++)
            {
                mask.SetTransformPath(i, AnimationUtility.CalculateTransformPath(bones[i], source.transform));
                mask.SetTransformActive(i, kind.HitBones.Contains(bones[i].name));
            }
            AssetDatabase.AddObjectToAsset(mask, controller);
            controller.AddLayer("Hit");
            var layers = controller.layers;
            layers[1].defaultWeight = 1f;
            layers[1].avatarMask = mask;
            var hitMachine = layers[1].stateMachine;
            var empty = hitMachine.AddState("Empty");
            hitMachine.defaultState = empty;
            empty.writeDefaultValues = false; // 빈 상태가 머리를 기본 자세로 덮지 않게
            var hit = hitMachine.AddState("Hit"); hit.motion = Clip("Hit");
            var toHit = hitMachine.AddAnyStateTransition(hit);
            toHit.hasExitTime = false;
            toHit.duration = 0f;
            toHit.AddCondition(AnimatorConditionMode.If, 0, "Hit");
            AfterClip(hit, empty);
            controller.layers = layers;
            return controller;
        }

        static void AfterClip(AnimatorState from, AnimatorState to)
        {
            var t = from.AddTransition(to);
            t.hasExitTime = true;
            t.exitTime = 1f;
            t.duration = 0.1f;
        }

        static void When(AnimatorState from, AnimatorState to, AnimatorConditionMode mode, float threshold)
        {
            var t = from.AddTransition(to);
            t.hasExitTime = false;
            t.duration = 0.15f;
            t.AddCondition(mode, threshold, "Speed");
        }

        static void Die(AnimatorStateMachine machine, AnimatorState death, int index)
        {
            var t = machine.AddAnyStateTransition(death);
            t.hasExitTime = false;
            t.duration = 0.05f;
            t.canTransitionToSelf = false;
            t.AddCondition(AnimatorConditionMode.If, 0, "Die");
            t.AddCondition(AnimatorConditionMode.Equals, index, "DeathIndex");
        }

        internal static void SetTexture(string path, System.Action<TextureImporter> change)
        {
            var importer = (TextureImporter)AssetImporter.GetAtPath(path);
            if (importer == null) return;
            change(importer);
            importer.SaveAndReimport();
        }

        static T Load<T>(string path) where T : Object => AssetDatabase.LoadAssetAtPath<T>(path);
    }
}
