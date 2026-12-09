using System;
using System.Collections.Generic;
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
        // 접속 후 이 시간 안에 입장이 끝나지 않으면 끊습니다 (클라이언트가 입장권을 받는 시간 포함).
        const int AuthTimeoutMs = 10_000;
        // 입장 요청 최대 크기. 입장권은 200바이트 안팎입니다.
        const int JoinRequestMaxBytes = 1024;

        // 입장 요청을 처리 중이거나 거절해 끊기를 기다리는 연결. 한 연결의 요청은 한 번만 처리합니다.
        readonly HashSet<NetworkConnectionToClient> _handling = new();

        public override void OnStartServer() =>
            NetworkServer.RegisterHandler<JoinBattleRequestPacket>(OnJoinRequest, false);

        public override void OnStopServer() =>
            NetworkServer.UnregisterHandler<JoinBattleRequestPacket>();

        // 입장 요청 메시지를 기다립니다. 시간 안에 입장하지 않으면 끊습니다.
        public override async void OnServerAuthenticate(NetworkConnectionToClient connection)
        {
            await Task.Delay(AuthTimeoutMs);
            if (connection.isAuthenticated || !IsOpen(connection)) return;
            Debug.LogWarning($"[BattleServer] 입장 시간 초과: 연결 {connection.connectionId}");
            _handling.Remove(connection);
            ServerReject(connection);
        }

        static bool IsOpen(NetworkConnectionToClient connection) =>
            NetworkServer.connections.TryGetValue(connection.connectionId, out var current) && ReferenceEquals(current, connection);

        async void OnJoinRequest(NetworkConnectionToClient connection, JoinBattleRequestPacket packet)
        {
            if (connection.isAuthenticated) return;
            if (!_handling.Add(connection)) return; // 처리 중에 또 온 요청은 무시
            try
            {
                await HandleJoinAsync(connection, packet);
            }
            catch (Exception e)
            {
                Debug.LogException(e);
                if (IsOpen(connection) && !connection.isAuthenticated) ServerReject(connection);
            }
            finally
            {
                _handling.Remove(connection);
            }
        }

        async Task HandleJoinAsync(NetworkConnectionToClient connection, JoinBattleRequestPacket packet)
        {
            JoinBattleResult result;
            if (packet.Data == null || packet.Data.Length > JoinRequestMaxBytes)
            {
                Debug.LogWarning($"[BattleServer] 입장 요청 크기 초과: 연결 {connection.connectionId}, {packet.Data?.Length ?? 0}바이트");
                ServerReject(connection);
                return;
            }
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
            if (!IsOpen(connection)) return;

            connection.Send(new JoinBattleResponsePacket { Data = BattleNetwork.Pack(new JoinBattleResponse { Result = result }) });
            if (result == JoinBattleResult.Accepted)
            {
                ServerAccept(connection);
                BattleServer.Instance.OnJoined(connection);
                return;
            }
            await Task.Delay(RejectDelayMs);
            if (IsOpen(connection)) ServerReject(connection);
        }
    }
}
