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
    /// 입장 확인. 클라이언트가 보낸 JoinBattleRequest(room_id, player_id)를 메인 서버의 전투 준비 정보와 비교합니다.
    /// 현재는 player_id를 그대로 믿습니다 (메인 서버에도 로그인이 없음). 입장권 도입은 설계 8.1의 미정 사항입니다.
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
                result = await BattleServer.Instance.JoinAsync(connection, request);
                Debug.Log($"[BattleServer] 입장 요청: 방 {request.RoomId}, {request.PlayerId} → {result}");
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
