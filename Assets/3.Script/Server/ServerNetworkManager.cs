using System;
using Mirror;
using UnityEngine;

namespace N3.Server
{
    /// <summary>전투 서버용 NetworkManager. 방 단위 동기화(SceneInterestManagement)와 끊김 처리를 연결합니다.</summary>
    public sealed class ServerNetworkManager : NetworkManager
    {
        public override void Awake()
        {
            // 방마다 씬을 따로 두므로, 같은 씬(같은 방)의 객체만 그 방 플레이어에게 동기화합니다.
            gameObject.AddComponent<SceneInterestManagement>();
            base.Awake();
        }

        public override void OnServerDisconnect(NetworkConnectionToClient connection)
        {
            BattleServer.Instance?.OnDisconnected(connection);
            base.OnServerDisconnect(connection);
        }
    }

    /// <summary>Dedicated Server 빌드가 실행되면 환경 변수를 읽어 전투 서버를 시작합니다. 설정이 틀리면 종료 코드 1로 끝냅니다.</summary>
    static class BattleServerBootstrap
    {
        // 서버 프레임(틱) 상한. 화면이 없는 서버는 상한이 없으면 쉬지 않고 프레임을 돌려 CPU 코어 하나를 100% 씁니다.
        // Mirror도 서버 시작 시 sendRate(기본 60)로 맞추지만, 그 전 단계와 시작 실패 경로에서도 적용되도록 먼저 둡니다.
        const int ServerFrameRate = 60;

#if UNITY_SERVER && !UNITY_EDITOR
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Start()
        {
            Application.targetFrameRate = ServerFrameRate;
            KstLogHandler.Install(); // 이후 로그 앞에 한국 시간
            try
            {
                BattleServer.Run(ServerSettings.FromEnvironment());
            }
            catch (Exception e)
            {
                Debug.LogError("[BattleServer] 시작 실패: " + e.Message);
                Application.Quit(1);
            }
        }
#endif
    }
}
