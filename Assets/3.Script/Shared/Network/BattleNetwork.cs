using Google.Protobuf;
using kcp2k;
using Mirror;
using UnityEngine;

namespace N3.Shared.Network
{
    // 클라이언트 <-> 전투 서버 Mirror 메시지. 본문은 proto/n3/v1/battle.proto 메시지의 Protobuf 바이트입니다.
    // Mirror 내장 실시간 동기화(SyncVar, NetworkTransform)는 예외로 Mirror 방식을 씁니다.
    // 설계: N3_Server/docs/BATTLE_SERVER_DESIGN.md 5·6장
    public struct JoinBattleRequestPacket : NetworkMessage { public byte[] Data; }
    public struct JoinBattleResponsePacket : NetworkMessage { public byte[] Data; }
    public struct BattleStartPacket : NetworkMessage { public byte[] Data; }
    public struct BattleReadyPacket : NetworkMessage { public byte[] Data; }    // 클라 → 서버, 신뢰 채널 (맵·씬 준비 결과)
    public struct BattleEndPacket : NetworkMessage { public byte[] Data; }
    public struct PlayerInputPacket : NetworkMessage { public byte[] Data; }    // 클라 → 서버, 비신뢰 채널
    public struct BattleSnapshotPacket : NetworkMessage { public byte[] Data; } // 서버 → 클라, 비신뢰 채널 (패킷 하나를 넘으면 신뢰 채널)
    public struct BattleEventsPacket : NetworkMessage { public byte[] Data; }   // 서버 → 클라, 신뢰 채널 (발사·탄 끝·살점)

    public static class BattleNetwork
    {
        public const ushort DefaultPort = 7777;

        /// <summary>전투 서버 고정 계산 주기 (초당 30스텝, 기술 초기값). BattleSnapshot.tick은 마지막으로 계산한 스텝 번호입니다. 스냅샷 전송(초당 20회)과 별개입니다.</summary>
        public const int SimulationHz = 30;
        /// <summary>스텝 하나의 이동 계산용 시간 (float). 스텝 경계 판정은 SimulationHz로 합니다</summary>
        public const float SimulationStepSeconds = 1f / SimulationHz;

        /// <summary>
        /// 클라이언트와 서버가 같은 방식으로 NetworkManager를 만듭니다. NetworkManager·Authenticator는 네트워크 객체가 아니므로
        /// 서버와 클라이언트가 각자 다른 하위 클래스(Server/Client 어셈블리)를 씁니다.
        /// </summary>
        public static TManager CreateManager<TManager, TAuthenticator>(ushort port)
            where TManager : NetworkManager
            where TAuthenticator : NetworkAuthenticator
        {
            // 비활성 상태에서 구성한 뒤 켜야 Awake가 설정된 값(포트, Transport)으로 실행됩니다.
            var gameObject = new GameObject("N3 NetworkManager");
            gameObject.SetActive(false);
            var transport = gameObject.AddComponent<KcpTransport>();
            transport.port = port;
            // NetworkManager를 Authenticator보다 먼저 붙입니다. Authenticator는 [RequireComponent(NetworkManager)]라서
            // 먼저 붙이면 기본 NetworkManager가 자동으로 생기고, 우리 NetworkManager 하위 클래스는 붙지 않습니다.
            var manager = gameObject.AddComponent<TManager>();
            var authenticator = gameObject.AddComponent<TAuthenticator>();
            manager.transport = transport;
            manager.authenticator = authenticator;
            manager.autoCreatePlayer = false;
            gameObject.SetActive(true);
            return manager;
        }

        public static byte[] Pack(IMessage message) => message.ToByteArray();
    }
}
