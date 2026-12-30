using System;
using System.Collections.Generic;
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

        /// <summary>2-1, 2-2, 2-3 이 +Z 로 같은 간격으로 이어짐 (씬의 방 물체 위치와 같음).</summary>
        const float RoomGap = 50.26f;
        const int RoomCount = 3;

        /// <summary>방 번호(3부터)의 바닥. 마지막 방보다 큰 번호는 마지막 방.</summary>
        public static Bounds RoomArena(int room) =>
            new Bounds(Arena.center + Vector3.forward * (RoomGap * Mathf.Clamp(room - Room, 0, RoomCount - 1)), Arena.size);

        /// <summary>
        /// 씬에 같은 이름의 앵커가 없을 때 쓰는 스폰 자리 (방 가운데 기준, 북쪽 = 나아가는 +Z). 모르는 이름이면 null. 씬의 세 방에는 MonsterSpawn_* 이 놓여 있어 앵커가 지워졌을 때만 씀
        /// </summary>
        public static Vector3? DefaultAnchor(string name) => name switch
        {
            "MonsterSpawn_West" => new Vector3(-8.5f, 0f, 0f), // 양옆 탱크 안쪽
            "MonsterSpawn_East" => new Vector3(8.5f, 0f, 0f),
            "MonsterSpawn_NorthWest" => new Vector3(-5.5f, 0f, 9.6f),
            "MonsterSpawn_NorthEast" => new Vector3(5.5f, 0f, 9.6f),
            "MonsterSpawn_North" => new Vector3(0f, 0f, 11.4f),
            _ => null,
        };

        const string AnchorPrefix = "MonsterSpawn_";

        /// <summary>씬에 놓인 스폰 앵커 전부. 방마다 같은 이름이 있음.</summary>
        public static List<(string name, Vector3 at)> FindAnchors(Scene scene)
        {
            var found = new List<(string, Vector3)>();
            foreach (var root in scene.GetRootGameObjects())
                foreach (var part in root.GetComponentsInChildren<Transform>(true))
                    if (part.name.StartsWith(AnchorPrefix, StringComparison.Ordinal)) found.Add((part.name, part.position));
            return found;
        }

        /// <summary>방의 스폰 앵커 바닥 위치: 그 방 바닥 안의 씬 앵커, 없으면 DefaultAnchor. 둘 다 없으면 예외.</summary>
        public static Vector3 Anchor(List<(string name, Vector3 at)> anchors, int room, string name)
        {
            var arena = RoomArena(room);
            foreach (var (anchor, at) in anchors)
                if (anchor == name && Inside(arena, at)) return at;
            return arena.center + (DefaultAnchor(name) ?? throw new InvalidOperationException($"스폰 앵커 '{name}' 이 씬에도 임시 자리에도 없습니다."));
        }

        /// <summary>방 바닥 안의 앵커 자리를 into 에 더함.</summary>
        public static void AnchorsIn(List<(string name, Vector3 at)> anchors, int room, List<Vector3> into)
        {
            var arena = RoomArena(room);
            foreach (var (_, at) in anchors)
                if (Inside(arena, at)) into.Add(at);
        }

        static bool Inside(Bounds arena, Vector3 at) =>
            Mathf.Abs(at.x - arena.center.x) < arena.extents.x && Mathf.Abs(at.z - arena.center.z) < arena.extents.z;

        static string ExitDoor(int room) => "Door_Exit_" + room;

        /// <summary>room 을 깨면: 다음 방으로 가는 문 충돌을 끔 (서버와 클라이언트가 각자 부름).</summary>
        public static void OpenExit(Scene scene, int room)
        {
            foreach (var root in scene.GetRootGameObjects())
                if (root.name == GroundName && root.transform.Find(ExitDoor(room)) is { } door) door.GetComponent<Collider>().enabled = false;
        }

        /// <summary>플레이어 번호(1, 2)별로 도착 승강기에 서는 바닥 위치.</summary>
        public static Vector3 PlayerStart(int playerId) => new Vector3(playerId == 1 ? -0.8f : 0.8f, 0f, -26.35f);

        /// <summary>도착 승강기·다리 바닥과 방 둘레 투명 벽을 씬에 놓습니다.</summary>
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
            for (int room = Room; room < Room + RoomCount; room++)
            {
                // 둘레. 남쪽은 입구만 틈, 북쪽 출구는 문(OpenExit)으로 닫힘. 마지막 방의 북쪽(3-1 방향)은 문이 없어 계속 닫힘
                var z = RoomArena(room).center.z;
                var last = room == Room + RoomCount - 1;
                Box("Wall_W_" + room, -17.5f, 3f, z, 1f, 7f, 32f);
                Box("Wall_E_" + room, 17.5f, 3f, z, 1f, 7f, 32f);
                Box("Wall_N_Left_" + room, -10.2f, 3f, z + 15.5f, 15.6f, 7f, 1f);
                Box("Wall_N_Right_" + room, 10.2f, 3f, z + 15.5f, 15.6f, 7f, 1f);
                Box(last ? "Wall_N_" + room : ExitDoor(room), 0f, 3f, z + 15.5f, 5f, 7f, 1f);
                Box("Wall_S_Left_" + room, -10.2f, 3f, z - 15.5f, 15.6f, 7f, 1f);
                Box("Wall_S_Right_" + room, 10.2f, 3f, z - 15.5f, 15.6f, 7f, 1f);
                Box("Wall_Entry_Left_" + room, -3.75f, 1.7f, z - 13.8f, 2.9f, 3.4f, 1.3f);
                Box("Wall_Entry_Right_" + room, 3.75f, 1.7f, z - 13.8f, 2.9f, 3.4f, 1.3f);
                if (last) continue;
                // 출구 → 다리 → 다음 방 입구
                var bridge = z + RoomGap * 0.5f;
                Box("Floor_Bridge_" + room, 0f, -0.5f, bridge, 6f, 1f, 20.6f);
                Box("Wall_Bridge_W_" + room, -2.2f, 3f, bridge, 1f, 7f, 20.3f);
                Box("Wall_Bridge_E_" + room, 2.2f, 3f, bridge, 1f, 7f, 20.3f);
            }
            Physics.SyncTransforms(); // 바로 서야 해서 다음 물리 갱신을 기다리지 않음
        }
    }
}
