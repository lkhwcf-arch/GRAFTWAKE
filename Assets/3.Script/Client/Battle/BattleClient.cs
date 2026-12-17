using System;
using System.Threading.Tasks;
using Google.Protobuf;
using Mirror;
using N3.Client.Network;
using N3.Protocol.V1;
using N3.Shared.Config;
using N3.Shared.Content;
using N3.Shared.Network;
using UnityEngine;

namespace N3.Client.Battle
{
    /// <summary>
    /// 전투 서버 접속. 메인 서버에서 방이 ROOM_STATE_STARTED가 되면 Connect를 호출합니다.
    /// 접속(재접속 포함)할 때마다 메인 서버에서 새 입장권(POST rooms/battle-ticket, 1회용)을 받아 보냅니다.
    /// 전투 서버는 입장권 안의 방·플레이어만 믿습니다. room_id·player_id 인자는 표시와 로그용입니다.
    /// 주소는 접속 설정(NetworkProfiles.LoadActive)에서 읽습니다.
    /// 동기화 기준은 메인 서버 생존 신호와 같습니다: SyncRetrySeconds 간격으로 다시 시도하고, 마지막 성공 뒤 SyncExpireSeconds가 지나면 실패로 닫습니다 (Tick).
    /// 서버는 따로 재접속 대기 5초·수락 3회 제한을 둡니다 (임시 규칙, 설계 5.4). 서버가 이탈로 판정하면 바로 닫힙니다.
    /// 서버가 보낸 BattleStart/BattleEnd와 마지막으로 받아들인 BattleSnapshot을 사본으로 보관합니다.
    /// BattleStart는 맵(크기·sha256·파싱·map_id·내용 검사 MapCheck)까지 확인된 것만 받아들이고, 아니면 BattleStarted 없이 실패(BattleReady)를 알리고 닫습니다.
    /// 맵·씬 준비 결과는 ReportReady로 서버에 알립니다. 서버는 참가자 모두 준비돼야 전투(이동·스냅샷)를 시작하고, 실패면 BattleEnd(사유)로 방을 닫습니다.
    /// 전투는 PlayerInput(의도) → 서버 판정 → BattleSnapshot(전체 상태)·BattleEvents(발사 등, 신뢰 채널) 계약을 따릅니다. 클라이언트는 판정하지 않습니다.
    ///
    /// 스냅샷 계약 (비신뢰 채널, 초당 20회):
    /// - 전투 중일 때만 받습니다. tick은 uint32 순환 비교로 이전 값보다 새로울 때만 받고, 늦게 온 것·중복은 버립니다.
    /// - 패킷 전체를 검사한 뒤에만 상태를 바꿉니다: 빈/중복 player_id, BattleStart 명단에 없는 id, 위치 없음, NaN/무한대 좌표면 통째로 버립니다.
    /// - tick 기준·보관 사본은 BeginSession, BattleStart(재접속 포함), 연결 끊김, BattleEnd, Close, 정적 초기화 때 비웁니다.
    ///
    /// 종료 계약:
    /// - Close는 세션 소유권만 즉시 풀고 매니저를 단일 종료 소유자(_closing)로 넘깁니다. 이후 패킷/콜백은 무시됩니다.
    /// - CloseAsync가 Mirror 콜백 밖(Task.Yield 이후)에서 StopClient(최대 5초) -> Destroy -> Unity null 확인 순으로 정리합니다.
    /// - Closed는 매니저가 실제로 파괴된 뒤에만 발생합니다. 그때까지 IsActive/IsClosing은 true이고 Connect는 예외를 던집니다.
    /// - Connect가 매니저를 만든 뒤 예외를 던지면 같은 종료 경로를 탑니다: 예외는 다시 던지고, 정리가 끝나면 Closed가 발생합니다.
    /// </summary>
    public static class BattleClient
    {
        /// <summary>다시 시도하는 간격. 전투 서버 → 메인 서버 생존 신호(2초)와 같은 값</summary>
        public const float SyncRetrySeconds = 2f;
        /// <summary>마지막 성공 뒤 이 시간 동안 동기화하지 못하면 실패로 닫음. 메인 서버 생존 신호 만료(10초)와 같은 값</summary>
        public const float SyncExpireSeconds = 10f;
        const float CloseTimeoutSeconds = 5f;

