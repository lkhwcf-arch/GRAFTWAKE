#if UNITY_EDITOR
using System;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.UI;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace N3.Client.UI
{
    /// <summary>
    /// 프리팹·씬 생성 메뉴(AuthPanelBuilder, LobbyPanelBuilder)가 같이 쓰는 부품.
    /// 모든 이미지 자리는 코드 테마가 적용되는 Image입니다. 글꼴과 색상은 런타임 공통 테마에서 관리합니다.
    /// </summary>
    internal static class UiBuilder
    {
        public const string PrefabFolder = "Assets/2.Model/Prefabs/UI/";
        public const string SceneFolder = "Assets/1.Scene/";

        /// <summary>이미 있으면 덮어쓸지 묻습니다.</summary>
        public static bool ConfirmOverwrite(params string[] paths)
        {
            foreach (var path in paths)
                if (File.Exists(path))
                    return EditorUtility.DisplayDialog("N3 UI", "파일이 이미 있습니다. 덮어쓸까요?\n" + string.Join("\n", paths), "덮어쓰기", "취소");
            return true;
        }

        /// <summary>루트(Canvas) + 투명 배경 + 가운데 창 + 로고. 내용은 window 아래에 붙입니다.</summary>
        public static (GameObject root, RectTransform window) CreatePanel(string name)
        {
            var root = new GameObject(name, typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            root.GetComponent<Canvas>().renderMode = RenderMode.ScreenSpaceOverlay;
            var scaler = root.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920, 1080);

            var background = Node("Background", root.transform, typeof(Image));
            Stretch(background);
            var backgroundImage = background.GetComponent<Image>();
            backgroundImage.color = Color.clear;
            backgroundImage.raycastTarget = false;

            var window = Node("Window", root.transform, typeof(Image));
            window.sizeDelta = new Vector2(520, 0);
            Column(window, 40);
            window.gameObject.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            Height(Node("Logo", window, typeof(Image)), 120);
            return (root, window);
        }

        /// <summary>자식을 세로로 쌓는 빈 묶음 (목록 등)</summary>
        public static RectTransform Group(RectTransform parent, string name)
        {
            var group = Node(name, parent);
            Column(group, 0);
            return group;
        }

        public static InputField Input(RectTransform parent, string name, InputField.ContentType type, int limit)
        {
            var box = Node(name, parent, typeof(Image));
            Height(box, 50);
            var text = Label(box, "Text");
            text.supportRichText = false;
            var hint = Label(box, "Placeholder");
            Stretch(text.rectTransform, 12);
            Stretch(hint.rectTransform, 12);

            var input = box.gameObject.AddComponent<InputField>();
            input.targetGraphic = box.GetComponent<Image>();
            input.textComponent = text;
            input.placeholder = hint;
            input.contentType = type;
            input.characterLimit = limit;
            return input;
        }

        public static Button Button(RectTransform parent, string name)
        {
            var go = Node(name, parent, typeof(Image), typeof(Button));
            Height(go, 50);
            Stretch(Label(go, "Label").rectTransform);
            var button = go.GetComponent<Button>();
            button.targetGraphic = go.GetComponent<Image>();
            return button;
        }

        public static Text Label(RectTransform parent, string name, float height = 0)
        {
            var text = Node(name, parent, typeof(Text)).GetComponent<Text>();
            text.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf"); // 코드로 만든 Text는 글꼴이 비어 있어 기본 글꼴 지정
            text.fontSize = 18;
            text.alignment = TextAnchor.MiddleCenter;
            if (height > 0) Height(text.rectTransform, height);
            return text;
        }

        /// <summary>SerializeField 연결 (이름 → 오브젝트)</summary>
        public static void Wire(Component component, params (string field, Object value)[] fields)
        {
            var so = new SerializedObject(component);
            foreach (var (field, value) in fields)
            {
                var property = so.FindProperty(field) ?? throw new ArgumentException($"{component.GetType().Name}에 {field} 필드가 없습니다.");
                property.objectReferenceValue = value;
            }
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        public static void SavePrefab(GameObject root, string path)
        {
            PrefabUtility.SaveAsPrefabAsset(root, path);
            Object.DestroyImmediate(root);
            Debug.Log($"[UiBuilder] 생성: {path}");
        }

        /// <summary>카메라·조명 + 프리팹들 + EventSystem(새 Input System)으로 씬을 만들어 저장합니다.</summary>
        public static void SaveScene(string path, params string[] prefabPaths)
        {
            var prefabs = Array.ConvertAll(prefabPaths, AssetDatabase.LoadAssetAtPath<GameObject>);
            var missing = Array.FindIndex(prefabs, p => p == null);
            if (missing >= 0)
            {
                Debug.LogError($"[UiBuilder] 프리팹이 없습니다: {prefabPaths[missing]}. 먼저 프리팹 생성 메뉴를 실행하세요.");
                return;
            }
            if (!ConfirmOverwrite(path) || !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;

            var scene = EditorSceneManager.NewScene(NewSceneSetup.DefaultGameObjects, NewSceneMode.Single);
            foreach (var prefab in prefabs) PrefabUtility.InstantiatePrefab(prefab, scene);
            new GameObject("EventSystem", typeof(EventSystem), typeof(InputSystemUIInputModule));
            EditorSceneManager.SaveScene(scene, path);
            Debug.Log($"[UiBuilder] 생성: {path}");
        }

        static RectTransform Node(string name, Transform parent, params Type[] components)
        {
            var go = new GameObject(name, typeof(RectTransform));
            foreach (var type in components) go.AddComponent(type);
            var rect = (RectTransform)go.transform;
            rect.SetParent(parent, false);
            return rect;
        }

        static void Column(RectTransform rect, int padding)
        {
            var layout = rect.gameObject.AddComponent<VerticalLayoutGroup>();
            layout.padding = new RectOffset(padding, padding, padding, padding);
            layout.spacing = 14;
            layout.childControlWidth = layout.childControlHeight = true;
            layout.childForceExpandHeight = false;
        }

        static void Height(RectTransform rect, float height) => rect.gameObject.AddComponent<LayoutElement>().preferredHeight = height;

        static void Stretch(RectTransform rect, float inset = 0)
        {
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = new Vector2(inset, 0);
            rect.offsetMax = new Vector2(-inset, 0);
        }
    }
}
#endif
