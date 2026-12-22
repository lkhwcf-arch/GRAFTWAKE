using System;
using System.Collections.Generic;
using Google.Protobuf;
using N3.Protocol.V1;
using N3.Shared.Content;

namespace N3.Client.Battle
{
    /// <summary>
    /// 전투 서버가 보낸 BattleStart(맵 포함)·BattleSnapshot 검사. 세션·Mirror 상태를 모르는 순수 함수입니다 (BattleClient 가 결과로 상태를 바꿈).
    /// 메인 스레드 전용: 중복 검사용 집합을 재사용합니다.
    /// </summary>
    static class BattleValidation
    {
        // 메인 서버 BattleSetupCheck와 같은 한도 (클라이언트는 서버 어셈블리를 참조하지 않으므로 값만 맞춤)
        internal const int MaxMapBytes = 512 * 1024;
        internal const int Sha256Bytes = 32;

        static readonly HashSet<string> SeenIds = new HashSet<string>(StringComparer.Ordinal);
        static readonly HashSet<uint> SeenMonsters = new HashSet<uint>();

        /// <summary>BattleStart와 그 맵을 읽고 확인합니다. 통과하면 null, 아니면 거절 사유. corruptMap: 스모크 전용, 맵 첫 바이트를 바꿔 해시 불일치를 만듦.</summary>
        internal static string ReadStart(byte[] data, bool corruptMap, out BattleStart start, out MapDefinition map)
        {
            start = null;
            map = null;
            BattleStart parsed;
            try
            {
                parsed = BattleStart.Parser.ParseFrom(data);
            }
            catch (Exception e) when (e is InvalidProtocolBufferException || e is ArgumentNullException)
            {
                return "BattleStart를 읽을 수 없음: " + e.Message;
            }
            if (parsed.MapData.IsEmpty) return "맵 데이터 없음";
            if (corruptMap)
            {
                var bytes = parsed.MapData.ToByteArray();
                bytes[0] ^= 0xFF;
                parsed.MapData = ByteString.CopyFrom(bytes);
            }
            if (parsed.MapData.Length > MaxMapBytes) return $"맵 데이터가 너무 큼 ({parsed.MapData.Length}바이트)";
            if (parsed.MapSha256.Length != Sha256Bytes) return $"맵 해시 길이가 잘못됨 ({parsed.MapSha256.Length}바이트)";
            using (var sha = System.Security.Cryptography.SHA256.Create())
            {
                if (!ByteString.CopyFrom(sha.ComputeHash(parsed.MapData.ToByteArray())).Equals(parsed.MapSha256))
                    return $"맵 해시 불일치 ({parsed.MapData.Length}바이트)";
            }
            MapDefinition readMap;
            try
            {
                readMap = MapDefinition.Parser.ParseFrom(parsed.MapData);
            }
            catch (InvalidProtocolBufferException e)
            {
                return "맵 데이터를 읽을 수 없음: " + e.Message;
            }
            if (string.IsNullOrWhiteSpace(readMap.MapId)) return "map_id 없음";
            var mapErrors = MapCheck.FindErrors(readMap);
            if (mapErrors != null) return "맵 내용 오류: " + mapErrors;
            start = parsed;
            map = readMap;
            return null;
        }

        /// <summary>스냅샷 전체를 검사합니다. 문제가 없으면 null, 있으면 첫 번째 사유. roster: BattleStart 명단 (비었거나 null 이면 명단 검사 생략).</summary>
        internal static string FindSnapshotError(BattleSnapshot snapshot, ICollection<string> roster)
        {
            SeenIds.Clear();
            foreach (var state in snapshot.Players)
            {
                if (state == null) return "빈 플레이어 상태";
                var id = state.PlayerId;
                if (string.IsNullOrWhiteSpace(id)) return "빈 player_id";
                if (!SeenIds.Add(id)) return "중복 player_id: " + id;
                if (roster != null && roster.Count > 0 && !roster.Contains(id)) return "참가자가 아닌 player_id: " + id;
                var p = state.Position;
                if (p == null) return "위치 없음: " + id;
                if (!float.IsFinite(p.X) || !float.IsFinite(p.Y) || !float.IsFinite(p.Z)) return "유한하지 않은 위치: " + id;
                if (!float.IsFinite(state.Yaw) || !float.IsFinite(state.Hp)) return "유한하지 않은 상태: " + id;
            }
            SeenMonsters.Clear();
            foreach (var monster in snapshot.Monsters)
            {
                if (monster == null || !SeenMonsters.Add(monster.Id)) return "빈 상태 또는 중복 몬스터: " + monster?.Id;
                var p = monster.Position;
                if (p == null || !float.IsFinite(p.X) || !float.IsFinite(p.Y) || !float.IsFinite(p.Z) || !float.IsFinite(monster.Yaw))
                    return "몬스터 위치 오류: " + monster.Id;
            }
            return null;
        }
    }
}