        static ClientNetworkManager _manager;
        static ClientNetworkManager _closing;
        static ClientNetworkManager _joinHandlerOwner;
        static ClientNetworkManager _battleHandlerOwner;
        static bool _joined;
        static bool _reconnectPending;
        static bool _reconnecting;  // 끊긴 뒤 다시 입장 승인을 받을 때까지 (첫 접속 실패 포함)
        static bool _synced;        // 이번 세션에서 스냅샷을 한 번이라도 받음 (그 전에는 상대 준비를 기다리는 중일 수 있음)
        static float _syncLost;     // 마지막 동기화 성공 뒤 지난 시간 (Tick)
        static bool _battleActive;
        static BattleStart _latestStart;
        static MapDefinition _latestMap;
        static BattleEnd _latestEnd;
        static BattleSnapshot _latestSnapshot;
        // 다음 PlayerInput.seq. 세션(BeginSession)·정적 초기화 때 0, 재접속은 유지. 실제로 보낸 뒤에만 증가합니다
        static uint _nextInputSeq;

        public static string RoomId { get; private set; }
        public static string PlayerId { get; private set; }
        public static string Status { get; private set; } = "대기";

        public static event Action<JoinBattleResult> JoinResult;
        public static event Action<BattleStart> BattleStarted;
        public static event Action<BattleEnd> BattleEnded;
        /// <summary>검사를 통과한 새 tick의 방 전체 상태 (초당 20회). 위치는 서버가 계산한 값입니다. 인자는 보관본과 별개 객체입니다.</summary>
        public static event Action<BattleSnapshot> SnapshotReceived;
        /// <summary>전투 중 한 스텝에 생긴 일 (발사·탄 끝·살점, 신뢰 채널). 표시는 해당 tick을 재생할 때 합니다.</summary>
        public static event Action<BattleEvents> EventsReceived;
        /// <summary>재접속을 포기했거나 전투가 끝나 연결이 닫히고, 이전 매니저 정리까지 끝났을 때. 로비로 돌아가 폴링을 재개합니다.</summary>
        public static event Action<string> Closed;

        /// <summary>세션이 살아 있거나 아직 정리 중이면 true. false가 되어야 Connect할 수 있습니다.</summary>
        public static bool IsActive => !ReferenceEquals(_manager, null) || IsClosing;
        /// <summary>Close 이후 Mirror 정리/매니저 파괴를 기다리는 중이면 true (Closed 전).</summary>
        public static bool IsClosing => !ReferenceEquals(_closing, null);
        /// <summary>마지막 동기화 성공 뒤 지난 시간(초). 성공하면 0으로 돌아가고, SyncExpireSeconds가 되면 세션이 닫힙니다.</summary>
        public static float SyncLostSeconds => _syncLost;
        // 입장 전·재접속 중에는 입장 승인을, 전투 중에는 스냅샷을 기다립니다. 상대의 입장·씬 준비를 기다리는 동안은 세지 않습니다.
        static bool AwaitingSync => _reconnecting || !_joined || (_battleActive && _synced &&
            _latestSnapshot?.Phase != BattlePhase.Complete && _latestSnapshot?.Phase != BattlePhase.Failed);
        /// <summary>마지막 종료가 실패(끊김·입장 거절·서버의 비정상 종료)였으면 true. 정상 종료·직접 종료면 false. Closed 안에서 읽습니다.</summary>
        public static bool ClosedByFailure { get; private set; }
        /// <summary>서버 BattleStart 수신 후 BattleEnd 수신(또는 연결 종료) 전까지 true.</summary>
        public static bool IsBattleActive => _battleActive;
        /// <summary>마지막으로 받은 서버 BattleStart 사본 (없으면 null).</summary>
        public static BattleStart LatestBattleStart => _latestStart?.Clone();
        /// <summary>마지막 BattleStart의 맵 (크기·해시·파싱·map_id 확인 통과, BattleStart가 없으면 null). 메인 서버 → 전투 서버 → 클라이언트로 온 같은 바이트입니다.</summary>
        public static MapDefinition LatestMap => _latestMap?.Clone();
        /// <summary>마지막으로 받은 서버 BattleEnd 사본 (없으면 null).</summary>
        public static BattleEnd LatestBattleEnd => _latestEnd?.Clone();
        public static BattleResult FinalResult { get; private set; }
        /// <summary>현재 전투에서 마지막으로 받아들인 BattleSnapshot 사본 (없거나 비운 뒤면 null).</summary>
        public static BattleSnapshot LatestSnapshot => _latestSnapshot?.Clone();

