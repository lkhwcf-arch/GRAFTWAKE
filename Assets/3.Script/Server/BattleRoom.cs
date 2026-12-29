using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Mirror;
using N3.Protocol.V1;
using N3.Shared.Content;
using N3.Shared.Maps;
using N3.Shared.Network;
using UnityEngine.SceneManagement;

namespace N3.Server
{
    /// <summary>
    /// WaitingPlayers: 참가자 접속 대기 → Loading: 전원 접속, BattleStart 보냄, 클라이언트의 맵·씬 준비(BattleReady) 대기
    /// → InBattle: 모두 준비 완료, 이동 계산·스냅샷 → Finished
    /// </summary>
    public enum BattleRoomState { WaitingPlayers, Loading, InBattle, Finished }

    /// <summary>씬 전환(1-2 승강기 → 2스테이지) 진행 상태. 끝나면 BattleRoom.StageChange 가 null 로 돌아갑니다. 순서: BattleServer.UpdateStageChange</summary>
    internal sealed class StageChange
    {
        /// <summary>승강기가 출발한 시각 (Time.realtimeSinceStartup)</summary>
        public float Since;
        /// <summary>메인 서버에서 다음 스테이지 맵을 받는 중 (해시 확인까지)</summary>
        public Task<(SetupStatus Status, StageMaps Stage)> Fetch;
        /// <summary>맵을 받아 새 씬을 불러오기 시작함. 이때부터 room.Scene 은 새 씬이고 OldScene 이 이전 씬</summary>
        public bool Loading;
        public Scene OldScene;
        /// <summary>클라이언트에 새 BattleStart 를 보낸 시각. 아직이면 null</summary>
        public float? SentAt;
    }

    /// <summary>방 하나의 전투 상태. 방마다 씬(물리 포함)을 따로 가지며 방 사이에 상태를 공유하지 않습니다. 설계 3.3</summary>
    public sealed class BattleRoom
    {
        public sealed class PlayerSlot
        {
            public readonly string PlayerId;
            public NetworkConnectionToClient Connection;
            /// <summary>끊김. 다시 들어올 수 없습니다</summary>
            public bool Left;
            /// <summary>seq 있는 입력을 받은 적이 있는지와 마지막으로 받은 seq</summary>
            public bool InputSequenced;
            public uint LastInputSeq;
            /// <summary>클라이언트가 맵·씬 준비 완료(BattleReady ok)를 보냈는지</summary>
            public bool Ready;

            public PlayerSlot(string playerId) => PlayerId = playerId;

            public bool Connected => Connection != null;

            /// <summary>
            /// 입력 순서 확인. 통과하면 마지막 seq를 기록하고 true. seq는 uint32 순환 비교로 이전보다 새로울 때만 받습니다 (같은 값·과거 값 버림).
            /// seq 없는 예전 입력은 이 연결에서 seq 있는 입력이 오기 전까지만 받습니다 (한 번 seq를 쓰면 seq 없이 순서 확인을 건너뛸 수 없음).
            /// </summary>
            public bool TryAcceptInputSeq(bool hasSeq, uint seq)
            {
                if (!hasSeq) return !InputSequenced;
                if (InputSequenced && unchecked((int)(seq - LastInputSeq)) <= 0) return false;
                InputSequenced = true;
                LastInputSeq = seq;
                return true;
            }
        }

        /// <summary>한 방의 인원 (2인 플레이 확정). 메인 서버 명단이 정확히 이 인원이어야 방을 만듭니다.</summary>
        public const int Capacity = 2;

        /// <summary>메인 서버 명단이 2인 방으로 쓸 수 있는지: 정확히 Capacity명, 빈 아이디·중복 없음</summary>
        public static bool IsValidRoster(BattleSetup setup) =>
            setup.PlayerIds.Count == Capacity
            && setup.PlayerIds.All(id => !string.IsNullOrEmpty(id))
            && setup.PlayerIds.Distinct().Count() == Capacity;

