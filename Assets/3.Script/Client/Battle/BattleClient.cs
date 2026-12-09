using System;
using System.Threading.Tasks;
using Google.Protobuf;
using Mirror;
using N3.Client.Network;
using N3.Protocol.V1;
using N3.Shared.Config;
using N3.Shared.Network;
using UnityEngine;

namespace N3.Client.Battle
{
    /// <summary>
    /// 전투 서버 접속. 메인 서버에서 방이 ROOM_STATE_STARTED가 되면 Connect를 호출합니다.
    /// 접속(재접속 포함)할 때마다 메인 서버에서 새 입장권(POST rooms/battle-ticket, 1회용)을 받아 보냅니다.
    /// 전투 서버는 입장권 안의 방·플레이어만 믿습니다. room_id·player_id 인자는 표시와 로그용입니다.
    /// 주소는 접속 설정(NetworkProfiles.LoadActive)에서 읽습니다. 끊기면 최대 3번 다시 접속합니다 (임시 규칙, 설계 5.4).
    /// 서버가 보낸 BattleStart/BattleEnd만 상태로 보관합니다. 이동·맵 단계 동기화는 계약이 없어 구현하지 않습니다.
    ///
    /// 종료 계약:
    /// - Close는 세션 소유권만 즉시 풀고 매니저를 단일 종료 소유자(_closing)로 넘깁니다. 이후 패킷/콜백은 무시됩니다.
    /// - CloseAsync가 Mirror 콜백 밖(Task.Yield 이후)에서 StopClient(최대 5초) -> Destroy -> Unity null 확인 순으로 정리합니다.
    /// - Closed는 매니저가 실제로 파괴된 뒤에만 발생합니다. 그때까지 IsActive/IsClosing은 true이고 Connect는 예외를 던집니다.
    /// - Connect가 매니저를 만든 뒤 예외를 던지면 같은 종료 경로를 탑니다: 예외는 다시 던지고, 정리가 끝나면 Closed가 발생합니다.
    /// </summary>
    public static class BattleClient
    {
        const int ReconnectLimit = 3;
        const int ReconnectDelayMs = 1000;
        const float CloseTimeoutSeconds = 5f;

        static ClientNetworkManager _manager;
        static ClientNetworkManager _closing;
        static ClientNetworkManager _joinHandlerOwner;
        static ClientNetworkManager _battleHandlerOwner;
        static int _reconnects;
        static bool _joined;
        static bool _reconnectPending;
        static bool _battleActive;
        static BattleStart _latestStart;
        static BattleEnd _latestEnd;

        public static string RoomId { get; private set; }
        public static string PlayerId { get; private set; }
        public static string Status { get; private set; } = "대기";

        public static event Action<JoinBattleResult> JoinResult;
        public static event Action<BattleStart> BattleStarted;
        public static event Action<BattleEnd> BattleEnded;
        /// <summary>서버가 보낸 방 상태 (초당 20회). 위치는 서버가 계산한 값입니다.</summary>
        public static event Action<BattleSnapshot> SnapshotReceived;
        /// <summary>재접속을 포기했거나 전투가 끝나 연결이 닫히고, 이전 매니저 정리까지 끝났을 때. 로비로 돌아가 폴링을 재개합니다.</summary>
        public static event Action<string> Closed;