        public static void Connect(string roomId, string playerId)
        {
            if (IsActive) throw new InvalidOperationException(IsClosing ? "이전 전투 연결을 정리하는 중입니다. Closed 이후 다시 접속하세요." : "이미 전투 서버에 접속 중입니다.");
            if (string.IsNullOrWhiteSpace(roomId)) throw new ArgumentException("room_id가 비어 있습니다.", nameof(roomId));
            if (string.IsNullOrWhiteSpace(playerId)) throw new ArgumentException("player_id가 비어 있습니다.", nameof(playerId));
            // 다른(또는 Destroy 대기 중인) NetworkManager가 singleton이면 새 매니저는 Awake에서 스스로 파괴되므로 시작하지 않습니다.
            if (NetworkClient.active || NetworkManager.singleton != null)
                throw new InvalidOperationException("다른 NetworkManager 또는 Mirror 클라이언트가 아직 살아 있습니다.");
            var profile = NetworkProfiles.LoadActive();
            ClientNetworkManager manager = null;
            try
            {
                manager = BattleNetwork.CreateManager<ClientNetworkManager, ClientBattleAuthenticator>((ushort)profile.BattleServerPort);
                manager.networkAddress = profile.BattleServerHost;
                BeginSession(manager, roomId, playerId);
                SetStatus($"접속 중: {profile.BattleServerHost}:{profile.BattleServerPort}");
                manager.StartClient();
                // 트랜스포트가 동기적으로 실패했으면 이미 다시 시도를 예약했습니다(_reconnectPending). 세션이 살아 있는데 시작되지 않았으면 오류입니다.
                if (IsCurrentSession(manager) && !_reconnectPending && (!NetworkClient.active || !ReferenceEquals(NetworkManager.singleton, manager)))
                    throw new InvalidOperationException("Mirror 클라이언트가 시작되지 않았습니다 (주소/트랜스포트/싱글톤 확인).");
            }
            catch (Exception e)
            {
                if (!ReferenceEquals(manager, null))
                {
                    if (IsCurrentSession(manager)) Close("접속 시작 실패: " + e.Message);
                    else if (!IsClosing) BeginClose(manager, "접속 시작 실패: " + e.Message, true);
                }
                throw;
            }
        }

        public static void Disconnect() => Close("직접 종료", false);

        internal static void BeginSession(ClientNetworkManager manager, string roomId, string playerId)
        {
            _manager = manager;
            RoomId = roomId;
            PlayerId = playerId;
            _joined = false;
            _reconnectPending = false;
            _reconnecting = false;
            _synced = false;
            _syncLost = 0f;
            ClosedByFailure = false;
            _battleActive = false;
            _latestStart = null;
            _latestMap = null;
            _latestEnd = null;
            FinalResult = null;
            _latestSnapshot = null;
            _nextInputSeq = 0;
        }

        internal static bool IsCurrentSession(ClientNetworkManager owner) =>
            !ReferenceEquals(owner, null) && ReferenceEquals(owner, _manager);

        internal static bool ClaimJoinHandler(ClientNetworkManager owner)
        {
            if (!IsCurrentSession(owner)) return false;
            _joinHandlerOwner = owner;
            return true;
        }

        internal static bool ReleaseJoinHandler(ClientNetworkManager owner)
        {
            if (ReferenceEquals(owner, null) || !ReferenceEquals(owner, _joinHandlerOwner)) return false;
            _joinHandlerOwner = null;
            return true;
        }

        internal static void HandleJoinResponse(ClientNetworkManager owner, byte[] data, Action accept)
        {
            if (!IsCurrentSession(owner)) return;
            JoinBattleResult result;
            try
            {
                result = JoinBattleResponse.Parser.ParseFrom(data).Result;
            }
            catch (Exception e) when (e is InvalidProtocolBufferException || e is ArgumentNullException)
            {
                Close("잘못된 입장 응답: " + e.Message);
                return;
            }
            if (result == JoinBattleResult.Unspecified || !Enum.IsDefined(typeof(JoinBattleResult), result))
            {
                Close("알 수 없는 입장 결과: " + (int)result);
                return;
            }
            if (result == JoinBattleResult.Accepted)
            {
                accept?.Invoke();
                if (!IsCurrentSession(owner)) return;
                _joined = true;
                _reconnecting = false;
                _syncLost = 0f;
                SetStatus("입장 완료, 다른 참가자를 기다리는 중");
                JoinResult?.Invoke(result);
            }
            else if (result == JoinBattleResult.AlreadyConnected && _reconnecting)
            {
                // 서버가 이전 연결이 끊긴 것을 아직 모름: 서버가 이 연결을 끊으면 OnDisconnected가 다시 시도
                SetStatus("이전 연결이 서버에 남아 있어 다시 시도합니다");
            }
            else
            {
                JoinResult?.Invoke(result);
                if (IsCurrentSession(owner)) Close("입장 거절: " + result);
            }
        }