        /// <summary>메인 서버가 보낸 원본 (확인을 마친 것). 방 번호 RoomNo, 시드 Seed, 맵 바이트 MapData·MapSha256</summary>
        public readonly BattleSetup Setup;
        /// <summary>이번 판의 맵 (Setup.MapData를 읽은 것). 전투 담당은 이 데이터로 맵 구성·웨이브 진행을 합니다</summary>
        public readonly MapDefinition Map;
        /// <summary>지금 씬의 맵 묶음. 처음에는 Setup.Stage, 씬이 바뀌면 메인 서버에서 새로 받은 것</summary>
        public StageMaps Stage { get; internal set; }
        /// <summary>씬 전환 중이면 진행 상태, 아니면 null</summary>
        internal StageChange StageChange;
        /// <summary>1-2 를 끝냈고 메인 서버에 2스테이지 맵이 있음: 전투를 끝내지 않고 씬을 바꿉니다</summary>
        internal bool ReachedNextStage => Battle is { Phase: BattlePhase.Complete, Room: 2 } && Stage?.NextStageId == BattleScene.StageTwoId;
        /// <summary>이번 판의 난수. Setup.Seed로 시작하므로 같은 시드면 같은 순서로 나옵니다 (스폰 종류 뽑기 등은 이것만 쓰세요)</summary>
        public readonly System.Random Random;
        /// <summary>이 방만 쓰는 전투 씬 사본 (물리 분리). StageLoader 가 다 불러오면 채웁니다 (그 전에는 유효하지 않음)</summary>
        public Scene Scene { get; internal set; }
        /// <summary>전투 씬을 불러오지 못함 (빌드에 없음·시간 초과)</summary>
        public bool StageFailed { get; internal set; }
        public readonly Dictionary<string, PlayerSlot> Players;
        public BattleRoomState State = BattleRoomState.WaitingPlayers;

        public BattleRoom(BattleSetup setup, MapDefinition map, Scene scene = default)
        {
            Setup = setup;
            Map = map;
            Stage = setup.Stage;
            Random = new System.Random(unchecked((int)setup.Seed));
            Scene = scene;
            Players = setup.PlayerIds.ToDictionary(id => id, id => new PlayerSlot(id));
        }

        /// <summary>전투 판정. 모두 준비된 뒤 방 씬을 다 불러왔을 때 Begin이 만듭니다 (그 전에는 null).</summary>
        public ServerBattle Battle { get; private set; }
        /// <summary>판정이 성공·실패로 끝난 시각 (Time.realtimeSinceStartup). 끝나지 않았으면 null. 결과를 잠시 보여 준 뒤 BattleEnd를 보냅니다</summary>
        public float? FinishedAt;

        /// <summary>
        /// 방 씬(Scene, 다 불러온 상태)에서 판정을 만들고 참가자를 명단 순서대로 시작방에 세웁니다. 웨이브·목표·소생 값은 메인 서버가 보낸 맵(Map)을, 같은 씬의 다음 방(1-2) 웨이브는 Setup.Stage 를,
        /// 플레이어·몬스터 수치는 메인 서버가 보낸 정의(Setup.PlayerInfo·MonsterInfo)를 씁니다.
        /// 맵을 전투에 쓸 수 없거나 씬에 필요한 물체·수치 데이터가 없으면 예외.
        /// </summary>
        public void Begin()
        {
            var map = ReadMap(Map);
            // shortcut: 현재 로컬 1-1 테스트는 기믹 미배치. 기믹이 준비되면 이 자동 개방을 제거합니다.
            var testGate = map.mapId == "stage_01_01" && (UnityEngine.Application.isEditor ||
                N3.Shared.Config.AppBuild.Info.Version.StartsWith("local-", System.StringComparison.Ordinal));
            var stage = ServerStage.Prepare(Scene, map.GimmickKind, testGate);
            Battle = new ServerBattle(map, ReadPlayer(Setup.PlayerInfo), ReadMonsters(Setup.MonsterInfo), stage, Random, ReadNextRoom(Setup.Stage));
            var index = 0;
            foreach (var id in Setup.PlayerIds) Battle.AddPlayer(id, ++index);
        }

        /// <summary>2스테이지 씬(Scene, 다 불러온 상태)에서 판정을 이어 갑니다. 플레이어 상태는 그대로입니다.</summary>
        internal void EnterStageTwo() => Battle.EnterStageTwo(ServerStage.PrepareStageTwo(Scene), ReadRooms(Stage));

