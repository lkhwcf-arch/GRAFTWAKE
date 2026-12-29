using System.Collections.Generic;
using System.Linq;
using N3.Shared.Characters;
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
    /// 장비 추가본(GRAFTWAKE_Player_Equipment/Player_Equipment.fbx)이 있으면 칼집·칼·라이플·샷건을 같은 이름 뼈에 붙이고 Equip_*.mat(URP Lit)을 만듭니다.
    /// 게임 코드는 Speed(float, 유닛/초)만 바꾸면 대기 ↔ 01_Run 이 바뀌고(재생 속도도 따라감), 나머지는 Animator.CrossFade("클립 이름") 으로 재생합니다. 08_* 는 상체 레이어에만 있습니다.
    /// </summary>
    [InitializeOnLoad]
    static class PlayerSetup
    {
        // 프리팹이 없거나 현재 FBX 를 쓰지 않으면(FBX 교체) 컴파일 직후 한 번 자동 실행. 메뉴를 따로 누르지 않아도 되게
        static PlayerSetup() => EditorApplication.delayCall += () =>
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || BuildPipeline.isBuildingPlayer) return;
            if (AssetImporter.GetAtPath(Fbx) == null) return;
            if (AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath) != null && ControllerUpToDate())
            {
                var dependencies = AssetDatabase.GetDependencies(PrefabPath, true);
                if (dependencies.Contains(Fbx) && (AssetImporter.GetAtPath(EquipFbx) == null || dependencies.Contains(EquipFbx))) return;
            }
            Connect();
        };

        const string Folder = "Assets/2.Model/Prefabs/Player_Character";
        const string Fbx = Folder + "/GRAFTWAKE_Player_WithSkin_Animations_Fixed.fbx";
        const string MaterialPath = Folder + "/P1.mat";
        const string PrefabPath = Folder + "/Player_Character.prefab";
        const string ControllerPath = "Assets/5.Animation/Player_Animation/Player.controller";
        const string IdleClip = "05_Idle", RunClip = "01_Run";
        const float RunFrom = 0.1f;
        // 키 1.5 일 때 클립을 1배로 재생하면 디딘 발이 뒤로 밀리는 속도(유닛/초). 클립이 바뀌면 다시 재야 함
        const float RunStride = 2.4f, BackStride = 2.1f;
        // 3초짜리 무기별 대기(05_*)와 이동(Run·Sprint)만 반복. 장전·사격·피격은 한 번 재생 후 든 무기의 대기 자세, 사망·다운은 마지막 자세 유지
        static readonly string[] Loops = { "01_Run", "03_Sprint", "04_BackReload", "05_Idle", "05_Blade", "05_Rifle", "05_Shotgun" };
        // 뒤로 걷기 전용 클립이 없어 뒤로 걸으며 장전하는 04_BackReload 를 씀 (팔은 장전 동작). shortcut: 순수 뒷걸음 클립이 오면 교체
        const string BackClip = "04_BackReload";
        static readonly string[] Holds = { "10_Death", "10_Down" };
        // 06_Rifle·06_Shotgun 은 아직 재생 금지: 이 두 클립만 Armature 가 회전 -90·배율 100 이라 캐릭터가 T-pose 로 약 100배 커지고, 움직임 없이 한 자세다.
        // 반동은 PlayerWeapons.Recoil 이 총을 직접 움직여 대신한다. GH 가 다시 bake 하면 사격에 연결
        const string ReloadClip = "02_Reload";

        // GH 장비 추가본: 같은 mixamorig 뼈대(바인드 포즈 동일)에 칼집+칼(RightUpLeg), 라이플(Hips), 샷건(끈까지 스킨) 을 얹은 FBX
        const string EquipFolder = Folder + "/GRAFTWAKE_Player_Equipment";
        const string EquipFbx = EquipFolder + "/Player_Equipment.fbx";
        // FBX 안 재질 연결 기준 (텍스처 파일 이름과 무기가 엇갈림: 라이플 = fac96625…, 샷건 = tactical_rifle…)
        static readonly (string mesh, string material, string texture)[] EquipMaterials =
        {
            ("Knife_Visual", "Equip_Knife", "tactical_knife_3d_model"),
            ("Sheath_Visual", "Equip_Knife", "tactical_knife_3d_model"),
            ("Rifle_Visual", "Equip_Rifle", "fac96625-047c-45a3-bbb0-2ee27e0961c1"),
            ("Shotgun_Visual", "Equip_Shotgun", "tactical_rifle_3d_model"),
        };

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
            var clips = model.clipAnimations.Length > 0 ? model.clipAnimations : model.defaultClipAnimations;
            foreach (var clip in clips) clip.loopTime = Loops.Contains(clip.name);
            model.clipAnimations = clips;
            model.SaveAndReimport();
            var source = AssetDatabase.LoadAssetAtPath<GameObject>(Fbx);

            var controller = AssetDatabase.LoadAssetAtPath<AnimatorController>(ControllerPath);
            // FBX 가 바뀌면 예전 클립 참조가 빈 칸이 되므로 다시 만듦
            if (controller == null || !ControllerUpToDate()) controller = BuildController();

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
                AttachEquipment(instance);
                ConfigureWeapons(instance);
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

        // 장비 메시를 플레이어 뼈에 옮김. 뼈 이름·바인드 포즈가 같아 뼈 기준 위치를 그대로 쓰고, 샷건 스킨은 같은 이름 뼈로 다시 연결
        static void AttachEquipment(GameObject player)
        {
            var model = (ModelImporter)AssetImporter.GetAtPath(EquipFbx);
            if (model == null) return;
            if (model.importAnimation || model.avatarSetup != ModelImporterAvatarSetup.NoAvatar || model.materialImportMode != ModelImporterMaterialImportMode.None || !model.isReadable)
            {
                model.importAnimation = false;
                model.isReadable = true; // PlayerWeapons 가 실행 중 샷건 메시를 총·끈으로 나눔
                model.animationType = ModelImporterAnimationType.Generic;
                model.avatarSetup = ModelImporterAvatarSetup.NoAvatar;
                model.materialImportMode = ModelImporterMaterialImportMode.None; // 재질은 아래에서 URP Lit 로 만듦
                model.SaveAndReimport();
            }

            var bones = player.GetComponentsInChildren<Transform>(true).GroupBy(t => t.name).ToDictionary(g => g.Key, g => g.First());
            var equipment = Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>(EquipFbx));
            try
            {
                foreach (var renderer in equipment.GetComponentsInChildren<Renderer>(true))
                {
                    var entry = EquipMaterials.FirstOrDefault(e => e.mesh == renderer.name);
                    if (entry.mesh != null) renderer.sharedMaterials = Enumerable.Repeat(EquipMaterial(entry.material, entry.texture), renderer.sharedMaterials.Length).ToArray();
                }
                foreach (var skin in equipment.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                {
                    var missing = skin.bones.Where(b => b != null && !bones.ContainsKey(b.name)).Select(b => b.name).ToArray();
                    if (missing.Length > 0)
                    {
                        Debug.LogError("장비 연결: " + skin.name + " 의 뼈가 플레이어에 없습니다: " + string.Join(", ", missing));
                        continue;
                    }
                    skin.bones = skin.bones.Select(b => b == null ? null : bones[b.name]).ToArray();
                    if (skin.rootBone != null) skin.rootBone = bones[skin.rootBone.name];
                    skin.transform.SetParent(player.transform, false);
                }
                // 뼈에 바로 붙은 고정 장비(칼집·라이플). 칼은 칼집 자식이라 같이 옮겨짐
                foreach (var filter in equipment.GetComponentsInChildren<MeshFilter>(true))
                {
                    var parent = filter.transform.parent;
                    if (parent == null || parent.GetComponent<MeshFilter>() != null || !bones.TryGetValue(parent.name, out var bone)) continue;
                    filter.transform.SetParent(bone, false);
                    if (filter.name != "Sheath_Visual") continue;
                    filter.transform.localScale *= KnifeScale; // 칼은 칼집 자식이라 같이 커짐
                    filter.transform.position -= player.transform.right * SheathInset;
                }
            }
            finally
            {
                Object.DestroyImmediate(equipment);
            }
        }

        // 무기 기준점: FBX 메시 좌표(Player_Equipment.fbx). 메시 단면을 잘라 잡은 값 — 총구/칼끝 방향(forward), 위(up, 칼은 날 방향),
        // 오른손 손잡이 중심(grip), 왼손 핸드가드 중심(fore)·개머리판 끝(butt)(총만), 손잡이 기울기(rake, 아래쪽이 뒤로).
        // bboxMin/Max 는 Unity 메시와 축·배율을 맞추는 데 씀
        sealed class WeaponSpec
        {
            public string kind, mesh, hold;
            public Vector3 grip, forward, up, bboxMin, bboxMax;
            public Vector3? fore, butt;
            public float rake;
        }

        static readonly WeaponSpec[] Weapons =
        {
            new WeaponSpec { kind = "Blade", mesh = "Knife_Visual", hold = "05_Blade", grip = new Vector3(0.005f, 0f, 0f), forward = Vector3.left, up = Vector3.down,
                bboxMin = new Vector3(-0.894f, -0.065f, -0.025f), bboxMax = new Vector3(0.106f, 0.066f, 0.025f) },
            new WeaponSpec { kind = "Rifle", mesh = "Rifle_Visual", hold = "05_Rifle", grip = new Vector3(0.19f, 0f, 0.10f), fore = new Vector3(-0.15f, 0f, 0.28f),
                butt = new Vector3(0.5f, 0f, 0.21f), rake = 15f, forward = Vector3.left, up = Vector3.forward, bboxMin = new Vector3(-0.5f, -0.049f, 0f), bboxMax = new Vector3(0.5f, 0.049f, 0.32f) },
            // 05_Shotgun 은 팔이 뒤틀려 있어 라이플 대기 자세로 듦
            new WeaponSpec { kind = "Shotgun", mesh = "Shotgun_Visual", hold = "05_Rifle", grip = new Vector3(0f, -0.25f, 0.06f), fore = new Vector3(0.086f, 0.09f, 0.068f),
                butt = new Vector3(0.035f, -0.5f, 0.055f), rake = 15f, forward = Vector3.up, up = Vector3.right, bboxMin = new Vector3(-0.152f, -0.5f, -0.519f), bboxMax = new Vector3(0.147f, 0.5f, 0.113f) },
        };
        const string ShotgunBone = "mixamorig:Spine2", HandBone = "mixamorig:RightHand", ChestBone = "mixamorig:Spine2";
        // GH 원본 칼은 키의 약 13% 라 손에 들면 작아 보임. 칼집째 키움(칼집이 넓적다리 길이의 약 80%)
        const float KnifeScale = 1.4f;
        // 칼집이 오른쪽 허벅지에서 떠 있어 몸 안쪽으로 옮기는 거리 (캐릭터 키 1 기준, 더 옮기면 다리 보호대에 닿음)
        const float SheathInset = 0.012f;
        // 손에 든 칼만 더 키움(꺼낼 때 0.15초 동안 커짐). 칼집까지 더 키우면 넓적다리보다 길어짐. shortcut: GH 가 큰 칼·칼집을 주면 1 로
        const float KnifeInHand = 1.25f;
        // 손목을 편 채 칼끝이 앞을 향하도록 칼을 주먹 안에서 앞으로(손가락 방향) 기울이는 각도
        const float KnifeTilt = 60f;
        // GH 원본 샷건은 길이가 키의 39%(사람 기준 약 70cm)라 작음. 등에 멨을 때와 들었을 때 모두 키움(약 83cm, 핸드가드 굵기가 라이플과 비슷해 왼손이 감김). 등에서는 ShotgunPivot 쪽이 제자리.
        // shortcut: 어깨끈은 몸 메시에 남아 그대로라 총만 커짐, GH 가 큰 샷건을 주면 1 로
        const float ShotgunScale = 1.2f;
        static readonly Vector3 ShotgunPivot = new Vector3(0.03f, -0.2f, 0.06f);
        // 개머리판 자리(오른쪽 어깨 앞): 쇄골 시작(RightShoulder)→어깨 관절(RightArm) 50% 지점에서 앞으로 손 폭의 90%
        const float ShoulderPocket = 0.5f, ShoulderForward = 0.9f;
        // 무기를 든 동안 상체(Spine1 부터 위, 팔·손가락 포함)만 대기 자세로 덮어쓰는 레이어. 다리는 Run·뒤로 걷기 그대로
        const string ArmsLayer = "Arms";
        // 칼 베기: Mixamo 뼈대 그대로인 FBX. 뼈 경로에 Armature 가 없어 플레이어용 클립(SwingClipPath)으로 옮겨 씀
        const string SwingFbx = "Assets/5.Animation/Player_Animation/GW_SwordSlash.fbx", SwingClipPath = "Assets/5.Animation/Player_Animation/Blade_Swing.anim";
        const string ArmsMaskPath = "Assets/5.Animation/Player_Animation/Player_Arms.mask";

        // PlayerWeapons(N3.Client) 를 붙이고 무기별 손 위치·꺼내기/넣기 교체 시점을 채움.
        // 칼: 05_Blade 첫 프레임에서 HandGrip 으로 주먹 쥔 오른손에. 총: 가슴(Spine2)에 붙여 개머리판을 오른쪽 어깨에 대고, 양손은 실행 중 IK.
        // 교체 시점: 08 클립에서 손이 장비 자리에 가장 가까운 순간
        static void ConfigureWeapons(GameObject player)
        {
            // 에디터 어셈블리는 N3.Client 를 참조하지 않음(서버 빌드 대상일 때 N3.Client 가 빠짐) → 이름으로 찾음
            var type = System.Type.GetType("N3.Client.Testing.PlayerWeapons, N3.Client");
            if (type == null)
            {
                Debug.LogWarning("무기 설정: PlayerWeapons 를 찾지 못했습니다 (서버 빌드 대상이면 클라이언트 코드가 빠짐). 무기 꺼내기 없이 진행합니다.");
                return;
            }
            var clips = AssetDatabase.LoadAllAssetsAtPath(Fbx).OfType<AnimationClip>().GroupBy(c => c.name).ToDictionary(g => g.Key, g => g.First());
            var bones = Bones(player);
            if (!bones.ContainsKey(HandBone) || !bones.ContainsKey(ChestBone)) return;
            var component = player.GetComponent(type) ?? player.AddComponent(type);
            var serialized = new SerializedObject(component);
            serialized.FindProperty("animator").objectReferenceValue = player.GetComponent<Animator>();
            serialized.FindProperty("shotgunSkin").objectReferenceValue = bones.TryGetValue("Shotgun_Visual", out var shotgun) ? shotgun.GetComponent<SkinnedMeshRenderer>() : null;
            serialized.FindProperty("shotgunBone").stringValue = ShotgunBone;
            var slots = serialized.FindProperty("slots");
            slots.arraySize = Weapons.Length;

            var probe = Object.Instantiate(player); // 포즈를 샘플링할 복사본. 프리팹에 들어갈 원본은 기본 자세 유지
            float flip = -1f; // Unity 는 FBX 를 X 반전해 가져옴. 칼 상자로 확인
            try
            {
                var probeBones = Bones(probe);
                for (int i = 0; i < Weapons.Length; i++)
                {
                    var spec = Weapons[i];
                    var slot = slots.GetArrayElementAtIndex(i);
                    slot.FindPropertyRelative("kind").enumValueIndex = i + 1;
                    slot.FindPropertyRelative("item").objectReferenceValue = spec.kind != "Shotgun" && bones.TryGetValue(spec.mesh, out var item) ? item : null;
                    var grip = Grip(spec, probe, probeBones, clips, ref flip);
                    if (!grip.ok)
                    {
                        Debug.LogWarning("무기 설정: " + spec.kind + " 손 위치를 계산하지 못했습니다 — " + grip.report);
                        continue;
                    }
                    // 칼은 오른손에, 총은 가슴(Spine2)에 붙고 양손이 IK 로 총을 쥠
                    slot.FindPropertyRelative("hand").objectReferenceValue = bones[grip.parent];
                    slot.FindPropertyRelative("gripPosition").vector3Value = grip.position;
                    slot.FindPropertyRelative("gripRotation").quaternionValue = grip.rotation;
                    slot.FindPropertyRelative("gripScale").vector3Value = grip.scale;
                    slot.FindPropertyRelative("drawSwap").floatValue = grip.draw;
                    slot.FindPropertyRelative("stowSwap").floatValue = grip.stow;
                    slot.FindPropertyRelative("chest").quaternionValue = grip.chest;
                    slot.FindPropertyRelative("head").quaternionValue = grip.head;
                    if (spec.kind == "Shotgun")
                    {
                        serialized.FindProperty("shotgunScale").floatValue = ShotgunScale;
                        serialized.FindProperty("shotgunPivot").vector3Value = grip.pivot;
                    }
                    slot.FindPropertyRelative("twoHanded").boolValue = grip.twoHanded;
                    slot.FindPropertyRelative("rightPoint").vector3Value = grip.rightPoint;
                    slot.FindPropertyRelative("rightAcross").vector3Value = grip.rightAcross;
                    slot.FindPropertyRelative("rightStraight").vector3Value = grip.rightStraight;
                    slot.FindPropertyRelative("leftPoint").vector3Value = grip.leftPoint;
                    slot.FindPropertyRelative("leftAcross").vector3Value = grip.leftAcross;
                    slot.FindPropertyRelative("leftStraight").vector3Value = grip.leftStraight;
                    Debug.Log("무기 설정: " + spec.kind + " — " + grip.report);
                }
            }
            finally
            {
                Object.DestroyImmediate(probe);
            }
            ConfigureSwing(serialized);
            serialized.ApplyModifiedPropertiesWithoutUndo();
        }

        static AnimationClip SwingSource() =>
            AssetDatabase.LoadAllAssetsAtPath(SwingFbx).OfType<AnimationClip>().FirstOrDefault(c => !c.name.StartsWith("__preview__"));

        // 베기 클립의 상체 방향(캐릭터 기준)을 프레임마다 저장. 골반은 이동 동작이 움직이므로 상체 레이어 클립만으로는 방향이 나오지 않음
        static void ConfigureSwing(SerializedObject weapons)
        {
            var clip = SwingSource();
            if (clip == null) return;
            var probe = Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>(SwingFbx), Vector3.zero, Quaternion.identity);
            try
            {
                var chest = Bones(probe)[ChestBone];
                var poses = weapons.FindProperty("swingChest");
                poses.arraySize = Mathf.RoundToInt(clip.length * clip.frameRate) + 1;
                for (int i = 0; i < poses.arraySize; i++)
                {
                    clip.SampleAnimation(probe, i / clip.frameRate);
                    poses.GetArrayElementAtIndex(i).quaternionValue = chest.rotation;
                }
            }
            finally
            {
                Object.DestroyImmediate(probe);
            }
        }

        // 상체 레이어에 베기 상태를 더함. 재생 위치는 PlayerWeapons 가 SwingTime 으로 정함 (판정 시간에 맞춰 빠르기가 바뀜)
        static void AddSwing(AnimatorController controller)
        {
            var source = SwingSource();
            if (source == null) return;
            var clip = AssetDatabase.LoadAssetAtPath<AnimationClip>(SwingClipPath);
            if (clip == null) AssetDatabase.CreateAsset(clip = new AnimationClip(), SwingClipPath);
            clip.ClearCurves();
            clip.frameRate = source.frameRate;
            var bindings = AnimationUtility.GetCurveBindings(source);
            for (int i = 0; i < bindings.Length; i++)
            {
                var binding = bindings[i];
                // 뼈 길이는 플레이어 것을 쓰므로 회전만, 상체(ArmsMask 와 같은 범위)만
                if (!binding.propertyName.StartsWith("m_LocalRotation") || !binding.path.Split('/').Contains("mixamorig:Spine1")) continue;
                var moved = binding;
                moved.path = "Armature/" + binding.path;
                AnimationUtility.SetEditorCurve(clip, moved, AnimationUtility.GetEditorCurve(source, binding));
            }
            clip.EnsureQuaternionContinuity();
            EditorUtility.SetDirty(clip);

            if (controller.parameters.All(p => p.name != "SwingTime")) controller.AddParameter("SwingTime", AnimatorControllerParameterType.Float);
            var arms = controller.layers.First(l => l.name == ArmsLayer).stateMachine;
            var state = arms.states.Select(s => s.state).FirstOrDefault(s => s.name == "Blade_Swing") ?? AddState(arms, "Blade_Swing", clip);
            state.motion = clip;
            state.timeParameter = "SwingTime";
            state.timeParameterActive = true;
            EditorUtility.SetDirty(controller);
        }

        static Dictionary<string, Transform> Bones(GameObject root) =>
            root.GetComponentsInChildren<Transform>(true).GroupBy(t => t.name).ToDictionary(g => g.Key, g => g.First());

        sealed class GripResult
        {
            public bool ok, twoHanded;
            public string report = "", parent;
            public Vector3 position, scale = Vector3.one;
            public Quaternion rotation = Quaternion.identity, chest = Quaternion.identity, head = Quaternion.identity;
            public float draw = 0.5f, stow = 0.5f;
            public Vector3 rightPoint, rightAcross, rightStraight, leftPoint, leftAcross, leftStraight, pivot;
        }

        static GripResult Grip(WeaponSpec spec, GameObject probe, Dictionary<string, Transform> bones, Dictionary<string, AnimationClip> clips, ref float preferFlip)
        {
            var result = new GripResult();
            if (!bones.TryGetValue(spec.mesh, out var visual) || !bones.TryGetValue(HandBone, out var hand) || !bones.TryGetValue(ChestBone, out var chest)
                || !bones.TryGetValue("mixamorig:Head", out var head)
                || !bones.TryGetValue("mixamorig:RightShoulder", out var clavicle) || !bones.TryGetValue("mixamorig:RightArm", out var shoulder))
            {
                result.report = spec.mesh + " 또는 손·가슴·어깨 뼈 없음";
                return result;
            }
            // item: 실행 중 옮겨질 물체의 좌표계. 샷건은 Spine2 에 붙는 총 메시(= Spine2 좌표, 정점은 바인드 포즈로 구움)
            Transform item;
            Mesh mesh;
            Matrix4x4 toItem = Matrix4x4.identity;
            if (spec.kind == "Shotgun")
            {
                var skin = visual.GetComponent<SkinnedMeshRenderer>();
                int bone = skin == null ? -1 : System.Array.FindIndex(skin.bones, b => b != null && b.name == ShotgunBone);
                if (bone < 0)
                {
                    result.report = "샷건 스킨 또는 " + ShotgunBone + " 없음";
                    return result;
                }
                item = skin.bones[bone];
                mesh = skin.sharedMesh;
                toItem = mesh.bindposes[bone];
            }
            else
            {
                item = visual;
                mesh = visual.GetComponent<MeshFilter>()?.sharedMesh;
            }
            if (mesh == null || !MeshFrame(spec, mesh.bounds, preferFlip, out var meshScale, out var flipX))
            {
                result.report = "Unity 메시와 FBX 기준 상자가 맞지 않음 (축이 바뀌었을 수 있음)";
                return result;
            }
            preferFlip = flipX; // 칼(앞뒤가 다른 상자)로 정한 X 반전을 대칭 상자인 총에도 씀
            Vector3 Point(Vector3 p) => toItem.MultiplyPoint3x4(new Vector3(p.x * flipX, p.y, p.z) * meshScale);
            Vector3 Direction(Vector3 d) => toItem.MultiplyVector(new Vector3(d.x * flipX, d.y, d.z)).normalized;

            if (!clips.TryGetValue(spec.hold, out var holdClip))
            {
                result.report = spec.hold + " 클립 없음";
                return result;
            }
            holdClip.SampleAnimation(probe, 0f);
            // 조준 자세의 가슴·머리 방향. 실행 중 다리가 무엇을 하든 이 방향을 지킴
            result.chest = Quaternion.Inverse(probe.transform.rotation) * chest.rotation;
            result.head = Quaternion.Inverse(probe.transform.rotation) * head.rotation;
            // 클립 손가락 자세와 상관없이 PlayerWeapons 와 같은 주먹으로 쥐고 계산
            var rightHand = new HandGrip(hand, true);
            rightHand.CurlFist(1f);
            if (!rightHand.Fist(out var right, out var across, out var fingers))
            {
                result.report = "오른손 손가락 뼈 없음";
                return result;
            }
            float itemScale = item.lossyScale.x * (spec.kind == "Blade" ? KnifeInHand : spec.kind == "Shotgun" ? ShotgunScale : 1f);
            Transform parent;
            Quaternion world;
            Vector3 origin;
            if (spec.butt.HasValue && spec.fore.HasValue)
            {
                // 총: 개머리판 끝을 오른쪽 어깨 앞에 대고 총구는 캐릭터 정면, 위는 하늘. 양손은 실행 중 IK 로 손잡이·핸드가드를 쥠
                var front = probe.transform.forward;
                var pocket = Vector3.Lerp(clavicle.position, shoulder.position, ShoulderPocket) + front * (ShoulderForward * across.magnitude);
                world = Quaternion.LookRotation(front, probe.transform.up) * Quaternion.Inverse(Quaternion.LookRotation(Direction(spec.forward), Direction(spec.up)));
                origin = pocket - world * (Point(spec.butt.Value) * itemScale);
                parent = chest;
                var gunForward = Direction(spec.forward);
                var gunUp = Direction(spec.up);
                var gunRight = Vector3.Cross(gunUp, gunForward);
                // 오른손: 주먹 축(검지 쪽)이 손잡이 위쪽(아래가 뒤로 rake° 기울어 위가 앞), 손가락은 총구 방향으로 감쌈
                result.rightPoint = Point(spec.grip);
                result.rightAcross = Quaternion.AngleAxis(spec.rake, gunRight) * gunUp;
                result.rightStraight = gunForward;
                // 왼손: 핸드가드 아래에서 받침 — 주먹 축(검지 쪽)이 총구 방향, 손가락은 총 오른쪽으로 감쌈(손바닥이 위)
                result.leftPoint = Point(spec.fore.Value);
                result.leftAcross = gunForward;
                result.leftStraight = gunRight;
                result.twoHanded = true;
                var leftArm = bones.TryGetValue("mixamorig:LeftArm", out var la) ? la : null;
                var rightGripWorld = origin + world * (result.rightPoint * itemScale);
                var leftGripWorld = origin + world * (result.leftPoint * itemScale);
                result.report = "어깨-오른손잡이 " + (rightGripWorld - shoulder.position).magnitude.ToString("0.000")
                    + ", 왼어깨-핸드가드 " + (leftArm != null ? (leftGripWorld - leftArm.position).magnitude.ToString("0.000") : "?")
                    + ", 팔 길이 " + ArmLength(hand).ToString("0.000");
            }
            else
            {
                // 칼: 바로 쥐기 — 칼끝은 주먹의 검지 쪽, 날은 손가락 방향. 칼집에서 잡을 때도 같은 방향
                result.rightPoint = Point(spec.grip);
                result.rightAcross = Direction(spec.forward);
                result.rightStraight = Direction(spec.up);
                var tilt = Quaternion.AngleAxis(KnifeTilt, Vector3.Cross(across, fingers));
                world = Quaternion.LookRotation(tilt * across, tilt * fingers) * Quaternion.Inverse(Quaternion.LookRotation(Direction(spec.forward), Direction(spec.up)));
                origin = right - world * (Point(spec.grip) * itemScale);
                parent = hand;
            }
            // 총구(칼끝)가 캐릭터 앞(+Z)을 향하는지: 1 에 가까울수록 정면
            result.report += (result.report.Length > 0 ? ", " : "") + "X반전 " + flipX + ", 정면 " + Vector3.Dot(world * Direction(spec.forward), probe.transform.forward).ToString("0.00");
            result.parent = parent.name;
            result.position = parent.InverseTransformPoint(origin);
            result.rotation = Quaternion.Inverse(parent.rotation) * world;
            result.scale = Vector3.one * (itemScale / parent.lossyScale.x);

            var stowedGrip = Point(spec.grip);
            if (spec.kind == "Shotgun")
            {
                result.pivot = Point(ShotgunPivot);
                stowedGrip = Vector3.LerpUnclamped(result.pivot, stowedGrip, ShotgunScale);
            }
            // 꺼내기·넣기: 오른손 주먹이 장비 손잡이에 가장 가까운 순간에 옮김
            result.draw = Closest(clips, "08_" + spec.kind + "_Draw", probe, bones, item, stowedGrip, out var drawGap);
            result.stow = Closest(clips, "08_" + spec.kind + "_Stow", probe, bones, item, stowedGrip, out var stowGap);
            result.report += ", 교체 시점 꺼내기 " + result.draw.ToString("0.00") + "(손-손잡이 " + drawGap.ToString("0.000")
                + ") 넣기 " + result.stow.ToString("0.00") + "(" + stowGap.ToString("0.000") + "), 손 폭 " + across.magnitude.ToString("0.000");
            result.ok = true;
            return result;
        }

        static float ArmLength(Transform hand) =>
            (hand.parent.position - hand.parent.parent.position).magnitude + (hand.position - hand.parent.position).magnitude;

        // FBX 메시 좌표 → Unity 메시 좌표: 같은 배율 + X 반전(오른손→왼손 좌표계). 중심이 맞는 쪽을 고름
        static bool MeshFrame(WeaponSpec spec, Bounds bounds, float preferFlip, out float meshScale, out float flipX)
        {
            var size = spec.bboxMax - spec.bboxMin;
            var center = (spec.bboxMax + spec.bboxMin) * 0.5f;
            meshScale = bounds.size.magnitude / size.magnitude;
            flipX = -1f;
            for (int axis = 0; axis < 3; axis++)
                if (Mathf.Abs(bounds.size[axis] - size[axis] * meshScale) > 0.05f * bounds.size.magnitude) return false;
            foreach (var flip in new[] { preferFlip, -preferFlip })
            {
                var expected = new Vector3(center.x * flip, center.y, center.z) * meshScale;
                if ((expected - bounds.center).magnitude <= 0.05f * bounds.size.magnitude)
                {
                    flipX = flip;
                    return true;
                }
            }
            return false;
        }

        static float Closest(Dictionary<string, AnimationClip> clips, string name, GameObject probe, Dictionary<string, Transform> bones,
            Transform item, Vector3 itemGrip, out float gap)
        {
            gap = -1f;
            if (!clips.TryGetValue(name, out var clip) || clip.length <= 0f) return 0.5f;
            float best = 0.5f;
            const int Steps = 60;
            for (int s = 0; s <= Steps; s++)
            {
                float t = s / (float)Steps;
                clip.SampleAnimation(probe, t * clip.length);
                var grip = new HandGrip(bones[HandBone], true);
                grip.CurlFist(1f);
                if (!grip.Fist(out var palm, out _, out _)) break;
                float distance = (palm - item.TransformPoint(itemGrip)).magnitude;
                if (gap < 0f || distance < gap)
                {
                    gap = distance;
                    best = t;
                }
            }
            return best;
        }

        static Material EquipMaterial(string name, string texture)
        {
            var path = EquipFolder + "/" + name + ".mat";
            var material = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (material != null) return material;
            var textures = EquipFolder + "/Textures/" + texture;
            MonsterSetup.SetTexture(textures + "_normal.jpg", t => t.textureType = TextureImporterType.NormalMap);
            MonsterSetup.SetTexture(textures + "_metallic.jpg", t => t.sRGBTexture = false);
            material = new Material(Shader.Find("Universal Render Pipeline/Lit"));
            material.SetTexture("_BaseMap", AssetDatabase.LoadAssetAtPath<Texture2D>(textures + "_basecolor.jpg"));
            material.SetTexture("_BumpMap", AssetDatabase.LoadAssetAtPath<Texture2D>(textures + "_normal.jpg"));
            material.SetTexture("_MetallicGlossMap", AssetDatabase.LoadAssetAtPath<Texture2D>(textures + "_metallic.jpg"));
            material.EnableKeyword("_NORMALMAP");
            material.EnableKeyword("_METALLICSPECGLOSSMAP");
            // shortcut: roughness 맵 미사용 (URP Lit 는 Metallic 맵 알파를 smoothness 로 씀, jpg 라 알파 없음). 필요하면 metallic+smoothness 합친 png 로 교체
            material.SetFloat("_Smoothness", 0.4f);
            AssetDatabase.CreateAsset(material, path);
            return material;
        }

        // 다시 만들 때도 같은 파일을 비우고 채워 GUID 와 프리팹 연결을 지킴
        static AnimatorController BuildController()
        {
            var clips = AssetDatabase.LoadAllAssetsAtPath(Fbx).OfType<AnimationClip>()
                .Where(c => !c.name.StartsWith("__preview__")).OrderBy(c => c.name).ToDictionary(c => c.name);
            var controller = AssetDatabase.LoadAssetAtPath<AnimatorController>(ControllerPath);
            if (controller == null) controller = AnimatorController.CreateAnimatorControllerAtPath(ControllerPath);
            foreach (var part in AssetDatabase.LoadAllAssetsAtPath(ControllerPath))
                if (part != null && part != controller) Object.DestroyImmediate(part, true);
            controller.parameters = new AnimatorControllerParameter[0];
            controller.layers = new AnimatorControllerLayer[0];
            controller.AddParameter("Speed", AnimatorControllerParameterType.Float);
            controller.AddParameter("Backward", AnimatorControllerParameterType.Bool); // 마우스를 보며 반대로 이동 (CharacterMotion)
            controller.AddParameter("Weapon", AnimatorControllerParameterType.Int); // PlayerWeapons.Kind (0 맨손, 1 칼, 2 라이플, 3 샷건)
            controller.AddParameter("ReloadSpeed", AnimatorControllerParameterType.Float); // 장전 클립 재생 배율 (PlayerWeapons.Reload)
            controller.AddLayer("Base Layer");
            controller.AddLayer(ArmsLayer);
            var layers = controller.layers;
            layers[0].defaultWeight = 1f;
            layers[1].avatarMask = ArmsMask(AssetDatabase.LoadAssetAtPath<GameObject>(Fbx));
            layers[1].defaultWeight = 0f; // PlayerWeapons 가 무기를 들거나 바꾸는 동안 1 로 올림
            controller.layers = layers;

            // 전신 레이어: 이동과 대기. 멈추면 서 있는 자세(05_Idle)를 거치지 않고 든 무기의 대기 자세로 바로 감
            var body = controller.layers[0].stateMachine;
            var states = clips.Where(c => !c.Key.StartsWith("08_")).ToDictionary(c => c.Key, c => AddState(body, c.Key, c.Value));
            var rests = new[] { states[IdleClip] }.Concat(Weapons.Select(w => AddState(body, "Hold_" + w.kind, clips[w.hold]))).ToArray();
            body.defaultState = rests[0];
            var run = states[RunClip];
            var back = states[BackClip];
            foreach (var (move, stride) in new[] { (run, RunStride), (back, BackStride) })
            {
                // 재생 속도 = 실제 이동 속도 ÷ 클립의 보폭 속도: 발이 미끄러지지 않음
                move.speed = 1f / stride;
                move.speedParameter = "Speed";
                move.speedParameterActive = true;
            }
            When(run, back, 0.15f, (AnimatorConditionMode.Greater, RunFrom, "Speed"), (AnimatorConditionMode.If, 0f, "Backward"));
            When(back, run, 0.15f, (AnimatorConditionMode.Greater, RunFrom, "Speed"), (AnimatorConditionMode.IfNot, 0f, "Backward"));
            for (int i = 0; i < rests.Length; i++)
            {
                When(rests[i], run, 0.1f, (AnimatorConditionMode.Greater, RunFrom, "Speed"), (AnimatorConditionMode.IfNot, 0f, "Backward"));
                When(rests[i], back, 0.1f, (AnimatorConditionMode.Greater, RunFrom, "Speed"), (AnimatorConditionMode.If, 0f, "Backward"));
                When(run, rests[i], 0.15f, (AnimatorConditionMode.Less, RunFrom, "Speed"), (AnimatorConditionMode.Equals, i, "Weapon"));
                When(back, rests[i], 0.15f, (AnimatorConditionMode.Less, RunFrom, "Speed"), (AnimatorConditionMode.Equals, i, "Weapon"));
                for (int j = 0; j < rests.Length; j++)
                    if (i != j) When(rests[i], rests[j], 0.2f, (AnimatorConditionMode.Equals, j, "Weapon"));
                // 한 번 재생하고 끝나는 동작(장전·피격 등)도 든 무기의 대기 자세로 돌아감
                foreach (var pair in states)
                    if (!Loops.Contains(pair.Key) && !Holds.Contains(pair.Key)) AtEnd(pair.Value, rests[i], 0.1f).AddCondition(AnimatorConditionMode.Equals, i, "Weapon");
            }

            // 상체 레이어: 무기 대기와 꺼내기·넣기. PlayerWeapons 가 클립 이름으로 재생하고, 꺼내기가 끝나면 그 무기의 대기로 넘어감
            var arms = controller.layers[1].stateMachine;
            var empty = AddState(arms, IdleClip, clips[IdleClip]);
            arms.defaultState = empty;
            AddReload(arms, clips[ReloadClip]);
            AddSwing(controller);
            foreach (var weapon in Weapons)
            {
                var hold = AddState(arms, "Hold_" + weapon.kind, clips[weapon.hold]);
                AtEnd(AddState(arms, "08_" + weapon.kind + "_Draw", clips["08_" + weapon.kind + "_Draw"]), hold, 0.15f);
                AtEnd(AddState(arms, "08_" + weapon.kind + "_Stow", clips["08_" + weapon.kind + "_Stow"]), empty, 0.15f);
            }
            EditorUtility.SetDirty(controller);
            AssetDatabase.SaveAssets();
            return controller;
        }

        // 끝나면 PlayerWeapons 가 든 무기의 대기로 돌림
        static void AddReload(AnimatorStateMachine arms, AnimationClip clip)
        {
            var reload = AddState(arms, ReloadClip, clip);
            reload.speedParameter = "ReloadSpeed";
            reload.speedParameterActive = true;
        }

        static AvatarMask ArmsMask(GameObject source)
        {
            var mask = AssetDatabase.LoadAssetAtPath<AvatarMask>(ArmsMaskPath);
            if (mask == null) AssetDatabase.CreateAsset(mask = new AvatarMask(), ArmsMaskPath);
            var nodes = source.GetComponentsInChildren<Transform>(true);
            mask.transformCount = nodes.Length;
            for (int i = 0; i < nodes.Length; i++)
            {
                var path = AnimationUtility.CalculateTransformPath(nodes[i], source.transform);
                mask.SetTransformPath(i, path);
                mask.SetTransformActive(i, path.Split('/').Contains("mixamorig:Spine1"));
            }
            EditorUtility.SetDirty(mask);
            return mask;
        }

        static AnimatorState AddState(AnimatorStateMachine machine, string name, AnimationClip clip)
        {
            var state = machine.AddState(name);
            state.motion = clip;
            return state;
        }

        static void When(AnimatorState from, AnimatorState to, float seconds, params (AnimatorConditionMode mode, float threshold, string parameter)[] conditions)
        {
            var t = from.AddTransition(to);
            t.hasExitTime = false;
            t.duration = seconds;
            foreach (var c in conditions) t.AddCondition(c.mode, c.threshold, c.parameter);
        }

        static AnimatorStateTransition AtEnd(AnimatorState from, AnimatorState to, float seconds)
        {
            var t = from.AddTransition(to);
            t.hasExitTime = true;
            t.exitTime = 1f;
            t.duration = seconds;
            return t;
        }

        // 현재 FBX 클립을 다 쓰고, 뒤로 걷기·무기 파라미터와 상체 레이어까지 있는 컨트롤러인지
        static bool ControllerUpToDate()
        {
            var controller = AssetDatabase.LoadAssetAtPath<AnimatorController>(ControllerPath);
            return controller != null
                && controller.parameters.Any(p => p.name == "Backward")
                && controller.parameters.Any(p => p.name == "Weapon")
                && controller.parameters.Any(p => p.name == "ReloadSpeed")
                && controller.layers.Any(l => l.name == ArmsLayer)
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