        /// <summary>
        /// 검사(파싱·맵 크기·sha256·맵 파싱·map_id·맵 내용)를 모두 통과한 BattleStart만 보관·활성화하고 BattleStarted를 알립니다.
        /// 하나라도 실패하면(이전에 정상 BattleStart를 받았어도) 보관본을 비우고 비활성 상태로 서버에 실패를 알린 뒤 닫습니다 (같은 데이터라 다시 시도하지 않음).
        /// 맵 없이 전투에 들어가지 않습니다.
        /// </summary>
        internal static void HandleBattleStart(ClientNetworkManager owner, byte[] data)
        {
            if (!IsCurrentSession(owner)) return;
            var error = ReadStart(data, out var start, out var map);
            if (error != null)
            {
                _battleActive = false;
                _latestStart = null;
                _latestMap = null;
                _latestSnapshot = null;
                Debug.LogError("[BattleClient] BattleStart 거절: " + error);
                ReportReady(false, "잘못된 전투 시작 정보: " + error); // 서버가 BattleEnd로 닫음. 오지 않으면 스스로 닫음
                return;
            }
            _latestStart = start.Clone();
            _latestMap = map;
            _latestSnapshot = null; // 새 전투·재접속: 이전 tick 기준을 버림
            _battleActive = true;
            _syncLost = 0f;
            SetStatus("전투 중: " + string.Join(", ", start.PlayerIds));
            BattleStarted?.Invoke(start);
        }

        // 메인 서버 BattleSetupCheck와 같은 한도 (클라이언트는 서버 어셈블리를 참조하지 않으므로 값만 맞춤)
        const int MaxMapBytes = 512 * 1024;
        const int Sha256Bytes = 32;

        /// <summary>스모크 -n3SmokeBadMap 전용: 받은 맵의 첫 바이트를 바꿔 해시 불일치(맵 로드 실패) 경로를 실제 서버와 탑니다</summary>
        internal static bool CorruptMapForSmoke;

        /// <summary>BattleStart와 그 맵을 읽고 확인합니다. 통과하면 null, 아니면 거절 사유.</summary>
        static string ReadStart(byte[] data, out BattleStart start, out MapDefinition map)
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
            if (CorruptMapForSmoke)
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

        internal static void HandleBattleEnd(ClientNetworkManager owner, byte[] data)
        {
            if (!IsCurrentSession(owner)) return;
            BattleEnd end;
            try
            {
                end = BattleEnd.Parser.ParseFrom(data);
            }
            catch (Exception e) when (e is InvalidProtocolBufferException || e is ArgumentNullException)
            {
                Debug.LogWarning("[BattleClient] 잘못된 BattleEnd 무시: " + e.Message);
                return;
            }
            _latestEnd = end.Clone();
            FinalResult = BattleResult.Create(_latestStart, _latestSnapshot, end);
            _battleActive = false;
            _latestSnapshot = null;
            BattleEnded?.Invoke(end);
            if (IsCurrentSession(owner))
                Close(string.IsNullOrEmpty(end.Reason) ? "전투 종료, 승자: " + string.Join(", ", end.WinnerIds) : "전투 종료: " + end.Reason,
                    !string.IsNullOrEmpty(end.Reason)); // 사유가 있으면 비정상 종료
        }

