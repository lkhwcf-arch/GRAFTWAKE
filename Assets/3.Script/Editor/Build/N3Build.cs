using System;
using System.Globalization;
using System.IO;
using System.Linq;
using Google.Protobuf;
using N3.Protocol.V1;
using N3.Shared.Config;
using N3.Shared.Content;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace N3.EditorTools
{
    /// <summary>
    /// GRAFTWAKE 빌드 진입점. 같은 커밋에서 인자만 바꿔 클라이언트(local/cloud)와 전투 서버를 만듭니다.
    /// - 메뉴: N3 > 빌드
    /// - 명령줄·CI: -executeMethod N3.EditorTools.N3Build.BuildFromCommandLine
    ///     -n3Target client|server (기본 client)
    ///     -n3Network local|team|cloud  (client만, 기본 local)
    ///     -n3Version &lt;버전&gt;      (기본 local-yyyyMMdd-HHmm)
    ///     -n3TestBuild true        (client만, 자동 테스트 -n3Smoke 를 넣은 빌드. 배포하지 않음)
    ///     -n3Output &lt;실행 파일 경로&gt; (기본 Builds/...)
    ///   명령줄 빌드는 -buildTarget도 함께 넣습니다 (에디터가 그 플랫폼 스크립트로 열리게):
    ///     클라이언트 -buildTarget Win64 -standaloneBuildSubtarget Player
    ///     전투 서버   -buildTarget Linux64 -standaloneBuildSubtarget Server
    /// 빌드 정보(StreamingAssets/BuildInfo.pb)를 기록하고, 빌드가 끝나면 지웁니다.
    /// 설계: N3_Server/docs/BATTLE_SERVER_DESIGN.md 4장
    /// </summary>
    public sealed class N3Build : IPreprocessBuildWithReport
    {
        // 콘텐츠 변환(ContentBuilder, 0)보다 먼저 검사합니다.
        public int callbackOrder => -100;

        static bool _running;

        // Unity 기본 Build 버튼으로 빌드하면 빌드 정보가 없어 실행 시 접속 설정을 찾지 못하므로 막습니다.
        public void OnPreprocessBuild(BuildReport report)
        {
            if (!_running)
            {
                throw new BuildFailedException("GRAFTWAKE는 메뉴 N3 > 빌드로 빌드하세요. 빌드 정보와 접속 설정을 기록해야 합니다.");
            }
        }

        [MenuItem("N3/빌드/클라이언트 (local)", false, 1)]
        static void BuildClientLocal() => BuildFromMenu(AppTarget.Client, NetworkProfiles.Local);

        [MenuItem("N3/빌드/클라이언트 (team: 개발자 PC Docker)", false, 2)]
        static void BuildClientTeam() => BuildFromMenu(AppTarget.Client, NetworkProfiles.Team);

        [MenuItem("N3/빌드/클라이언트 (cloud)", false, 3)]
        static void BuildClientCloud() => BuildFromMenu(AppTarget.Client, NetworkProfiles.Cloud);

        [MenuItem("N3/빌드/자동 테스트용 클라이언트 (team, 배포 안 함)", false, 4)]
        static void BuildClientTest() => BuildFromMenu(AppTarget.Client, NetworkProfiles.Team, true);

        [MenuItem("N3/빌드/전투 서버 (Linux)", false, 20)]
        static void BuildServer() => BuildFromMenu(AppTarget.Server, "");

        const string EditorLocalMenu = "N3/에디터 접속/local (내 PC)", EditorTeamMenu = "N3/에디터 접속/team (개발자 PC Docker)";

        [MenuItem(EditorLocalMenu, false, 30)]
        static void UseLocal() => AppBuild.EditorNetworkProfile = NetworkProfiles.Local;

        [MenuItem(EditorTeamMenu, false, 31)]
        static void UseTeam() => AppBuild.EditorNetworkProfile = NetworkProfiles.Team;

        [MenuItem(EditorLocalMenu, true)]
        static bool CheckLocal() => ShowEditorNetwork();

        [MenuItem(EditorTeamMenu, true)]
        static bool CheckTeam() => ShowEditorNetwork();

        static bool ShowEditorNetwork()
        {
            Menu.SetChecked(EditorLocalMenu, AppBuild.EditorNetworkProfile == NetworkProfiles.Local);
            Menu.SetChecked(EditorTeamMenu, AppBuild.EditorNetworkProfile == NetworkProfiles.Team);
            return !EditorApplication.isPlaying;
        }

        static void BuildFromMenu(AppTarget target, string network, bool test = false)
        {
            try
            {
                EditorUtility.RevealInFinder(Build(target, network, LocalVersion(), null, test));
            }
            catch (BuildFailedException e)
            {
                Debug.LogError(e.Message);
                EditorUtility.DisplayDialog("N3 빌드 실패", e.Message, "확인");
            }
        }

        public static void BuildFromCommandLine()
        {
            try
            {
                var target = ReadArgument("-n3Target", "client") switch
                {
                    "client" => AppTarget.Client,
                    "server" => AppTarget.Server,
                    var value => throw new BuildFailedException($"-n3Target은 client 또는 server입니다: '{value}'"),
                };
                var network = target == AppTarget.Client ? ReadArgument("-n3Network", NetworkProfiles.Local) : "";
                Build(target, network, ReadArgument("-n3Version", LocalVersion()), ReadArgument("-n3Output", null),
                    ReadArgument("-n3TestBuild", "false") == "true");
                EditorApplication.Exit(0);
            }
            catch (Exception e)
            {
                Debug.LogError(e.Message);
                EditorApplication.Exit(1);
            }
        }

        /// <summary>빌드하고 실행 파일 경로를 돌려줍니다. 실패하면 BuildFailedException. test 면 자동 테스트(ClientSmokeRun)를 넣어 다른 폴더에 만듭니다.</summary>
        public static string Build(AppTarget target, string network, string version, string output, bool test = false)
        {
            if (target == AppTarget.Client) CheckNetworkProfile(network);
            EnsureEditorScripts(target);

            var buildTarget = target == AppTarget.Client ? BuildTarget.StandaloneWindows64 : BuildTarget.StandaloneLinux64;
            if (!BuildPipeline.IsBuildTargetSupported(BuildTargetGroup.Standalone, buildTarget))
            {
                throw new BuildFailedException(target == AppTarget.Client
                    ? "Windows 빌드 모듈이 없습니다. Unity Hub에서 Windows Build Support를 설치하세요."
                    : "Linux 빌드 모듈이 없습니다. Unity Hub에서 Linux Build Support (Mono)와 Linux Dedicated Server Build Support를 설치하세요.");
            }

            var scenes = LoadScenes(target);

            output = Path.GetFullPath(output ?? DefaultOutput(target, test ? network + "-test" : network));
            var options = new BuildPlayerOptions
            {
                scenes = scenes,
                locationPathName = output,
                target = buildTarget,
                targetGroup = BuildTargetGroup.Standalone,
                subtarget = (int)(target == AppTarget.Server ? StandaloneBuildSubtarget.Server : StandaloneBuildSubtarget.Player),
                extraScriptingDefines = test ? new[] { "N3_SMOKE" } : null,
            };

            var streamingAssets = Application.streamingAssetsPath;
            var createdStreamingAssets = !Directory.Exists(streamingAssets);
            var originalVersion = PlayerSettings.bundleVersion;
            // 다른 플랫폼(특히 Dedicated Server)으로 빌드하면 Unity가 에디터의 활성 플랫폼을 바꿔 둡니다.
            // 그대로 두면 에디터에 UNITY_SERVER가 정의되어 Client 어셈블리가 빠지므로 빌드 후 되돌립니다.
            var originalTarget = EditorUserBuildSettings.activeBuildTarget;
            var originalSubtarget = EditorUserBuildSettings.standaloneBuildSubtarget;
            _running = true;
            try
            {
                PlayerSettings.bundleVersion = version;
                Directory.CreateDirectory(streamingAssets);
                var info = new BuildInfo { Version = version, Target = target, NetworkProfile = network };
                File.WriteAllBytes(AppBuild.FilePath, info.ToByteArray());

                var summary = BuildPipeline.BuildPlayer(options).summary;
                if (summary.result != BuildResult.Succeeded)
                {
                    throw new BuildFailedException($"빌드 실패 ({summary.result}, 오류 {summary.totalErrors}개). Console을 확인하세요.");
                }
                Debug.Log($"[N3Build] {Describe(target, network)} 빌드 완료: 버전 {version}, {output}");
                return output;
            }
            finally
            {
                _running = false;
                PlayerSettings.bundleVersion = originalVersion;
                // 빌드 중 Unity가 빌드 버전이 들어간 설정을 파일에 저장하므로, 되돌린 값을 다시 저장해 커밋 대상에 남지 않게 합니다.
                AssetDatabase.SaveAssets();
                DeleteFile(AppBuild.FilePath);
                if (createdStreamingAssets && Directory.Exists(streamingAssets)
                    && Directory.GetFileSystemEntries(streamingAssets).Length == 0)
                {
                    Directory.Delete(streamingAssets);
                    DeleteFile(streamingAssets + ".meta");
                }
                RestoreActiveTarget(originalTarget, originalSubtarget);
            }
        }

        /// <summary>
        /// 클라이언트 빌드는 에디터에 N3.Client 어셈블리가 있어야 합니다. 에디터가 전투 서버 플랫폼(UNITY_SERVER)이면 그 어셈블리가 빠져,
        /// 빌드는 성공해도 씬의 UI 스크립트 연결이 모두 빠진 결과물이 나옵니다. 그런 빌드를 만들지 않고 바로 실패시킵니다.
        /// 플랫폼을 바꾼 뒤 스크립트를 다시 불러와야 하므로 같은 호출 안에서 전환하고 이어서 빌드할 수는 없습니다.
        /// </summary>
        static void EnsureEditorScripts(AppTarget target)
        {
            if (target != AppTarget.Client || ClientScriptsLoaded()) return;
            if (Application.isBatchMode)
            {
                throw new BuildFailedException("에디터가 전투 서버 플랫폼으로 열려 클라이언트 스크립트(N3.Client)가 없습니다. " +
                                               "명령줄에 -buildTarget Win64 -standaloneBuildSubtarget Player 를 넣어 다시 빌드하세요.");
            }
            RestoreActiveTarget(BuildTarget.StandaloneWindows64, StandaloneBuildSubtarget.Player);
            throw new BuildFailedException("에디터가 전투 서버 플랫폼이라 클라이언트 스크립트가 없어 Windows로 전환했습니다. " +
                                           "스크립트 컴파일이 끝나면 다시 빌드하세요.");
        }

        internal static bool ClientScriptsLoaded() =>
            AppDomain.CurrentDomain.GetAssemblies().Any(assembly => assembly.GetName().Name == "N3.Client");

        internal static void RestoreActiveTarget(BuildTarget target, StandaloneBuildSubtarget subtarget)
        {
            // CI(명령줄)는 빌드 후 바로 종료하므로 플랫폼 전환(에셋 다시 가져오기)에 시간을 쓰지 않습니다.
            if (Application.isBatchMode) return;
            if (EditorUserBuildSettings.activeBuildTarget == target && EditorUserBuildSettings.standaloneBuildSubtarget == subtarget) return;
            EditorUserBuildSettings.standaloneBuildSubtarget = subtarget;
            if (!EditorUserBuildSettings.SwitchActiveBuildTarget(BuildPipeline.GetBuildTargetGroup(target), target))
            {
                Debug.LogWarning($"[N3Build] 에디터 플랫폼을 {target}로 되돌리지 못했습니다. Build Profiles에서 직접 전환하세요.");
            }
        }

        // 빌드 전에 접속 설정을 검사해 실행해 봐야 알 수 있는 설정 오류(빈 cloud 주소 등)를 막습니다.
        static void CheckNetworkProfile(string network)
        {
            try
            {
                NetworkProfiles.Load(network);
            }
            catch (Exception e) when (e is IOException || e is InvalidDataException || e is InvalidProtocolBufferException)
            {
                throw new BuildFailedException($"접속 설정 'Content/n3.v1.NetworkProfile/{network}.json'을 확인하세요.\n{e.Message}");
            }
        }

        /// <summary>
        /// 빌드할 씬 목록. 에디터 Scene List(EditorBuildSettings, git 제외)가 아니라 커밋된
        /// Content/n3.v1.BuildScenes/&lt;client|server&gt;.json 을 씁니다. 그래서 작업자 PC와 CI가 같은 씬으로 빌드됩니다.
        /// </summary>
        static string[] LoadScenes(AppTarget target)
        {
            var name = target == AppTarget.Client ? "client" : "server";
            var file = $"Content/n3.v1.BuildScenes/{name}.json";
            BuildScenes list;
            try
            {
                list = ContentStore.Load<BuildScenes>(name);
            }
            catch (Exception e) when (e is IOException || e is InvalidProtocolBufferException)
            {
                throw new BuildFailedException($"빌드 씬 목록 '{file}'을 확인하세요.\n{e.Message}");
            }
            var scenes = list.Scenes.ToArray();
            if (scenes.Length == 0) throw new BuildFailedException($"빌드할 씬이 없습니다. '{file}'에 씬 경로를 넣으세요.");
            var missing = scenes.Where(path => AssetDatabase.LoadAssetAtPath<SceneAsset>(path) == null).ToArray();
            if (missing.Length > 0)
            {
                throw new BuildFailedException($"'{file}'의 씬이 프로젝트에 없습니다:\n" + string.Join("\n", missing));
            }
            return scenes;
        }

        static string DefaultOutput(AppTarget target, string network)
        {
            var root = Path.Combine(Application.dataPath, "..", "Builds");
            return target == AppTarget.Client
                ? Path.Combine(root, "Client-" + network, "GRAFTWAKE.exe")
                : Path.Combine(root, "Server", "GRAFTWAKEServer.x86_64");
        }

        static string Describe(AppTarget target, string network) =>
            target == AppTarget.Client ? $"클라이언트({network})" : "전투 서버";

        public static string LocalVersion() => "local-" + DateTime.Now.ToString("yyyyMMdd-HHmm", CultureInfo.InvariantCulture);

        static string ReadArgument(string name, string fallback)
        {
            var args = Environment.GetCommandLineArgs();
            var index = Array.IndexOf(args, name);
            return index >= 0 && index + 1 < args.Length ? args[index + 1] : fallback;
        }

        static void DeleteFile(string path)
        {
            if (File.Exists(path)) File.Delete(path);
            if (File.Exists(path + ".meta")) File.Delete(path + ".meta");
        }
    }
}