        /// <summary>세션이 살아 있거나 아직 정리 중이면 true. false가 되어야 Connect할 수 있습니다.</summary>
        public static bool IsActive => !ReferenceEquals(_manager, null) || IsClosing;
        /// <summary>Close 이후 Mirror 정리/매니저 파괴를 기다리는 중이면 true (Closed 전).</summary>
        public static bool IsClosing => !ReferenceEquals(_closing, null);
        /// <summary>서버 BattleStart 수신 후 BattleEnd 수신(또는 연결 종료) 전까지 true.</summary>
        public static bool IsBattleActive => _battleActive;
        /// <summary>마지막으로 받은 서버 BattleStart 사본 (없으면 null).</summary>
        public static BattleStart LatestBattleStart => _latestStart?.Clone();
        /// <summary>마지막으로 받은 서버 BattleEnd 사본 (없으면 null).</summary>
        public static BattleEnd LatestBattleEnd => _latestEnd?.Clone();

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
                // 트랜스포트가 동기적으로 실패해 이미 Close된 경우는 Closed로 알립니다. 세션이 살아 있는데 시작되지 않았으면 오류입니다.
                if (IsCurrentSession(manager) && (!NetworkClient.active || !ReferenceEquals(NetworkManager.singleton, manager)))
                    throw new InvalidOperationException("Mirror 클라이언트가 시작되지 않았습니다 (주소/트랜스포트/싱글톤 확인).");
            }
            catch (Exception e)
            {
                if (!ReferenceEquals(manager, null))
                {
                    if (IsCurrentSession(manager)) Close("접속 시작 실패: " + e.Message);
                    else if (!IsClosing) BeginClose(manager, "접속 시작 실패: " + e.Message);
                }
                throw;
            }
        }

        public static void Disconnect() => Close("직접 종료");

        internal static void BeginSession(ClientNetworkManager manager, string roomId, string playerId)
        {
            _manager = manager;
            RoomId = roomId;
            PlayerId = playerId;
            _reconnects = 0;
            _joined = false;
            _reconnectPending = false;
            _battleActive = false;
            _latestStart = null;
            _latestEnd = null;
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
                SetStatus("입장 완료, 다른 참가자를 기다리는 중");
                JoinResult?.Invoke(result);
            }
            else
            {
                JoinResult?.Invoke(result);
                if (IsCurrentSession(owner)) Close("입장 거절: " + result);
            }
        }

        internal static void HandleBattleStart(ClientNetworkManager owner, byte[] data)
        {
            if (!IsCurrentSession(owner)) return;
            BattleStart start;
            try
            {
                start = BattleStart.Parser.ParseFrom(data);
            }
            catch (Exception e) when (e is InvalidProtocolBufferException || e is ArgumentNullException)
            {
                Debug.LogWarning("[BattleClient] 잘못된 BattleStart 무시: " + e.Message);
                return;
            }
            _latestStart = start.Clone();
            _battleActive = true;
            SetStatus("전투 중: " + string.Join(", ", start.PlayerIds));
            BattleStarted?.Invoke(start);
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
            _battleActive = false;
            BattleEnded?.Invoke(end);
            if (IsCurrentSession(owner)) Close("전투 종료, 승자: " + string.Join(", ", end.WinnerIds));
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
                return; // 비신뢰 채널이라 다음 스냅샷을 기다림
            }
            SnapshotReceived?.Invoke(snapshot);
        }

        /// <summary>이동 입력을 서버로 보냅니다 (전투 중일 때만). 위치는 서버가 계산합니다.</summary>
        public static void SendInput(PlayerInput input)
        {
            if (!_battleActive || !NetworkClient.isConnected) return;
            NetworkClient.Send(new PlayerInputPacket { Data = BattleNetwork.Pack(input) }, Channels.Unreliable);
        }

        internal static void RegisterBattleHandlers(ClientNetworkManager owner)
        {
            if (!IsCurrentSession(owner)) return;
            _battleHandlerOwner = owner;
            NetworkClient.ReplaceHandler<BattleStartPacket>(packet => HandleBattleStart(owner, packet.Data));
            NetworkClient.ReplaceHandler<BattleEndPacket>(packet => HandleBattleEnd(owner, packet.Data));
            NetworkClient.ReplaceHandler<BattleSnapshotPacket>(packet => HandleSnapshot(owner, packet.Data));
        }

        internal static void UnregisterBattleHandlers(ClientNetworkManager owner)
        {
            if (ReferenceEquals(owner, null) || !ReferenceEquals(owner, _battleHandlerOwner)) return;
            _battleHandlerOwner = null;
            NetworkClient.UnregisterHandler<BattleStartPacket>();
            NetworkClient.UnregisterHandler<BattleEndPacket>();
            NetworkClient.UnregisterHandler<BattleSnapshotPacket>();
        }

        /// <summary>메인 서버에서 이 접속에 쓸 입장권을 받습니다 (로그인 토큰 필요).</summary>
        internal static Task<BattleTicket> FetchTicketAsync() => MainServerClient.PostAsync<BattleTicket>("rooms/battle-ticket");

        /// <summary>입장 요청을 보내기 전에 실패했을 때 (입장권 발급 실패 등)</summary>
        internal static void FailJoin(ClientNetworkManager owner, string reason)
        {
            if (IsCurrentSession(owner)) Close(reason);
        }

        // Mirror의 OnClientDisconnect 안에서 호출됩니다. 여기서는 StopClient/StartClient/Destroy를 하지 않습니다.
        internal static async void OnDisconnected(ClientNetworkManager owner)
        {
            if (!IsCurrentSession(owner) || _reconnectPending) return;
            // 입장 전에 끊긴 경우(서버 없음 등)와 재접속 횟수를 넘긴 경우는 다시 시도하지 않습니다.
            if (!_joined || _reconnects >= ReconnectLimit)
            {
                Close(_joined ? "재접속 횟수 초과" : "전투 서버에 접속하지 못했습니다");
                return;
            }
            _reconnects++;
            _reconnectPending = true;
            SetStatus($"연결 끊김, 재접속 시도 {_reconnects}/{ReconnectLimit}");
            await Task.Delay(ReconnectDelayMs);
            // 기다리는 동안 Disconnect/새 Connect가 일어났으면 이전 세션의 재접속은 버립니다.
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
        static void Close(string reason)
        {
            var manager = _manager;
            if (ReferenceEquals(manager, null)) return;
            _manager = null;
            _reconnectPending = false;
            _battleActive = false;
            UnregisterBattleHandlers(manager);
            if (ReleaseJoinHandler(manager)) NetworkClient.UnregisterHandler<JoinBattleResponsePacket>();
            SetStatus("종료 중: " + reason);
            BeginClose(manager, reason);
        }

        static void BeginClose(ClientNetworkManager manager, string reason)
        {
            if (IsClosing) throw new InvalidOperationException("이미 다른 전투 연결을 정리하는 중입니다.");
            _closing = manager;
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
            _reconnects = 0;
            _joined = false;
            _reconnectPending = false;
            _battleActive = false;
            _latestStart = null;
            _latestEnd = null;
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
                BattleClient.FailJoin(owner, "입장권을 받지 못했습니다: " + e.Message);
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