        internal static void HandleSnapshot(ClientNetworkManager owner, byte[] data)
        {
            if (!IsCurrentSession(owner) || !_battleActive) return;
            BattleSnapshot snapshot;
            try
            {
                snapshot = BattleSnapshot.Parser.ParseFrom(data);
            }
            catch (Exception e) when (e is InvalidProtocolBufferException || e is ArgumentNullException)
            {
                Debug.LogWarning("[BattleClient] 잘못된 스냅샷 무시: " + e.Message);
                return; // 비신뢰 채널이라 다음 스냅샷을 기다림
            }
            // 늦게 도착했거나 중복된 tick은 조용히 버립니다 (비신뢰 채널의 정상 상황).
            if (_latestSnapshot != null && !IsNewerTick(snapshot.Tick, _latestSnapshot.Tick)) return;
            var invalid = FindSnapshotError(snapshot);
            if (invalid != null)
            {
                Debug.LogWarning($"[BattleClient] 스냅샷 무시 (tick {snapshot.Tick}): {invalid}");
                return; // tick·보관본을 바꾸지 않음
            }
            _latestSnapshot = snapshot.Clone();
            _synced = true;
            _syncLost = 0f;
            SnapshotReceived?.Invoke(snapshot);
        }

        internal static void HandleEvents(ClientNetworkManager owner, byte[] data)
        {
            if (!IsCurrentSession(owner) || !_battleActive) return;
            BattleEvents events;
            try
            {
                events = BattleEvents.Parser.ParseFrom(data);
            }
            catch (Exception e) when (e is InvalidProtocolBufferException || e is ArgumentNullException)
            {
                Debug.LogWarning("[BattleClient] 잘못된 전투 이벤트 무시: " + e.Message);
                return;
            }
            EventsReceived?.Invoke(events);
        }

        /// <summary>uint32 순환을 고려해 tick이 last보다 뒤면 true (차이 2^31 미만을 앞으로 봄).</summary>
        internal static bool IsNewerTick(uint tick, uint last) => unchecked((int)(tick - last)) > 0;

        static readonly System.Collections.Generic.HashSet<string> SeenIds = new System.Collections.Generic.HashSet<string>(StringComparer.Ordinal);
        static readonly System.Collections.Generic.HashSet<uint> SeenMonsters = new System.Collections.Generic.HashSet<uint>();

