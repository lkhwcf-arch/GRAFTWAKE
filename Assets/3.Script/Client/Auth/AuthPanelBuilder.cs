#if UNITY_EDITOR
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.UI;
using UnityEngine.UI;

namespace N3.Client.Auth
{
    /// <summary>
    /// LoginPanel·RegisterPanel 프리팹을 처음 한 번 만드는 메뉴 (N3 > UI > 로그인·회원가입 프리팹 생성). 이후에는 프리팹을 직접 고쳐 쓰세요.
    /// 배경·창·로고·버튼은 빈 Image라서 나중에 Source Image만 넣으면 됩니다.
    /// 글자는 편집 화면 미리보기용으로 현재 문구표 값을 넣어 두고, 실행 시 패널이 문구표(Content/n3.v1.TextTable)에서 다시 채웁니다.
    /// Background는 이미지를 넣기 전까지 투명합니다 (클릭은 막음). 글꼴은 Unity 기본 글꼴입니다.
    /// </summary>
    static class AuthPanelBuilder
    {
        const string Folder = "Assets/2.Model/Prefabs/UI/";
        const string LoginPath = Folder + "LoginPanel.prefab";
        const string RegisterPath = Folder + "RegisterPanel.prefab";
        const string ScenePath = "Assets/1.Scene/Login.unity";

        [MenuItem("N3/UI/로그인·회원가입 프리팹 생성")]
        static void Build()
        {
            var exists = AssetDatabase.LoadAssetAtPath<GameObject>(LoginPath) != null
                         || AssetDatabase.LoadAssetAtPath<GameObject>(RegisterPath) != null;
            if (exists && !EditorUtility.DisplayDialog("로그인·회원가입 프리팹", "프리팹이 이미 있습니다. 덮어쓸까요?", "덮어쓰기", "취소"))
                return;

            Save(BuildLogin(), LoginPath);
            Save(BuildRegister(), RegisterPath);
        }

        /// <summary>
        /// 로그인 씬: 카메라·조명 + LoginPanel + RegisterPanel(꺼짐) + EventSystem(새 Input System).
        /// 클라이언트 빌드의 첫 씬입니다 (Content/n3.v1.BuildScenes/client.json).
        /// </summary>
        [MenuItem("N3/UI/로그인 씬 생성")]
        static void BuildScene()
        {
            var login = AssetDatabase.LoadAssetAtPath<GameObject>(LoginPath);
            var register = AssetDatabase.LoadAssetAtPath<GameObject>(RegisterPath);
            if (login == null || register == null)
            {
                Debug.LogError("[AuthPanelBuilder] 프리팹이 없습니다. 먼저 N3 > UI > 로그인·회원가입 프리팹 생성 을 실행하세요.");
                return;
            }
            if (File.Exists(ScenePath) && !EditorUtility.DisplayDialog("로그인 씬", $"{ScenePath}가 이미 있습니다. 덮어쓸까요?", "덮어쓰기", "취소"))
                return;
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;

            var scene = EditorSceneManager.NewScene(NewSceneSetup.DefaultGameObjects, NewSceneMode.Single);
            PrefabUtility.InstantiatePrefab(login, scene);
            PrefabUtility.InstantiatePrefab(register, scene);
            new GameObject("EventSystem", typeof(EventSystem), typeof(InputSystemUIInputModule));
            EditorSceneManager.SaveScene(scene, ScenePath);
            Debug.Log($"[AuthPanelBuilder] 생성: {ScenePath}");
        }

        static GameObject BuildLogin()
        {
            var (root, window) = CreatePanel("LoginPanel");
            var id = CreateInput(window, "Id", InputField.ContentType.Standard);
            var password = CreateInput(window, "Password", InputField.ContentType.Password);
            var so = Wire<LoginPanel>(root, window, "RegisterButton");
            so.FindProperty("id").objectReferenceValue = id;
            so.FindProperty("password").objectReferenceValue = password;
            so.ApplyModifiedPropertiesWithoutUndo();
            root.GetComponent<LoginPanel>().ApplyTexts();
            return root;
        }

        static GameObject BuildRegister()
        {
            var (root, window) = CreatePanel("RegisterPanel");
            var id = CreateInput(window, "Id", InputField.ContentType.Standard);
            var password = CreateInput(window, "Password", InputField.ContentType.Password);
            var so = Wire<RegisterPanel>(root, window, "BackToLoginButton");
            so.FindProperty("id").objectReferenceValue = id;
            so.FindProperty("password").objectReferenceValue = password;
            so.ApplyModifiedPropertiesWithoutUndo();
            root.GetComponent<RegisterPanel>().ApplyTexts();
            root.SetActive(false); // 씬에 놓으면 처음에는 꺼진 상태. LoginPanel의 [회원가입]으로 켜짐
            return root;
        }

