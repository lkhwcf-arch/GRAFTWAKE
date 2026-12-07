using System.IO;
using N3.Protocol.V1;
using UnityEngine;

namespace N3.Shared.Config
{
    /// <summary>
    /// 빌드 스크립트(N3.EditorTools.N3Build)가 빌드 때 기록한 빌드 정보(StreamingAssets/BuildInfo.pb)를 읽습니다.
    /// 에디터에서는 파일 없이 로컬 접속 설정을 씁니다.
    /// 설계: N3_Server/docs/BATTLE_SERVER_DESIGN.md 4장
    /// </summary>
    public static class AppBuild
    {
        public const string FileName = "BuildInfo.pb";
        public const string EditorNetworkProfile = "local";

        static BuildInfo _info;

        public static BuildInfo Info => _info ??= Load();

        public static string FilePath => Path.Combine(Application.streamingAssetsPath, FileName);

        static BuildInfo Load()
        {
#if UNITY_EDITOR
            return new BuildInfo { Version = "editor", Target = AppTarget.Client, NetworkProfile = EditorNetworkProfile };
#else
            if (!File.Exists(FilePath))
            {
                throw new FileNotFoundException("빌드 정보가 없습니다. N3 빌드 스크립트로 만든 빌드인지 확인하세요.", FilePath);
            }
            return BuildInfo.Parser.ParseFrom(File.ReadAllBytes(FilePath));
#endif
        }
    }
}