        /// <summary>스냅샷 전체를 검사합니다. 문제가 없으면 null, 있으면 첫 번째 사유.</summary>
        static string FindSnapshotError(BattleSnapshot snapshot)
        {
            var roster = _latestStart?.PlayerIds;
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

        /// <summary>
        /// 입력 의도(이동·조준·공격·무기·누름 횟수)를 서버로 보냅니다 (전투 중·연결 중일 때만, 비신뢰 채널). 위치·판정은 서버가 합니다.
        /// null·NaN·무한대 입력은 보내지 않고, 방향 길이는 1 이하로 줄여 보냅니다. 비신뢰 채널이라 정지(0) 입력도 도착이 보장되지 않습니다.
        /// 호출자가 준 seq는 무시하고 세션이 소유한 seq(0부터, uint32 순환)를 붙입니다. 보내지 않은 호출은 seq를 쓰지 않습니다.
        /// </summary>
        public static void SendInput(PlayerInput input)
        {
            if (!TryNormalizeInput(input, out var moveX, out var moveZ) || !float.IsFinite(input.AimYaw)) return;
            if (!_battleActive || !NetworkClient.isConnected) return;
            var sent = input.Clone();
            sent.MoveX = moveX;
            sent.MoveZ = moveZ;
            sent.Seq = _nextInputSeq;
            NetworkClient.Send(new PlayerInputPacket { Data = BattleNetwork.Pack(sent) }, Channels.Unreliable);
            _nextInputSeq = unchecked(_nextInputSeq + 1);
        }

        /// <summary>실패를 알린 뒤 서버의 BattleEnd를 기다리는 시간. 그 안에 오지 않으면 스스로 닫습니다</summary>
        const int ReadyFailCloseMs = 3000;

        /// <summary>
        /// BattleStart를 받은 뒤 맵·씬 준비 결과를 서버로 보냅니다 (신뢰 채널). 재접속으로 BattleStart를 다시 받으면 다시 보냅니다.
        /// 실패(ok=false)면 전투를 비활성으로 두고, 서버가 BattleEnd(사유)로 방을 닫기를 기다립니다. ReadyFailCloseMs 안에 오지 않으면 스스로 닫습니다.
        /// </summary>
        public static void ReportReady(bool ok, string reason = null)
        {
            var manager = _manager;
            if (ReferenceEquals(manager, null)) return;
            if (NetworkClient.isConnected)
                NetworkClient.Send(new BattleReadyPacket { Data = BattleNetwork.Pack(new BattleReady { Ok = ok, Reason = reason ?? "" }) });
            if (ok)
            {
                Debug.Log("[BattleClient] 맵·씬 준비 완료를 서버에 알림");
                return;
            }
            Debug.LogWarning("[BattleClient] 맵·씬 준비 실패를 서버에 알림: " + reason);
            _battleActive = false;
            _latestSnapshot = null;
            SetStatus("맵·씬 준비 실패: " + reason);
            CloseAfterReadyFailure(manager, reason);
        }

        static async void CloseAfterReadyFailure(ClientNetworkManager manager, string reason)
        {
            await Task.Delay(ReadyFailCloseMs);
            if (ReferenceEquals(_manager, manager)) Close("맵·씬 준비 실패: " + reason); // 서버 BattleEnd가 먼저 왔으면 이미 닫힘
        }

        /// <summary>입력이 null이거나 유한하지 않으면 false. 길이가 1을 넘으면 방향을 유지한 채 1로 줄입니다 (큰 값 오버플로 방지로 double 계산).</summary>
        internal static bool TryNormalizeInput(PlayerInput input, out float moveX, out float moveZ)
        {
            moveX = moveZ = 0f;
            if (input == null || !float.IsFinite(input.MoveX) || !float.IsFinite(input.MoveZ)) return false;
            double x = input.MoveX, z = input.MoveZ;
            var length = Math.Sqrt(x * x + z * z);
            if (length > 1d)
            {
                x /= length;
                z /= length;
            }
            moveX = (float)x;
            moveZ = (float)z;
            return true;
        }

        internal static void RegisterBattleHandlers(ClientNetworkManager owner)
        {
            if (!IsCurrentSession(owner)) return;
            _battleHandlerOwner = owner;
            NetworkClient.ReplaceHandler<BattleStartPacket>(packet => HandleBattleStart(owner, packet.Data));
            NetworkClient.ReplaceHandler<BattleEndPacket>(packet => HandleBattleEnd(owner, packet.Data));
            // 스냅샷은 비신뢰 채널이라 신뢰 채널의 입장 승인보다 먼저 도착할 수 있습니다 (마지막 입장자: 승인과 동시에 전투 시작).
            // 인증 필수로 두면 Mirror가 그 연결을 끊으므로 인증 전에도 받고, BattleStart 전 스냅샷은 HandleSnapshot이 버립니다.
            NetworkClient.ReplaceHandler<BattleSnapshotPacket>(packet => HandleSnapshot(owner, packet.Data), false);
            NetworkClient.ReplaceHandler<BattleEventsPacket>(packet => HandleEvents(owner, packet.Data), false);
        }

        internal static void UnregisterBattleHandlers(ClientNetworkManager owner)
        {
            if (ReferenceEquals(owner, null) || !ReferenceEquals(owner, _battleHandlerOwner)) return;
            _battleHandlerOwner = null;
            NetworkClient.UnregisterHandler<BattleStartPacket>();
            NetworkClient.UnregisterHandler<BattleEndPacket>();
            NetworkClient.UnregisterHandler<BattleSnapshotPacket>();
            NetworkClient.UnregisterHandler<BattleEventsPacket>();
        }

        /// <summary>메인 서버에서 이 접속에 쓸 입장권을 받습니다 (로그인 토큰 필요).</summary>
        internal static Task<BattleTicket> FetchTicketAsync() => MainServerClient.PostAsync<BattleTicket>("rooms/battle-ticket");

        /// <summary>입장권을 받지 못했을 때. 메인 서버 연결 실패·5xx면 연결을 끊어 다시 시도하고, 그 밖(로그인 만료, 방 없음 등)이면 닫습니다.</summary>
        internal static void FailJoin(ClientNetworkManager owner, Exception error)
        {
            if (!IsCurrentSession(owner)) return;
            if (error is MainServerException http && (http.StatusCode == 0 || http.StatusCode >= 500) && NetworkClient.active)
            {
                Debug.LogWarning("[BattleClient] 입장권을 받지 못해 다시 시도합니다: " + error.Message);
                NetworkClient.Disconnect(); // → OnDisconnected
                return;
            }
            Close("입장권을 받지 못했습니다: " + error.Message);
        }

        /// <summary>매 프레임 ClientNetworkManager가 부릅니다. 동기화하지 못한 시간을 세고 SyncExpireSeconds가 되면 실패로 닫습니다.</summary>
        internal static void Tick(ClientNetworkManager owner, float deltaSeconds)
        {
            if (!IsCurrentSession(owner)) return;
            if (!AwaitingSync)
            {
                _syncLost = 0f;
                return;
            }
            _syncLost += Mathf.Min(deltaSeconds, 1f); // 앱이 멈춰 있던 시간은 최대 1초만 셈: 돌아온 뒤 다시 시도할 기회를 줌
            if (_syncLost >= SyncExpireSeconds)
                Close(_joined ? $"{SyncExpireSeconds}초 동안 동기화되지 않았습니다" : "전투 서버에 접속하지 못했습니다");
        }

        // Mirror의 OnClientDisconnect 안에서 호출됩니다. 여기서는 StopClient/StartClient/Destroy를 하지 않습니다.
        internal static async void OnDisconnected(ClientNetworkManager owner)
        {
            if (!IsCurrentSession(owner)) return;
            // 끊긴 즉시 입력·스냅샷을 멈춥니다. 재접속에 성공하면 서버가 BattleStart를 다시 보내 활성화합니다.
            _battleActive = false;
            _latestSnapshot = null;
            if (_reconnectPending) return;
            // 포기 시점은 여기서 정하지 않습니다: Tick이 SyncExpireSeconds에 닫습니다.
            _reconnectPending = true;
            _reconnecting = true;
            SetStatus($"전투 서버와 연결되지 않음, {SyncRetrySeconds}초 뒤 다시 접속");
            await Task.Delay(TimeSpan.FromSeconds(SyncRetrySeconds));
            // 기다리는 동안 만료/Disconnect/새 Connect가 일어났으면 이전 세션의 재접속은 버립니다.
            if (!IsCurrentSession(owner) || !_reconnectPending || owner == null) return;
            _reconnectPending = false;
            if (owner.mode != NetworkManagerMode.Offline || NetworkClient.active)
            {
                Close("재접속 실패: 이전 연결 정리가 끝나지 않았습니다");
                return;
            }
            try
            {
                owner.StartClient();
            }
            catch (Exception e)
            {
                Debug.LogException(e);
                if (IsCurrentSession(owner)) Close("재접속 실패: " + e.Message);
                return;
            }
            // 동기 실패 시 OnDisconnected가 다음 재시도를 이미 예약했을 수 있습니다(_reconnectPending).
            if (IsCurrentSession(owner) && !_reconnectPending && !NetworkClient.active)
                Close("재접속 실패: Mirror 클라이언트가 시작되지 않았습니다");
        }

        // 세션 소유권만 즉시 해제하고 정리는 CloseAsync에 넘깁니다 (Mirror 콜백 안에서 호출될 수 있음).
        static void Close(string reason, bool failure = true)
        {
            var manager = _manager;
            if (ReferenceEquals(manager, null)) return;
            _manager = null;
            _reconnectPending = false;
            _reconnecting = false;
            _syncLost = 0f;
            _battleActive = false;
            _latestSnapshot = null;
            UnregisterBattleHandlers(manager);
            if (ReleaseJoinHandler(manager)) NetworkClient.UnregisterHandler<JoinBattleResponsePacket>();
            SetStatus("종료 중: " + reason);
            BeginClose(manager, reason, failure);
        }

        static void BeginClose(ClientNetworkManager manager, string reason, bool failure)
        {
            if (IsClosing) throw new InvalidOperationException("이미 다른 전투 연결을 정리하는 중입니다.");
            _closing = manager;
            ClosedByFailure = failure;
            // Destroy 전에 GameObject를 잡아 둡니다 (매니저가 이미 파괴됐으면 null).
            GameObject originalGameObject = manager != null ? manager.gameObject : null;
            CloseAsync(manager, originalGameObject, reason);
        }

        // 메인 스레드(UnitySynchronizationContext)에서 실행. 매 await 뒤 소유자를 확인합니다 (Play 종료 시 ResetStatics가 _closing을 비움).
        static async void CloseAsync(ClientNetworkManager manager, GameObject originalGameObject, string reason)
        {
            try
            {
                await Task.Yield(); // Mirror 콜백 스택을 벗어남
                if (!ReferenceEquals(_closing, manager)) return;

                if (manager != null && manager.mode != NetworkManagerMode.Offline)
                {
                    manager.StopClient();
                    float deadline = Time.realtimeSinceStartup + CloseTimeoutSeconds;
                    while (manager != null && manager.mode != NetworkManagerMode.Offline)
                    {
                        if (Time.realtimeSinceStartup >= deadline)
                        {
                            Debug.LogError("[BattleClient] Mirror 클라이언트 정리가 " + CloseTimeoutSeconds + "초 안에 끝나지 않아 NetworkClient.Shutdown을 호출합니다.");
                            NetworkClient.Shutdown();
                            break;
                        }
                        await Task.Yield();
                        if (!ReferenceEquals(_closing, manager)) return;
                    }
                }

                if (originalGameObject != null) UnityEngine.Object.Destroy(originalGameObject);
                while (originalGameObject != null)
                {
                    await Task.Yield();
                    if (!ReferenceEquals(_closing, manager)) return;
                }
            }
            catch (Exception e)
            {
                // 정리 실패는 숨기지 않습니다. 소유자를 유지해 Connect가 명시적 예외로 막히게 합니다.
                Debug.LogException(e);
                if (ReferenceEquals(_closing, manager)) SetStatus("종료 정리 실패: " + e.Message);
                return;
            }

            _closing = null;
            if (ReferenceEquals(_manager, null)) SetStatus("종료: " + reason);
            try { Closed?.Invoke(reason); }
            catch (Exception e) { Debug.LogException(e); }
        }

        // 도메인 리로드 없는 Enter Play Mode에서 이전 플레이 상태가 남지 않도록 합니다 (이벤트 구독은 구독자 소유라 건드리지 않음).
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics()
        {
            _manager = null;
            _closing = null;
            _joinHandlerOwner = null;
            _battleHandlerOwner = null;
            _joined = false;
            _reconnectPending = false;
            _reconnecting = false;
            _synced = false;
            _syncLost = 0f;
            ClosedByFailure = false;
            _battleActive = false;
            _latestStart = null;
            _latestMap = null;
            _latestEnd = null;
            _latestSnapshot = null;
            FinalResult = null;
            _nextInputSeq = 0;
            CorruptMapForSmoke = false;
            RoomId = null;
            PlayerId = null;
            Status = "대기";
        }

        static void SetStatus(string status)
        {
            Status = status;
            Debug.Log("[BattleClient] " + status);
        }
    }

