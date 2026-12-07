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
#if UNITY_SERVER && !UNITY_EDITOR
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Start()
        {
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