        /// <summary>메인 서버 맵을 판정이 읽는 형식으로 바꿉니다. 필드 이름이 같아(proto JSON camelCase) JSON 으로 옮깁니다. 쓸 수 없으면 예외.</summary>
        internal static MapDesignJson ReadMap(MapDefinition map)
        {
            if (map == null) throw new System.InvalidOperationException("맵 데이터 없음");
            return MapDesignJson.Parse(Google.Protobuf.JsonFormatter.Default.Format(map), out var error)
                   ?? throw new System.InvalidOperationException($"맵 {map.MapId}을 전투에 쓸 수 없음: {error}");
        }

        /// <summary>
        /// 같은 스테이지(씬)의 두 번째 방(1-2)을 메인 서버가 보낸 묶음에서 읽습니다. 방이 하나뿐이면 null, 쓸 수 없으면 예외.
        /// 빌드 안 파일(StageMapJson.Load)은 LAN·1인·에디터 테스트용이고 전투 서버는 읽지 않습니다.
        /// shortcut: 판정(ServerBattle)이 한 씬에 방 두 개까지만 진행함, 방이 더 있으면 조용히 건너뛰지 않고 거절. 여러 방을 진행하게 되면 목록으로 바꿈
        /// </summary>
        internal static StageMapJson ReadNextRoom(StageMaps stage)
        {
            if (stage == null || stage.Maps.Count == 0) throw new System.InvalidOperationException("stage 없음 (메인 서버가 스테이지 맵을 보내지 않음)");
            if (stage.Maps.Count == 1) return null;
            if (stage.Maps.Count > 2) throw new System.InvalidOperationException($"{stage.StageId} 의 방이 {stage.Maps.Count}개 (전투 서버는 한 씬에 2개까지 진행)");
            return ReadRoom(stage.Maps[1]);
        }

        /// <summary>2스테이지의 방 전부(2-1, 2-2, 2-3 …)를 받은 순서대로 읽습니다. 하나라도 쓸 수 없으면 예외.</summary>
        internal static StageMapJson[] ReadRooms(StageMaps stage) => stage.Maps.Select(ReadRoom).ToArray();

        static StageMapJson ReadRoom(StageMap map)
        {
            var room = StageMapJson.Parse(Google.Protobuf.JsonFormatter.Default.Format(MapDefinition.Parser.ParseFrom(map.MapData)), out var error)
                       ?? throw new System.InvalidOperationException($"맵 {map.MapId}을 전투에 쓸 수 없음: {error}");
            if (room.Skipped > 0)
                UnityEngine.Debug.LogWarning($"[BattleServer] 맵 {map.MapId}: 판정이 없는 몬스터({string.Join("·", StageMapJson.PendingTypes)}) {room.Skipped}마리를 스폰하지 않습니다.");
            return room;
        }

        // 값이 0·false인 필드도 JSON에 남깁니다. 빠지면 PlayerBalance의 기본값(예: 배율 1)이 대신 들어가는 항목이 있습니다.
        static readonly Google.Protobuf.JsonFormatter BalanceFormatter =
            new Google.Protobuf.JsonFormatter(Google.Protobuf.JsonFormatter.Settings.Default.WithFormatDefaultValues(true));

        /// <summary>
        /// 메인 서버가 보낸 플레이어 정의를 판정이 읽는 형식으로 바꿉니다. ReadMap처럼 JSON으로 옮겨 빌드 안 파일과 같은 검사(BalanceJson)를 거칩니다.
        /// 없거나 쓸 수 없으면 예외. 빌드 안 파일(BalanceJson.LoadPlayer)은 LAN·1인·에디터 테스트용으로 남겨 둡니다.
        /// </summary>
        internal static PlayerBalance ReadPlayer(PlayerDef def)
        {
            if (def == null) throw new System.InvalidOperationException("player_info 없음 (메인 서버가 플레이어 정의를 보내지 않음)");
            return BalanceJson.ParsePlayer(BalanceFormatter.Format(def), out var error)
                   ?? throw new System.InvalidOperationException($"player_info 오류 ({def.SourceRevision}): {error}");
        }

        /// <summary>메인 서버가 보낸 몬스터 정의를 판정이 읽는 형식으로 바꿉니다. 없거나 쓸 수 없으면 예외.</summary>
        internal static MonsterBalance ReadMonsters(MonsterDef def)
        {
            if (def == null) throw new System.InvalidOperationException("monster_info 없음 (메인 서버가 몬스터 정의를 보내지 않음)");
            return BalanceJson.ParseMonsters(BalanceFormatter.Format(def), out var error)
                   ?? throw new System.InvalidOperationException($"monster_info 오류 ({def.SourceRevision}): {error}");
        }

