using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using Google.Protobuf;
using Google.Protobuf.Reflection;
using N3.Shared.Content;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace N3.EditorTools
{
    /// <summary>
    /// 콘텐츠 JSON(Content/&lt;메시지 전체 이름&gt;/*.json)을 빌드 직전에 Protobuf 바이너리로 변환해 StreamingAssets에 넣고,
    /// 빌드가 끝나면 지웁니다. JSON이 .proto 정의와 맞지 않으면(모르는 필드, 잘못된 값) 빌드를 실패시킵니다.
    /// 클라이언트·전투 서버 빌드, 로컬·CI 빌드 모두 같은 단계를 거칩니다.
    /// </summary>
    public sealed class ContentBuilder : IPreprocessBuildWithReport, IPostprocessBuildWithReport
    {
        public int callbackOrder => 0;

        // StreamingAssets 폴더를 이 단계가 만들었으면 빌드 후 함께 지워 작업 폴더에 흔적을 남기지 않습니다.
        static bool _createdStreamingAssets;

        public void OnPreprocessBuild(BuildReport report)
        {
            var count = Convert(true);
            Debug.Log($"[Content] 콘텐츠 {count}개를 Protobuf 바이너리로 변환했습니다.");
        }

        public void OnPostprocessBuild(BuildReport report) => Clean();

        [MenuItem("N3/콘텐츠/JSON 검사")]
        static void CheckMenu()
        {
            try
            {
                Debug.Log($"[Content] 콘텐츠 {Convert(false)}개 검사를 통과했습니다.");
            }
            catch (BuildFailedException e)
            {
                Debug.LogError(e.Message);
            }
        }

        /// <summary>모든 콘텐츠를 변환합니다. write가 false면 검사만 합니다. 반환값은 변환한 파일 수입니다.</summary>
        static int Convert(bool write)
        {
            if (write) Clean();
            var source = ContentStore.SourceRoot;
            if (!Directory.Exists(source)) return 0;

            var types = MessageTypes();
            var errors = new List<string>();
            var count = 0;
            foreach (var folder in Directory.GetDirectories(source))
            {
                var typeName = Path.GetFileName(folder);
                if (!types.TryGetValue(typeName, out var descriptor))
                {
                    errors.Add($"{typeName}/: 폴더 이름이 .proto 메시지 전체 이름이 아닙니다 (예: n3.v1.MapDefinition).");
                    continue;
                }
                foreach (var file in Directory.GetFiles(folder, "*" + ContentStore.SourceExtension))
                {
                    try
                    {
                        var bytes = descriptor.Parser.ParseJson(File.ReadAllText(file)).ToByteArray();
                        if (write)
                        {
                            var target = Path.Combine(ContentStore.BuildRoot, typeName);
                            if (!Directory.Exists(Application.streamingAssetsPath)) _createdStreamingAssets = true;
                            Directory.CreateDirectory(target);
                            File.WriteAllBytes(Path.Combine(target, Path.GetFileNameWithoutExtension(file) + ContentStore.BuildExtension), bytes);
                        }
                        count++;
                    }
                    catch (Exception e) when (e is IOException || e is InvalidProtocolBufferException)
                    {
                        errors.Add($"{typeName}/{Path.GetFileName(file)}: {e.Message}");
                    }
                }
            }
            if (errors.Count > 0)
            {
                if (write) Clean();
                throw new BuildFailedException("[Content] 콘텐츠 JSON 변환에 실패했습니다.\n" + string.Join("\n", errors));
            }
            return count;
        }

        /// <summary>N3.Protocol의 모든 메시지를 전체 이름(n3.v1.MapDefinition)으로 찾습니다.</summary>
        static Dictionary<string, MessageDescriptor> MessageTypes()
        {
            var result = new Dictionary<string, MessageDescriptor>();
            foreach (var type in typeof(N3.Protocol.V1.MapDefinition).Assembly.GetTypes())
            {
                var property = type.GetProperty("Descriptor", BindingFlags.Public | BindingFlags.Static);
                if (property?.PropertyType != typeof(FileDescriptor)) continue;
                foreach (var message in ((FileDescriptor)property.GetValue(null)).MessageTypes) Add(result, message);
            }
            return result;
        }

        static void Add(Dictionary<string, MessageDescriptor> result, MessageDescriptor message)
        {
            result[message.FullName] = message;
            foreach (var nested in message.NestedTypes) Add(result, nested);
        }

        static void Clean()
        {
            DeleteWithMeta(ContentStore.BuildRoot);
            if (_createdStreamingAssets && Directory.Exists(Application.streamingAssetsPath)
                && Directory.GetFileSystemEntries(Application.streamingAssetsPath).Length == 0)
            {
                DeleteWithMeta(Application.streamingAssetsPath);
            }
            _createdStreamingAssets = false;
        }

        static void DeleteWithMeta(string path)
        {
            if (Directory.Exists(path)) Directory.Delete(path, true);
            if (File.Exists(path + ".meta")) File.Delete(path + ".meta");
        }
    }
}
