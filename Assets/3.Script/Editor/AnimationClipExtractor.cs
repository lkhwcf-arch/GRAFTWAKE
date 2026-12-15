using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace N3.EditorTools
{
    /// <summary>
    /// 선택한 FBX 안의 애니메이션 클립을 Assets/5.Animation/&lt;FBX 이름&gt;_Animation/*.anim 으로 복사합니다.
    /// 메뉴: Project 창에서 FBX 선택 → 우클릭 Assets > N3 > FBX 애니메이션 클립 추출
    /// - 클립 이름의 "Rig|" 같은 접두어는 뗍니다 (Rig|Idle → Idle.anim).
    /// - 이미 있는 .anim 은 내용만 덮어써 GUID(Animator 연결)를 유지합니다. 원본 FBX는 바꾸지 않습니다.
    /// </summary>
    static class AnimationClipExtractor
    {
        const string Root = "Assets/5.Animation";
        // shortcut: Monster03 Unity_KR.txt 기준 반복 클립 이름 고정, 다른 모델의 반복 규칙이 다르면 인자로 받도록 확장
        static readonly string[] LoopNames = { "Idle", "Walk", "Run" };

        [MenuItem("Assets/N3/FBX 애니메이션 클립 추출", false, 2000)]
        static void Extract() => Extract(AssetDatabase.GetAssetPath(Selection.activeObject));

        // 추출한 폴더 경로를 돌려줍니다. MonsterSetup 도 이 함수를 씁니다.
        internal static string Extract(string source)
        {
            var clips = AssetDatabase.LoadAllAssetRepresentationsAtPath(source).OfType<AnimationClip>()
                .Where(c => !c.name.StartsWith("__preview__")).ToArray();
            var folder = Root + "/" + Path.GetFileNameWithoutExtension(source) + "_Animation";
            if (!AssetDatabase.IsValidFolder(folder))
                AssetDatabase.CreateFolder(Root, Path.GetFileName(folder));

            foreach (var clip in clips)
            {
                var name = clip.name.Substring(clip.name.LastIndexOf('|') + 1);
                var path = folder + "/" + name + ".anim";
                var copy = AssetDatabase.LoadAssetAtPath<AnimationClip>(path);
                if (copy) EditorUtility.CopySerialized(clip, copy);
                else AssetDatabase.CreateAsset(copy = Object.Instantiate(clip), path);
                copy.name = name;
                var settings = AnimationUtility.GetAnimationClipSettings(copy);
                settings.loopTime = LoopNames.Contains(name);
                AnimationUtility.SetAnimationClipSettings(copy, settings);
                EditorUtility.SetDirty(copy);
            }
            AssetDatabase.SaveAssets();
            Debug.Log($"FBX 클립 {clips.Length}개 추출: {source} → {folder}");
            return folder;
        }

        [MenuItem("Assets/N3/FBX 애니메이션 클립 추출", true)]
        static bool CanExtract()
        {
            var path = AssetDatabase.GetAssetPath(Selection.activeObject);
            return path.EndsWith(".fbx", System.StringComparison.OrdinalIgnoreCase) &&
                AssetDatabase.LoadAllAssetRepresentationsAtPath(path).OfType<AnimationClip>().Any();
        }
    }
}
