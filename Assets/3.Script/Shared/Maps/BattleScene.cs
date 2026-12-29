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

        /// <summary>2스테이지 씬. 2스테이지 맵(간단 형식)에는 씬 값이 없어 맵 ID 로 정함</summary>
        public const string StageTwo = "Assets/1.Scene/Stage2_Perfusion_Hall.unity";
        /// <summary>메인 서버 스테이지 ID (StageMaps.stage_id) 와 그 맵 ID 의 앞부분</summary>
        public const string StageTwoId = "stage_02";

        /// <summary>맵의 씬 값, 없으면 맵 ID 의 스테이지로 정한 씬. 둘 다 없으면 null.</summary>
        public static string FromMap(MapDefinition map)
        {
            var scene = map?.GuideReview?.MapMetadata?.SceneFile?.Value?.Trim();
            if (!string.IsNullOrEmpty(scene)) return scene;
            return map != null && map.MapId.StartsWith(StageTwoId + "_", System.StringComparison.Ordinal) ? StageTwo : null;
        }

        public static string For(MapDefinition map) => FromMap(map) ?? Default;
    }
}
