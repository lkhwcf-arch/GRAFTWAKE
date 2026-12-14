using System.Collections.Generic;
using System.Linq;
using N3.Protocol.V1;

namespace N3.Shared.Content
{
    /// <summary>
    /// 맵 콘텐츠(MapDefinition) 내용 검사. 메인 서버 src/content/mapCheck.ts 의 "오류" 규칙과 같은 기준입니다.
    /// 전투 서버(BattleSetupCheck)와 클라이언트(BattleClient)가 전투 시작 때 같은 기준으로 확인합니다.
    /// 경고(아직 정해지지 않은 씬·시작 위치·영역·앵커 값)와 여러 파일 간 mapId 중복은 메인 서버만 봅니다.
    /// 규칙을 바꾸면 mapCheck.ts 와 함께 바꿉니다.
    /// </summary>
    public static class MapCheck
    {
        /// <summary>전투 방 인원 (서버 BattleRoom.Capacity, 메인 서버 BATTLE_ROOM_CAPACITY 와 같아야 함)</summary>
        public const int RoomCapacity = 2;

        /// <summary>문제가 없으면 null, 있으면 모든 오류를 "; "로 이은 문자열.</summary>
        public static string FindErrors(MapDefinition map)
        {
            if (map == null) return "맵 없음";
            var errors = new List<string>();

            // ── 맵 ID ──
            var mapId = map.MapId.Trim();
            if (mapId.Length == 0) errors.Add("mapId 가 비어 있음");
            var meta = map.GuideReview?.MapMetadata;
            var metaId = meta?.MapId?.Value.Trim();
            if (mapId.Length > 0 && !string.IsNullOrEmpty(metaId) && metaId != mapId)
                errors.Add($"guideReview.mapMetadata.mapId({metaId}) 가 mapId({mapId}) 와 다름");

            // ── 인원 ──
            var count = meta?.PlayerCount;
            if (count != null && (count.Min > 0 || count.Max > 0))
            {
                if (count.Max < count.Min) errors.Add($"playerCount 가 min {count.Min} > max {count.Max}");
                else if (count.Min > RoomCapacity || count.Max < RoomCapacity)
                    errors.Add($"playerCount({count.Min}~{count.Max}) 에 전투 방 인원 {RoomCapacity}명이 없음");
            }
            // 방 시작 인원 (기획 v08은 1: 먼저 들어온 생존자 1명으로 시작, 씬 전환만 2명)
            if (map.StartPolicy != null && (map.StartPolicy.RequiredPlayers < 1 || map.StartPolicy.RequiredPlayers > RoomCapacity))
                errors.Add($"startPolicy.requiredPlayers 가 {map.StartPolicy.RequiredPlayers} (1~{RoomCapacity}명이어야 함)");

            // ── 웨이브 ──
            var waves = map.SpawnPolicy?.Waves;
            var totals = new List<uint>();
            if (waves != null)
            {
                for (var i = 0; i < waves.Count; i++)
                {
                    if (waves[i].WaveNumber != i + 1) errors.Add($"spawnPolicy.waves[{i}].waveNumber 가 {waves[i].WaveNumber} (차례로 {i + 1} 이어야 함)");
                    if (waves[i].TotalCount == 0) errors.Add($"spawnPolicy.waves[{i}].totalCount 가 0");
                    totals.Add(waves[i].TotalCount);
                }
            }
            var expected = map.Validation?.NormalWaveTotals;
            if (expected != null && expected.Count > 0 && !expected.SequenceEqual(totals))
                errors.Add($"validation.normalWaveTotals [{string.Join(",", expected)}] 가 웨이브 totalCount [{string.Join(",", totals)}] 와 다름");
            var planned = map.Validation?.NormalPlannedSpawnCount ?? 0;
            var sum = totals.Aggregate(0L, (a, b) => a + b);
            if (planned > 0 && planned != sum) errors.Add($"validation.normalPlannedSpawnCount {planned} 가 웨이브 합계 {sum} 와 다름");

            // ── 좌표 단위 ──
            if (meta != null && meta.HasWorldUnitToMeters && !(meta.WorldUnitToMeters > 0))
                errors.Add($"worldUnitToMeters 가 {meta.WorldUnitToMeters} (0보다 커야 함)");

            // ── 시작 위치 ──
            if (meta != null)
            {
                foreach (var role in Duplicates(meta.PlayerStartLocations.Select(s => s.Role.Trim())))
                    errors.Add(role.Length > 0 ? $"playerStartLocations 에 역할 {role} 이 두 번 있음" : "playerStartLocations 에 역할(role) 이 빈 항목이 있음");
                foreach (var id in Duplicates(meta.PlayerStartLocations.Select(s => s.AnchorId.Trim()).Where(id => id.Length > 0)))
                    errors.Add($"playerStartLocations 에 앵커 {id} 가 두 번 있음");
            }

            // ── 압박 스폰 앵커 ──
            var pressure = map.ObjectivePressure;
            if (pressure != null && pressure.Enabled)
            {
                var anchors = pressure.SpawnAnchorIds.Select(id => id.Trim()).ToList();
                if (anchors.Any(id => id.Length == 0)) errors.Add("objectivePressure.spawnAnchorIds 에 빈 값이 있음");
                foreach (var id in Duplicates(anchors.Where(id => id.Length > 0)))
                    errors.Add($"objectivePressure.spawnAnchorIds 에 {id} 가 두 번 있음");
                if (pressure.SpawnPointCount > 0 && anchors.Count != pressure.SpawnPointCount)
                    errors.Add($"objectivePressure.spawnPointCount {pressure.SpawnPointCount} 와 spawnAnchorIds {anchors.Count}개가 다름");
            }

            return errors.Count == 0 ? null : string.Join("; ", errors);
        }

        static IEnumerable<string> Duplicates(IEnumerable<string> values)
        {
            var seen = new HashSet<string>();
            var twice = new HashSet<string>();
            foreach (var v in values)
                if (!seen.Add(v)) twice.Add(v);
            return twice;
        }
    }
}
