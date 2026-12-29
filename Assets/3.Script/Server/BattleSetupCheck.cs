using System.Linq;
using System.Security.Cryptography;
using Google.Protobuf;
using N3.Protocol.V1;
using N3.Shared.Content;

namespace N3.Server
{
    /// <summary>
    /// 메인 서버가 보낸 전투 정보(BattleSetup)를 확인합니다. 밀어 넣기(SetupReceiver)와 가져오기(MainServerApi) 모두 이 확인을 거칩니다.
    /// 하나라도 틀리면 방을 만들지 않습니다. 규칙: N3_Server/proto/n3/v1/internal.proto
    /// </summary>
    public static class BattleSetupCheck
    {
        /// <summary>맵 데이터 상한 (지금 1-1 맵은 약 10KB). 스테이지 맵 묶음도 합쳐서 이 크기까지</summary>
        public const int MaxMapBytes = 512 * 1024;

        /// <summary>
        /// 확인을 통과하면 읽은 맵을 돌려주고, 아니면 error에 이유(로그용)를 넣습니다.
        /// expectedRoomId: 가져오기에서 요청한 방 (밀어 넣기면 null)
        /// </summary>
        public static bool TryVerify(BattleSetup setup, string expectedRoomId, out MapDefinition map, out string error)
        {
            map = null;
            error = Check(setup, expectedRoomId);
            if (error != null) return false;
            try
            {
                map = MapDefinition.Parser.ParseFrom(setup.MapData);
            }
            catch (InvalidProtocolBufferException e)
            {
                error = "map_data를 MapDefinition으로 읽을 수 없음: " + e.Message;
                return false;
            }
            if (string.IsNullOrEmpty(map.MapId))
            {
                error = "map_id가 비어 있음 (메인 서버에 맵 콘텐츠가 없음)";
                map = null;
                return false;
            }
            var mapErrors = MapCheck.FindErrors(map);
            if (mapErrors != null)
            {
                error = "맵 내용 오류: " + mapErrors;
                map = null;
                return false;
            }
            var stageError = FindStageError(setup.Stage);
            if (stageError == null && !setup.Stage.Maps[0].MapData.Equals(setup.MapData)) stageError = "stage 의 첫 맵이 map_data 와 다름";
            if (stageError != null)
            {
                error = "스테이지 맵 오류: " + stageError;
                map = null;
                return false;
            }
            // 플레이어·몬스터 정의도 받을 때 확인합니다. 여기서 거절하지 않으면 플레이어가 입장해 씬까지 불러온 뒤 Begin에서 실패합니다.
            try
            {
                BattleRoom.ReadNextRoom(setup.Stage);
                BattleRoom.ReadPlayer(setup.PlayerInfo);
                BattleRoom.ReadMonsters(setup.MonsterInfo);
            }
            catch (System.InvalidOperationException e)
            {
                error = e.Message;
                map = null;
                return false;
            }
            return true;
        }

        static string Check(BattleSetup setup, string expectedRoomId)
        {
            if (setup == null) return "본문 없음";
            if (string.IsNullOrEmpty(setup.RoomId)) return "room_id가 비어 있음";
            if (expectedRoomId != null && setup.RoomId != expectedRoomId) return $"요청한 방({expectedRoomId})과 다른 room_id({setup.RoomId})";
            if (!BattleRoom.IsValidRoster(setup)) return $"참가자 명단이 2인 방이 아님 ({setup.PlayerIds.Count}명, 빈 값·중복 불가)";
            if (setup.Seed == 0) return "seed가 0";
            if (setup.MapData.Length == 0) return "map_data가 비어 있음";
            if (setup.MapData.Length > MaxMapBytes) return $"map_data가 너무 큼 ({setup.MapData.Length}바이트)";
            if (setup.MapSha256.Length != 32) return $"map_sha256 길이가 32가 아님 ({setup.MapSha256.Length})";
            if (!Sha256(setup.MapData).SequenceEqual(setup.MapSha256)) return "map_sha256이 map_data와 맞지 않음 (전달 중 손상)";
            return null;
        }

        /// <summary>
        /// 스테이지 맵 묶음(전투 정보의 stage, 씬 전환 때 받는 StageMaps) 확인: 맵마다 해시가 맞고 MapDefinition 으로 읽히며 map_id 가 같아야 합니다.
        /// 문제가 없으면 null.
        /// </summary>
        public static string FindStageError(StageMaps stage)
        {
            if (stage == null || stage.Maps.Count == 0) return "stage 가 비어 있음 (메인 서버가 스테이지 맵을 보내지 않음)";
            if (stage.Maps.Sum(m => (long)m.MapData.Length) > MaxMapBytes) return $"{stage.StageId} 맵 데이터가 너무 큼";
            foreach (var each in stage.Maps)
            {
                if (!Sha256(each.MapData).Equals(each.MapSha256)) return $"{each.MapId}: map_sha256이 map_data와 맞지 않음 (전달 중 손상)";
                try
                {
                    var id = MapDefinition.Parser.ParseFrom(each.MapData).MapId;
                    if (id.Length == 0 || id != each.MapId) return $"{each.MapId}: map_data 의 map_id({id})와 다름";
                }
                catch (InvalidProtocolBufferException e)
                {
                    return $"{each.MapId}: map_data를 MapDefinition으로 읽을 수 없음: {e.Message}";
                }
            }
            return null;
        }

        public static ByteString Sha256(ByteString data)
        {
            using var sha = SHA256.Create();
            return ByteString.CopyFrom(sha.ComputeHash(data.ToByteArray()));
        }

        /// <summary>같은 방을 다시 받았을 때 내용이 같은지 (재전송 판별)</summary>
        public static bool SameContent(BattleSetup a, BattleSetup b) =>
            a.RoomId == b.RoomId
            && a.Seed == b.Seed
            && a.MapSha256.Equals(b.MapSha256)
            && Equals(a.Stage, b.Stage)
            && a.PlayerIds.SequenceEqual(b.PlayerIds);
    }
}