    public sealed class ClientNetworkManager : NetworkManager
    {
        public override void Update()
        {
            base.Update();
            BattleClient.Tick(this, Time.unscaledDeltaTime);
        }

        public override void OnStartClient() => BattleClient.RegisterBattleHandlers(this);

        public override void OnStopClient()
        {
            base.OnStopClient();
            BattleClient.UnregisterBattleHandlers(this);
        }

        public override void OnClientDisconnect()
        {
            base.OnClientDisconnect();
            BattleClient.OnDisconnected(this);
        }
    }

    public sealed class ClientBattleAuthenticator : NetworkAuthenticator
    {
        ClientNetworkManager _owner;

        ClientNetworkManager Owner
        {
            get
            {
                if (ReferenceEquals(_owner, null)) _owner = GetComponent<ClientNetworkManager>();
                return _owner;
            }
        }

        public override void OnStartClient()
        {
            var owner = Owner;
            if (!BattleClient.ClaimJoinHandler(owner)) return;
            NetworkClient.ReplaceHandler<JoinBattleResponsePacket>(
                packet => BattleClient.HandleJoinResponse(owner, packet.Data, ClientAccept), false);
        }

        public override void OnStopClient()
        {
            if (BattleClient.ReleaseJoinHandler(Owner)) NetworkClient.UnregisterHandler<JoinBattleResponsePacket>();
        }

        // 접속할 때마다 새 입장권을 받아 보냅니다 (1회용). 받는 동안 세션이 바뀌거나 연결이 끊겼으면 보내지 않습니다.
        public override async void OnClientAuthenticate()
        {
            var owner = Owner;
            if (!BattleClient.IsCurrentSession(owner)) return;
            BattleTicket ticket;
            try
            {
                ticket = await BattleClient.FetchTicketAsync();
            }
            catch (Exception e)
            {
                BattleClient.FailJoin(owner, e);
                return;
            }
            if (!BattleClient.IsCurrentSession(owner) || !NetworkClient.isConnected) return;
            NetworkClient.Send(new JoinBattleRequestPacket
            {
                Data = BattleNetwork.Pack(new JoinBattleRequest { Ticket = ticket }),
            });
        }
    }
}
