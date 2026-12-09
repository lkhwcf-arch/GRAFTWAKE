#if UNITY_EDITOR
using UnityEditor;
using static N3.Client.UI.UiBuilder;

namespace N3.Client.Auth
{
    /// <summary>
    /// LoginPanel·RegisterPanel 프리팹과 로그인 씬을 처음 한 번 만드는 메뉴. 이후에는 프리팹을 직접 고쳐 쓰세요.
    /// 글자는 편집 화면 미리보기용으로 현재 문구표 값을 넣어 두고, 실행 시 패널이 문구표에서 다시 채웁니다.
    /// </summary>
    static class AuthPanelBuilder
    {
        const string LoginPath = PrefabFolder + "LoginPanel.prefab";
        const string RegisterPath = PrefabFolder + "RegisterPanel.prefab";
        const string ScenePath = SceneFolder + "Login.unity";

        [MenuItem("N3/UI/로그인·회원가입 프리팹 생성")]
        static void BuildPrefabs()
        {
            if (!ConfirmOverwrite(LoginPath, RegisterPath)) return;
            BuildPanel<LoginPanel>("LoginPanel", "RegisterButton", LoginPath, active: true);
            BuildPanel<RegisterPanel>("RegisterPanel", "BackToLoginButton", RegisterPath, active: false); // LoginPanel의 [회원가입]으로 켜짐
        }

        /// <summary>로그인 씬: LoginPanel + RegisterPanel(꺼짐). 클라이언트 빌드의 첫 씬 (Content/n3.v1.BuildScenes/client.json)</summary>
        [MenuItem("N3/UI/로그인 씬 생성")]
        static void BuildScene() => SaveScene(ScenePath, LoginPath, RegisterPath);

        // 두 패널 모두 아이디·비밀번호 + 제출 + 전환 버튼 + 결과 문구
        static void BuildPanel<T>(string name, string switchName, string path, bool active) where T : AuthPanelBase
        {
            var (root, window) = CreatePanel(name);
            var id = Input(window, "Id", UnityEngine.UI.InputField.ContentType.Standard, 20);
            var password = Input(window, "Password", UnityEngine.UI.InputField.ContentType.Password, 64);
            var panel = root.AddComponent<T>();
            Wire(panel,
                ("id", id), ("password", password),
                ("submit", Button(window, "Submit")), ("switchPanel", Button(window, switchName)),
                ("message", Label(window, "Message", 40)));
            panel.ApplyTexts();
            root.SetActive(active);
            SavePrefab(root, path);
        }
    }
}
#endif
