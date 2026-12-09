#if UNITY_EDITOR
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

namespace N3.Client.Auth
{
    /// <summary>
    /// AuthPanel 프리팹을 처음 한 번 만드는 메뉴 (N3 > UI > 로그인·회원가입 프리팹 생성). 이후에는 프리팹을 직접 고쳐 쓰세요.
    /// 배경·창·로고·버튼은 빈 Image라서 나중에 Source Image만 넣으면 됩니다.
    /// 글자는 넣지 않습니다. 실행 시 AuthPanel이 문구표(Content/n3.v1.TextTable)에서 채웁니다. 글꼴은 Unity 기본 글꼴입니다.
    /// </summary>
    static class AuthPanelBuilder
    {
        const string PrefabPath = "Assets/2.Model/Prefabs/UI/AuthPanel.prefab";

        [MenuItem("N3/UI/로그인·회원가입 프리팹 생성")]
        static void Build()
        {
            if (AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath) != null
                && !EditorUtility.DisplayDialog("AuthPanel", "프리팹이 이미 있습니다. 덮어쓸까요?", "덮어쓰기", "취소"))
                return;

            var root = new GameObject("AuthPanel", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            root.GetComponent<Canvas>().renderMode = RenderMode.ScreenSpaceOverlay;
            var scaler = root.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920, 1080);

            var background = Node("Background", root.transform, typeof(Image));
            Stretch(background);

            var window = Node("Window", root.transform, typeof(Image), typeof(VerticalLayoutGroup), typeof(ContentSizeFitter));
            window.sizeDelta = new Vector2(520, 0);
            var layout = window.GetComponent<VerticalLayoutGroup>();
            layout.padding = new RectOffset(40, 40, 40, 40);
            layout.spacing = 14;
            layout.childControlWidth = layout.childControlHeight = true;
            layout.childForceExpandHeight = false;
            window.GetComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            Height(Node("Logo", window, typeof(Image)), 120);
            var id = CreateInput(window, "Id", InputField.ContentType.Standard);
            var password = CreateInput(window, "Password", InputField.ContentType.Password);
            var passwordConfirm = CreateInput(window, "PasswordConfirm", InputField.ContentType.Password);
            var submit = CreateButton(window, "Submit");
            var switchMode = CreateButton(window, "SwitchMode");
            var message = Label(window, "Message");
            Height(message.rectTransform, 40);

            var so = new SerializedObject(root.AddComponent<AuthPanel>());
            so.FindProperty("id").objectReferenceValue = id;
            so.FindProperty("password").objectReferenceValue = password;
            so.FindProperty("passwordConfirm").objectReferenceValue = passwordConfirm;
            so.FindProperty("submit").objectReferenceValue = submit;
            so.FindProperty("switchMode").objectReferenceValue = switchMode;
            so.FindProperty("message").objectReferenceValue = message;
            so.ApplyModifiedPropertiesWithoutUndo();

            PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
            Object.DestroyImmediate(root);
            Debug.Log($"[AuthPanelBuilder] 생성: {PrefabPath}");
        }

        static InputField CreateInput(RectTransform parent, string name, InputField.ContentType type)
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
