using System;
using System.Threading.Tasks;
using Google.Protobuf;
using Mirror;
using N3.Protocol.V1;
using N3.Shared.Network;
using UnityEngine;

namespace N3.Server
{
    /// <summary>
    /// 입장 확인. JoinBattleRequest의 입장권(메인 서버 서명)을 먼저 확인하고, 맞을 때만 입장권 안의 방·플레이어로
    /// 메인 서버의 전투 준비 정보와 비교합니다. 클라이언트가 보낸 아이디를 따로 믿지 않습니다.
    /// </summary>
    public sealed class ServerBattleAuthenticator : NetworkAuthenticator
    {
        // 거절 응답이 클라이언트에 도착할 시간을 준 뒤 연결을 끊습니다.
        const int RejectDelayMs = 1000;

        public override void OnStartServer() =>
            NetworkServer.RegisterHandler<JoinBattleRequestPacket>(OnJoinRequest, false);

        public override void OnStopServer() =>
            NetworkServer.UnregisterHandler<JoinBattleRequestPacket>();

        // 입장 요청 메시지를 기다립니다.
        public override void OnServerAuthenticate(NetworkConnectionToClient connection) { }

        async void OnJoinRequest(NetworkConnectionToClient connection, JoinBattleRequestPacket packet)
        {
            if (connection.isAuthenticated) return;
            JoinBattleResult result;
            try
            {
                var request = JoinBattleRequest.Parser.ParseFrom(packet.Data);
                // 서명을 먼저 확인합니다. 틀린 입장권으로는 메인 서버를 부르지 않습니다.
                if (!BattleServer.Instance.Tickets.TryVerify(request.Ticket, out var ticket, out var reason))
                {
                    Debug.LogWarning($"[BattleServer] 입장권 거절: 연결 {connection.connectionId}, {reason}");
                    result = JoinBattleResult.InvalidTicket;
                }
                else
                {
                    result = await BattleServer.Instance.JoinAsync(connection, ticket.RoomId, ticket.PlayerId);
                    Debug.Log($"[BattleServer] 입장 요청: 방 {ticket.RoomId}, {ticket.PlayerId} → {result}");
                }
            }
            catch (Exception e) when (e is InvalidProtocolBufferException || e is ArgumentException)
            {
                Debug.LogWarning($"[BattleServer] 잘못된 입장 요청: 연결 {connection.connectionId}, {e.Message}");
                result = JoinBattleResult.ServerError;
            }
            if (!NetworkServer.connections.ContainsKey(connection.connectionId)) return;

            connection.Send(new JoinBattleResponsePacket { Data = BattleNetwork.Pack(new JoinBattleResponse { Result = result }) });
            if (result == JoinBattleResult.Accepted)
            {
                ServerAccept(connection);
                BattleServer.Instance.OnJoined(connection);
                return;
            }
            await Task.Delay(RejectDelayMs);
            if (NetworkServer.connections.ContainsKey(connection.connectionId)) ServerReject(connection);
        }
    }
}
