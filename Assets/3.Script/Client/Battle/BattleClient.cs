using System;
using System.Threading.Tasks;
using Mirror;
using N3.Protocol.V1;
using N3.Shared.Config;
using N3.Shared.Network;
using UnityEngine;

namespace N3.Client.Battle
{
    /// <summary>
    /// 전투 서버 접속. 메인 서버에서 방이 ROOM_STATE_STARTED가 되면 room_id·player_id로 Connect를 호출합니다.
    /// 주소는 접속 설정(NetworkProfiles.LoadActive)에서 읽습니다. 끊기면 최대 3번 다시 접속합니다 (임시 규칙, 설계 5.4).
    /// </summary>
    public static class BattleClient
    {
        const int ReconnectLimit = 3;
        const int ReconnectDelayMs = 1000;

        static ClientNetworkManager _manager;
        static int _reconnects;
        static bool _joined;
        static bool _closing;

        public static string RoomId { get; private set; }
        public static string PlayerId { get; private set; }
        public static string Status { get; private set; } = "대기";

        public static event Action<JoinBattleResult> JoinResult;
        public static event Action<BattleStart> BattleStarted;
        public static event Action<BattleEnd> BattleEnded;
        /// <summary>재접속을 포기했거나 전투가 끝나 연결이 닫혔을 때. 로비로 돌아가 폴링을 재개합니다.</summary>
        public static event Action<string> Closed;

        public static bool IsActive => _manager != null;

        public static void Connect(string roomId, string playerId)
        {
            if (IsActive) throw new InvalidOperationException("이미 전투 서버에 접속 중입니다.");
            var profile = NetworkProfiles.LoadActive();
            RoomId = roomId;
            PlayerId = playerId;
            _reconnects = 0;
            _joined = false;
            _closing = false;
            _manager = BattleNetwork.CreateManager<ClientNetworkManager, ClientBattleAuthenticator>((ushort)profile.BattleServerPort);
            _manager.networkAddress = profile.BattleServerHost;
            SetStatus($"접속 중: {profile.BattleServerHost}:{profile.BattleServerPort}");
            _manager.StartClient();
        }

        public static void Disconnect() => Close("직접 종료");

        internal static void OnJoinResponse(JoinBattleResult result)
        {
            JoinResult?.Invoke(result);
            if (result == JoinBattleResult.Accepted)
            {
                _joined = true;
                SetStatus("입장 완료, 다른 참가자를 기다리는 중");
            }
            else
            {
                Close("입장 거절: " + result);
            }
        }

        internal static void RegisterHandlers()
        {
            NetworkClient.ReplaceHandler<BattleStartPacket>(packet =>
            {
                var start = BattleStart.Parser.ParseFrom(packet.Data);
                SetStatus("전투 중: " + string.Join(", ", start.PlayerIds));
                BattleStarted?.Invoke(start);
            });
            NetworkClient.ReplaceHandler<BattleEndPacket>(packet =>
            {
                var end = BattleEnd.Parser.ParseFrom(packet.Data);
                BattleEnded?.Invoke(end);
                Close("전투 종료, 승자: " + string.Join(", ", end.WinnerIds));
            });
        }

        internal static async void OnDisconnected()
        {
            if (_closing || _manager == null) return;
            // 입장 전에 끊긴 경우(서버 없음 등)와 재접속 횟수를 넘긴 경우는 다시 시도하지 않습니다.
            if (!_joined || _reconnects >= ReconnectLimit)
            {
                Close(_joined ? "재접속 횟수 초과" : "전투 서버에 접속하지 못했습니다");
                return;
            }
            _reconnects++;
            SetStatus($"연결 끊김, 재접속 시도 {_reconnects}/{ReconnectLimit}");
            await Task.Delay(ReconnectDelayMs);
            if (_closing || _manager == null) return;
            _manager.StartClient();
        }

        static void Close(string reason)
        {
            if (_manager == null) return;
            _closing = true;
            var manager = _manager;
            _manager = null;
            if (NetworkClient.active) manager.StopClient();
            UnityEngine.Object.Destroy(manager.gameObject);
            SetStatus("종료: " + reason);
            Closed?.Invoke(reason);
        }

        static void SetStatus(string status)
        {
            Status = status;
            Debug.Log("[BattleClient] " + status);
        }
    }

    public sealed class ClientNetworkManager : NetworkManager
    {
        public override void OnStartClient() => BattleClient.RegisterHandlers();

        public override void OnClientDisconnect()
        {
            base.OnClientDisconnect();
            BattleClient.OnDisconnected();
        }
    }

    public sealed class ClientBattleAuthenticator : NetworkAuthenticator
    {
        public override void OnStartClient() =>
            NetworkClient.ReplaceHandler<JoinBattleResponsePacket>(OnJoinResponse, false);

        public override void OnStopClient() =>
            NetworkClient.UnregisterHandler<JoinBattleResponsePacket>();

        public override void OnClientAuthenticate() =>
            NetworkClient.Send(new JoinBattleRequestPacket
            {
                Data = BattleNetwork.Pack(new JoinBattleRequest { RoomId = BattleClient.RoomId, PlayerId = BattleClient.PlayerId }),
            });

        void OnJoinResponse(JoinBattleResponsePacket packet)
        {
            var result = JoinBattleResponse.Parser.ParseFrom(packet.Data).Result;
            if (result == JoinBattleResult.Accepted) ClientAccept();
            BattleClient.OnJoinResponse(result);
        }
    }
}