        /// <summary>마지막으로 계산한 고정 스텝 번호 (전투 시작 후 0, 스텝마다 1 증가, uint32 순환). 스냅샷 tick은 이 값입니다</summary>
        public uint Tick { get; private set; }
        // 아직 계산하지 않은 경과 시간을 스텝 단위(double)로 쌓습니다. 1씩 빼므로 정확한 초 경계(1초 = 30스텝)가 float 스텝 오차로 밀리지 않습니다
        double _pendingSteps;

        /// <summary>
        /// 실제 경과 시간을 쌓아 1/BattleNetwork.SimulationHz초마다 한 번씩 계산합니다. 이번에 계산한 스텝 수를 돌려줍니다.
        /// 따라잡기 상한은 따로 두지 않습니다: 한 프레임의 deltaTime은 Unity Time.maximumDeltaTime(기본 1/3초)으로 이미 잘려 그 이상 멈춘 시간은 버려집니다.
        /// </summary>
        public int Advance(float deltaSeconds)
        {
            if (!float.IsFinite(deltaSeconds) || deltaSeconds <= 0f || Battle?.Finished == true) return 0;
            _pendingSteps += (double)deltaSeconds * BattleNetwork.SimulationHz;
            var steps = 0;
            while (_pendingSteps >= 1d && Battle?.Finished != true)
            {
                _pendingSteps -= 1d;
                Tick = unchecked(Tick + 1);
                Battle?.Step(Tick); // 이동·충돌·공격·몬스터·웨이브 (고정 스텝 하나)
                steps++;
            }
            return steps;
        }

        /// <summary>현재 상태 (tick 증가 없음). 같은 스텝 사이에 여러 번 만들면 같은 tick입니다. 판정 전이면 플레이어 없이 tick만</summary>
        public BattleSnapshot CreateSnapshot() => Battle?.Snapshot(Tick) ?? new BattleSnapshot { Tick = Tick };

        public string RoomId => Setup.RoomId;

        public uint RoomNo => Setup.RoomNo;

        /// <summary>아직 아무도 들어오지 않았는지 (메인 서버가 다시 보낸 전투 정보로 바꿔도 되는지)</summary>
        public bool NobodyJoined => State == BattleRoomState.WaitingPlayers && Players.Values.All(slot => !slot.Connected && !slot.Left);

        public bool AllConnected => Players.Values.All(slot => slot.Connected);

        public bool AllLeft => Players.Values.All(slot => slot.Left);

        /// <summary>참가자 모두 맵·씬 준비 완료</summary>
        public bool AllReady => Players.Values.All(slot => slot.Ready);

        /// <summary>Loading이 된 시각 (Time.realtimeSinceStartup). 준비 응답 제한 시간 계산용</summary>
        public float LoadingSince;

        /// <summary>방을 만든 시각 (Time.realtimeSinceStartup). 참가자 입장 제한 시간(WaitingPlayers) 계산용</summary>
        public float CreatedAt;

        public IEnumerable<NetworkConnectionToClient> Connections =>
            Players.Values.Where(slot => slot.Connected).Select(slot => slot.Connection);

        /// <summary>클라이언트에 보낼 전투 시작 정보. 맵은 메인 서버가 보낸 바이트·해시 그대로 (클라이언트가 해시로 확인)</summary>
        public BattleStart CreateBattleStart()
        {
            var start = new BattleStart { MapData = Setup.MapData, MapSha256 = Setup.MapSha256, RoomNo = Setup.RoomNo };
            start.PlayerIds.AddRange(Setup.PlayerIds);
            return start;
        }

        /// <summary>씬 전환 때 보내는 시작 정보: 새 스테이지의 첫 맵과 방 번호 (2스테이지 = 3)</summary>
        internal BattleStart CreateStageStart()
        {
            var start = new BattleStart { MapData = Stage.Maps[0].MapData, MapSha256 = Stage.Maps[0].MapSha256, RoomNo = Setup.RoomNo, FirstRoom = StageTwoLayout.Room };
            start.PlayerIds.AddRange(Setup.PlayerIds);
            return start;
        }
    }
}
