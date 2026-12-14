using UnityEditor;
using UnityEngine;

namespace N3.EditorTools
{
    /// <summary>
    /// 에디터를 열 때 활성 플랫폼이 전투 서버(Dedicated Server)로 남아 있는지 확인합니다.
    /// 명령줄 서버 빌드(-buildTarget Linux64 -standaloneBuildSubtarget Server)는 에디터 플랫폼을 서버로 바꿔 둡니다.
    /// 그대로 열면 UNITY_SERVER가 정의되어 클라이언트 스크립트(N3.Client)가 빠지고, 씬의 UI 스크립트가 Missing으로 보입니다.
    /// 세션마다 한 번 알리고 Windows로 전환할지 묻습니다.
    /// </summary>
    [InitializeOnLoad]
    static class N3PlatformCheck
    {
        const string ShownKey = "N3.PlatformCheck.Shown";

        static N3PlatformCheck()
        {
            if (Application.isBatchMode) return;
            EditorApplication.delayCall += Check;
        }

        static void Check()
        {
            if (N3Build.ClientScriptsLoaded() || SessionState.GetBool(ShownKey, false)) return;
            SessionState.SetBool(ShownKey, true);
            Debug.LogWarning("[N3] 에디터가 전투 서버 플랫폼(Dedicated Server)이라 클라이언트 스크립트(N3.Client)가 빠져 있습니다. " +
                             "Build Profiles에서 Windows로 전환하세요.");
            if (EditorUtility.DisplayDialog("N3 플랫폼 확인",
                    "에디터가 전투 서버 플랫폼(Dedicated Server)으로 열려 클라이언트 스크립트가 빠져 있습니다.\n" +
                    "(명령줄 서버 빌드 뒤에 생깁니다)\n\nWindows로 전환할까요?",
                    "전환", "나중에"))
            {
                N3Build.RestoreActiveTarget(BuildTarget.StandaloneWindows64, StandaloneBuildSubtarget.Player);
            }
        }
    }
}
