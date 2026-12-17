using N3.Protocol.V1;

namespace N3.Shared.Maps
{
    /// <summary>
    /// 맵에 맞는 전투 씬 경로. 클라이언트(화면)와 전투 서버(충돌 판정)가 같은 씬을 불러오도록 여기 한 곳에서 정합니다.
    /// 맵의 씬 값(guideReview.mapMetadata.sceneFile)이 있으면 그 값, 비어 있으면 Default. 값이 있는데 씬이 없으면 불러오기가 실패합니다 (다른 씬으로 대신하지 않음).
    /// </summary>
    public static class BattleScene
    {
        /// <summary>맵에 씬 값이 아직 없을 때 쓰는 전투 씬 (1-1 맵의 sceneFile 이 정해지면 그 값을 씀)</summary>
        public const string Default = "Assets/1.Scene/Stage1_Casting_Cathedral.unity";

        /// <summary>맵의 씬 값. 비어 있으면 null.</summary>
        public static string FromMap(MapDefinition map)
        {
            var scene = map?.GuideReview?.MapMetadata?.SceneFile?.Value?.Trim();
            return string.IsNullOrEmpty(scene) ? null : scene;
        }

        public static string For(MapDefinition map) => FromMap(map) ?? Default;
    }
}