        /// <summary>루트(Canvas) + 배경 + 창 + 로고. 입력칸은 이 뒤에 붙습니다.</summary>
        static (GameObject root, RectTransform window) CreatePanel(string name)
        {
            var root = new GameObject(name, typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            root.GetComponent<Canvas>().renderMode = RenderMode.ScreenSpaceOverlay;
            var scaler = root.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920, 1080);

            var background = Node("Background", root.transform, typeof(Image));
            Stretch(background);
            var backgroundImage = background.GetComponent<Image>();
            backgroundImage.color = Color.clear; // 이미지 넣기 전까지 투명
            backgroundImage.raycastTarget = false; // 투명 배경이 입력을 가로채지 않음

            var window = Node("Window", root.transform, typeof(Image), typeof(VerticalLayoutGroup), typeof(ContentSizeFitter));
            window.sizeDelta = new Vector2(520, 0);
            var layout = window.GetComponent<VerticalLayoutGroup>();
            layout.padding = new RectOffset(40, 40, 40, 40);
            layout.spacing = 14;
            layout.childControlWidth = layout.childControlHeight = true;
            layout.childForceExpandHeight = false;
            window.GetComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            Height(Node("Logo", window, typeof(Image)), 120);
            return (root, window);
        }

        /// <summary>입력칸 뒤에 제출·전환 버튼과 결과 문구를 붙이고 공통 필드를 연결합니다.</summary>
        static SerializedObject Wire<T>(GameObject root, RectTransform window, string switchName) where T : AuthPanelBase
        {
            var actions = Node("Actions", window, typeof(HorizontalLayoutGroup), typeof(LayoutElement));
            var actionsLayout = actions.GetComponent<HorizontalLayoutGroup>();
            actionsLayout.spacing = 14;
            actionsLayout.childControlWidth = actionsLayout.childControlHeight = true;
            actionsLayout.childForceExpandWidth = true;
            actionsLayout.childForceExpandHeight = false;
            actions.GetComponent<LayoutElement>().preferredHeight = 50;

            var submit = CreateButton(actions, "Submit");
            var switchPanel = CreateButton(actions, switchName);
            var message = Label(window, "Message");
            Height(message.rectTransform, 40);

            var so = new SerializedObject(root.AddComponent<T>());
            so.FindProperty("submit").objectReferenceValue = submit;
            so.FindProperty("switchPanel").objectReferenceValue = switchPanel;
            so.FindProperty("message").objectReferenceValue = message;
            return so;
        }

        static void Save(GameObject root, string path)
        {
            PrefabUtility.SaveAsPrefabAsset(root, path);
            Object.DestroyImmediate(root);
            Debug.Log($"[AuthPanelBuilder] 생성: {path}");
        }

        static InputField CreateInput(RectTransform parent, string name, InputField.ContentType type)
        {
            var box = Node(name, parent, typeof(Image));
            Height(box, 50);
            var boxImage = box.GetComponent<Image>();
            boxImage.color = new Color(0.96f, 0.96f, 0.96f, 1f);
            boxImage.raycastTarget = true;
            var outline = box.gameObject.AddComponent<Outline>();
            outline.effectColor = new Color(0.12f, 0.12f, 0.12f, 0.9f);
            outline.effectDistance = new Vector2(2f, 2f);
            outline.useGraphicAlpha = false;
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
            input.characterLimit = type == InputField.ContentType.Password ? 64 : 20;
            return input;
        }

        static Button CreateButton(RectTransform parent, string name)
        {
            var go = Node(name, parent, typeof(Image), typeof(Button));
            Height(go, 50);
            Stretch(Label(go, "Label").rectTransform);
            var button = go.GetComponent<Button>();
            button.targetGraphic = go.GetComponent<Image>();
            return button;
        }

        static Text Label(RectTransform parent, string name)
        {
            var text = Node(name, parent, typeof(Text)).GetComponent<Text>();
            text.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf"); // 코드로 만든 Text는 글꼴이 비어 있어 기본 글꼴 지정
            text.fontSize = 18;
            text.alignment = TextAnchor.MiddleCenter;
            return text;
        }

        static RectTransform Node(string name, Transform parent, params System.Type[] components)
        {
            var go = new GameObject(name, components);
            var rect = (RectTransform)go.transform; // UI 컴포넌트가 RectTransform을 함께 붙임
            rect.SetParent(parent, false);
            return rect;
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
