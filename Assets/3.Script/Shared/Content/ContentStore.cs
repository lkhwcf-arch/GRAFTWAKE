using System.IO;
using Google.Protobuf;
using UnityEngine;

namespace N3.Shared.Content
{
    /// <summary>
    /// 콘텐츠 데이터를 .proto 메시지로 읽습니다. 기반은 Protobuf, 작업 형식은 JSON입니다.
    /// - 원본: 프로젝트 루트 Content/&lt;메시지 전체 이름&gt;/&lt;이름&gt;.json (예: Content/n3.v1.MapDefinition/stage_01_01.json)
    /// - 에디터: 원본 JSON을 바로 읽어 수정이 즉시 반영됩니다.
    /// - 빌드: ContentBuilder가 빌드 때 변환한 StreamingAssets/Content/&lt;메시지 전체 이름&gt;/&lt;이름&gt;.pb 를 읽습니다.
    /// 설계: N3_Server/docs/BATTLE_SERVER_DESIGN.md 6장
    /// </summary>
    public static class ContentStore
    {
        public const string FolderName = "Content";
        public const string SourceExtension = ".json";
        public const string BuildExtension = ".pb";

        public static T Load<T>(string name) where T : IMessage<T>, new()
        {
            var parser = new MessageParser<T>(() => new T());
            var typeName = new T().Descriptor.FullName;
#if UNITY_EDITOR
            return parser.ParseJson(File.ReadAllText(Path.Combine(SourceRoot, typeName, name + SourceExtension)));
#else
            return parser.ParseFrom(File.ReadAllBytes(Path.Combine(BuildRoot, typeName, name + BuildExtension)));
#endif
        }

        /// <summary>빌드에 들어가는 변환 결과 위치</summary>
        public static string BuildRoot => Path.Combine(Application.streamingAssetsPath, FolderName);

#if UNITY_EDITOR
        /// <summary>JSON 원본 위치 (Assets 밖이라 빌드에 직접 들어가지 않음)</summary>
        public static string SourceRoot => Path.GetFullPath(Path.Combine(Application.dataPath, "..", FolderName));
#endif
    }
}
