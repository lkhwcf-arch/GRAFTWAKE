using UnityEngine;
using UnityEngine.SceneManagement;

namespace N3.Shared.Maps
{
    /// <summary>
    /// 2스테이지 도착 자리와 바닥·벽 충돌, 승강기 시간. 씬에 충돌이 없어 코드로 놓습니다. 클라이언트(1인·LAN·전용 서버 접속)와 전투 서버가 같은 값을 쓰도록 한 곳에 둡니다.
    /// </summary>
    public static class StageTwoLayout
    {
        public const string GroundName = "Stage2 Arrival Collision";
        /// <summary>1-2 승강기 출발부터 바닥에 닿을 때까지 (Descend 클립 5.35초).</summary>
        public const float RideSeconds = 5.4f;
        /// <summary>스냅샷에서 2-1 의 방 번호 (1 = 1-1, 2 = 1-2, 3 = 2-1, 4 = 2-2, 5 = 2-3).</summary>
        public const int Room = 3;

        /// <summary>2-1 바닥. center.y 가 바닥 높이입니다.</summary>
        public static readonly Bounds Arena = new Bounds(Vector3.zero, new Vector3(34f, 2f, 30f));

        /// <summary>2-2 바닥 (씬의 2-2 Return Gallery).</summary>
        public static readonly Bounds SecondArena = new Bounds(new Vector3(0f, 0f, 50.26f), Arena.size);

        /// <summary>
        /// 방 번호(3부터)의 바닥.
        /// shortcut: 씬에 공간이 2-1·2-2 두 곳뿐이라 2-3 부터는 2-2 자리에서 이어 함, 2-3 공간이 생기면 추가
        /// </summary>
        public static Bounds RoomArena(int room) => room <= Room ? Arena : SecondArena;

        /// <summary>
        /// 씬에 같은 이름의 앵커가 없을 때 쓰는 스폰 자리 (방 가운데 기준, 북쪽 = 나아가는 +Z). 모르는 이름이면 null.
        /// shortcut: Stage2 씬에 MonsterSpawn_* 이 없어 1-2 배치를 본뜬 임시 값, 씬에 놓이면 그 자리를 씀
        /// </summary>
        public static Vector3? DefaultAnchor(string name) => name switch
        {
            "MonsterSpawn_West" => new Vector3(-9.5f, 0f, 0f), // 양옆 탱크 안쪽
            "MonsterSpawn_East" => new Vector3(9.5f, 0f, 0f),
            "MonsterSpawn_NorthWest" => new Vector3(-6f, 0f, 9.4f),
            "MonsterSpawn_NorthEast" => new Vector3(6f, 0f, 9.4f),
            "MonsterSpawn_North" => new Vector3(0f, 0f, 11.4f),
            _ => null,
        };

        const string ExitDoor = "Door_Hall_Exit";

        /// <summary>2-1 을 깨면: 2-2 로 가는 문 충돌을 끔 (서버와 클라이언트가 각자 부름).</summary>
        public static void OpenExit(Scene scene)
        {
            foreach (var root in scene.GetRootGameObjects())
                if (root.name == GroundName) root.transform.Find(ExitDoor).GetComponent<Collider>().enabled = false;
        }

        /// <summary>플레이어 번호(1, 2)별로 도착 승강기에 서는 바닥 위치.</summary>
        public static Vector3 PlayerStart(int playerId) => new Vector3(playerId == 1 ? -0.8f : 0.8f, 0f, -26.35f);

        /// <summary>도착 승강기·다리 바닥과 2-1 둘레 투명 벽을 씬에 놓습니다.</summary>
        public static void Ground(Scene scene)
        {
            var ground = new GameObject(GroundName);
            SceneManager.MoveGameObjectToScene(ground, scene);
            void Box(string name, float x, float y, float z, float width, float height, float depth)
            {
                var box = new GameObject(name).AddComponent<BoxCollider>();
                box.transform.SetParent(ground.transform, false);
                box.transform.position = new Vector3(x, y, z);
                box.size = new Vector3(width, height, depth);
            }
            // 도착 승강기 → 다리 → 2-1 입구 (안쪽 폭 3.4, 1-2 승강기와 같음)
            Box("Floor_Arrival", 0f, -0.5f, -21.7f, 6f, 1f, 13.6f);
            Box("Wall_Arrival_W", -2.2f, 3f, -21.7f, 1f, 7f, 13.4f);
            Box("Wall_Arrival_E", 2.2f, 3f, -21.7f, 1f, 7f, 13.4f);
            Box("Wall_Arrival_S", 0f, 3f, -28.95f, 5.4f, 7f, 1f);
            // 2-1 둘레. 남쪽은 입구만 틈, 북쪽 출구는 문(OpenExit)으로 닫힘
            Box("Wall_Hall_W", -17.5f, 3f, 0f, 1f, 7f, 32f);
            Box("Wall_Hall_E", 17.5f, 3f, 0f, 1f, 7f, 32f);
            Box("Wall_Hall_N_Left", -10.2f, 3f, 15.5f, 15.6f, 7f, 1f);
            Box("Wall_Hall_N_Right", 10.2f, 3f, 15.5f, 15.6f, 7f, 1f);
            Box(ExitDoor, 0f, 3f, 15.5f, 5f, 7f, 1f);
            Box("Wall_Hall_S_Left", -10.2f, 3f, -15.5f, 15.6f, 7f, 1f);
            Box("Wall_Hall_S_Right", 10.2f, 3f, -15.5f, 15.6f, 7f, 1f);
            Box("Wall_Entry_Left", -3.75f, 1.7f, -13.8f, 2.9f, 3.4f, 1.3f);
            Box("Wall_Entry_Right", 3.75f, 1.7f, -13.8f, 2.9f, 3.4f, 1.3f);
            // 2-1 출구 → 다리 → 2-2 입구
            Box("Floor_Bridge", 0f, -0.5f, 25.13f, 6f, 1f, 20.6f);
            Box("Wall_Bridge_W", -2.2f, 3f, 25.13f, 1f, 7f, 20.3f);
            Box("Wall_Bridge_E", 2.2f, 3f, 25.13f, 1f, 7f, 20.3f);
            // 2-2 둘레. 북쪽(3-1 방향)은 닫힘
            var z = SecondArena.center.z;
            Box("Wall_Second_W", -17.5f, 3f, z, 1f, 7f, 32f);
            Box("Wall_Second_E", 17.5f, 3f, z, 1f, 7f, 32f);
            Box("Wall_Second_N", 0f, 3f, z + 15.5f, 36f, 7f, 1f);
            Box("Wall_Second_S_Left", -10.2f, 3f, z - 15.5f, 15.6f, 7f, 1f);
            Box("Wall_Second_S_Right", 10.2f, 3f, z - 15.5f, 15.6f, 7f, 1f);
            Box("Wall_SecondEntry_Left", -3.75f, 1.7f, z - 13.8f, 2.9f, 3.4f, 1.3f);
            Box("Wall_SecondEntry_Right", 3.75f, 1.7f, z - 13.8f, 2.9f, 3.4f, 1.3f);
            Physics.SyncTransforms(); // 바로 서야 해서 다음 물리 갱신을 기다리지 않음
        }
    }
}
