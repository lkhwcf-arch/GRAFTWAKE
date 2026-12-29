using System;
using System.Collections.Generic;
using System.Linq;
using N3.Shared.Gimmicks;
using N3.Shared.Maps;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace N3.Server
{
    /// <summary>
    /// 방 씬(전투 씬 사본)에서 1-1·1-2 전투에 쓰는 위치와 문 콜라이더. 클라이언트 LAN 판정(LanStage)과 같은 물체 이름으로 찾습니다.
    /// 서버 빌드에는 클라이언트 스크립트(문 콜라이더 제어·테스트 큐브 이동)가 빠져 있어, 판정에 끼어드는 것을 여기서 정리합니다.
    /// 1-1 스폰 위치는 기획 JSON 에 앵커가 없어 아레나 범위에서 정하고, 1-2 는 방 JSON 의 anchorName 과 같은 이름의 씬 물체(GW_Stage1_1_2 아래 MonsterSpawn_*)를 씁니다.
    /// shortcut: Stage1 격벽 교대(클라이언트 Stage1ArenaPreview)는 서버에서 움직이지 않음, 격벽 판정이 정해지면 서버 상태로 보냄
    /// </summary>
    public sealed class ServerStage
    {
        const string ArenaDeck = "GW_S1_01_Arena_Deck", StartDeck = "ModulePart_Start_room_Walkable_deck", SecondArea = "GW_Stage1_1_2";
        const string ConnectorDoor = "Door_ConnectorGate", ExitDoor = "Door_ExitGate"; // 1-1 → 1-2 문(기믹을 풀면 열림), 1-2 → 다리 문(1-2 를 깨면 열림)
        const string SecondDeck = "GW_S1_1_2_ArenaDeck", LiftFloor = "Floor_Lift", AnchorPrefix = "MonsterSpawn_";
        const string TrialMonsters = "GW_Stage1_1_1_Monsters_Trial"; // 씬에 세워 둔 시범 몬스터

        /// <summary>판정용 몸통을 두는 곳.</summary>
        public Transform Root { get; private set; }
        /// <summary>웨이브가 벌어지는 1-1 바닥. center.y 가 바닥 높이입니다.</summary>
        public Bounds Arena { get; private set; }
        public Vector3 Gimmick { get; private set; }
        public bool AutoOpen { get; private set; }
        /// <summary>1-2 바닥.</summary>
        public Bounds SecondArena { get; private set; }

        Bounds _nextRoom;
        Vector3 _start;
        Bounds _lift;
        bool _two;
        Collider[] _connector, _exitDoor;
        readonly List<(string name, Vector3 at)> _hallAnchors = new List<(string, Vector3)>(); // 2스테이지: 방마다 같은 이름이 있을 수 있음
        readonly Dictionary<string, Vector3> _anchors = new Dictionary<string, Vector3>();

        /// <summary>참가자 순서(1, 2)별로 서는 바닥 위치.</summary>
        public Vector3 PlayerStart(int index) => _two ? StageTwoLayout.PlayerStart(index) : _start + Vector3.right * (index == 1 ? -1.5f : 1.5f);
        public bool InArena(Vector3 p) => Inside(Arena, p, 0.9f);
        public bool InNextRoom(Vector3 p) => Inside(_nextRoom, p, 1f);
        /// <summary>방 번호별 바닥 (1 = 1-1, 2 = 1-2, 3부터 2스테이지).</summary>
        public Bounds RoomArena(int room) => _two ? StageTwoLayout.RoomArena(room) : room == 1 ? Arena : SecondArena;
        public bool InRoom(int room, Vector3 p) => Inside(RoomArena(room), p, 0.9f);
        /// <summary>1-2 다리 끝, 2스테이지로 가는 승강기 위.</summary>
        public bool OnLift(Vector3 p) => Inside(_lift, p, 1f);

        /// <summary>방의 스폰 앵커 바닥 위치. 2스테이지는 그 방 바닥 안의 씬 앵커, 없으면 임시 자리(StageTwoLayout.DefaultAnchor). 둘 다 없으면 예외.</summary>
        public Vector3 Anchor(int room, string name)
        {
            if (!_two) return Anchor(name);
            var arena = RoomArena(room);
            foreach (var (anchor, at) in _hallAnchors)
                if (anchor == name && Inside(arena, at, 1f)) return at;
            return arena.center + (StageTwoLayout.DefaultAnchor(name) ?? throw new InvalidOperationException($"스폰 앵커 '{name}' 이 씬에도 임시 자리에도 없습니다."));
        }

        /// <summary>1-2 스폰 앵커의 바닥 위치. 씬에 없으면 예외.</summary>
        public Vector3 Anchor(string name) =>
            _anchors.TryGetValue(name, out var at) ? at : throw new InvalidOperationException($"씬의 GW_Stage1_1_2 아래에 스폰 앵커 '{name}' 이 없습니다.");

        static bool Inside(Bounds area, Vector3 p, float share) =>
            Mathf.Abs(p.x - area.center.x) < area.extents.x * share && Mathf.Abs(p.z - area.center.z) < area.extents.z * share;

        /// <summary>문 기믹을 풀면: 1-1 → 1-2 문 콜라이더를 끔 (클라이언트는 같은 때 문 열림 연출).</summary>
        public void OpenConnector()
        {
            foreach (var collider in _connector) collider.enabled = false;
        }

        /// <summary>1-2 를 깨면: 1-2 → 다리 문 콜라이더를 끔.</summary>
        public void OpenExit()
        {
            foreach (var collider in _exitDoor) collider.enabled = false;
        }

        /// <summary>2-1 을 깨면: 2-2 로 가는 문 충돌을 끔.</summary>
        public void OpenHallExit() => StageTwoLayout.OpenExit(Root.gameObject.scene);

        /// <summary>씬을 연 직후(Start 전): Stage2 의 검수용 반복 재생(바닥을 움직이고 충돌을 껐다 켬)을 멈춥니다. 플레이 어셈블리 밖이라 이름으로 찾습니다 (클라이언트 StageTwo.Install 과 같음).</summary>
        internal static void StopPreviews(Scene scene)
        {
            foreach (var part in scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<Transform>(true)))
                if (part.GetComponent("PerfusionHallPreview") is MonoBehaviour preview) preview.enabled = false;
        }

        static bool Usable(Bounds b) => b.size.x >= 1f && b.size.z >= 1f;

        static Bounds Union(IEnumerable<Bounds> boxes)
        {
            Bounds? union = null;
            foreach (var box in boxes)
            {
                if (union is Bounds u) { u.Encapsulate(box); union = u; }
                else union = box;
            }
            return union ?? default;
        }

        /// <summary>승강기로 도착한 2스테이지. 씬에 충돌이 없어 도착 바닥·벽을 놓습니다 (클라이언트 StageTwo.Install 과 같은 충돌).</summary>
        public static ServerStage PrepareStageTwo(Scene scene)
        {
            StopPreviews(scene);
            StageTwoLayout.Ground(scene);
            var root = new GameObject("Server Battle Bodies");
            SceneManager.MoveGameObjectToScene(root, scene);
            var stage = new ServerStage { Root = root.transform, Arena = StageTwoLayout.Arena, _two = true, _connector = new Collider[0], _exitDoor = new Collider[0] };
            foreach (var anchor in scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<Transform>(true)).Where(t => t.name.StartsWith(AnchorPrefix, StringComparison.Ordinal)))
                stage._hallAnchors.Add((anchor.name, anchor.position));
            return stage;
        }

        /// <summary>필요한 물체가 없으면 예외. 몸통을 만들기 전에 한 번 부릅니다.</summary>
        public static ServerStage Prepare(Scene scene, string gimmickKind, bool autoOpen = false)
        {
            var all = scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<Transform>()).ToArray();
            Transform Named(string name) => Array.Find(all, t => t.name == name) ?? throw new InvalidOperationException($"{scene.name} 씬에 '{name}' 이 없습니다.");
            var collision = Named(ConnectorDoor).parent; // 1-1 충돌 묶음 (바닥 콜라이더 Floor_*)
            var secondCollision = Named(ExitDoor).parent; // 1-2 충돌 묶음
            // 화면 메시 범위(LAN 판정과 같음). Linux 서버 빌드의 메시 제거로 크기가 없으면 같은 바닥의 콜라이더 범위를 씀
            Bounds Deck(string name, string floor, Transform group)
            {
                var bounds = Union(Named(name).GetComponentsInChildren<Renderer>().Select(r => r.bounds));
                if (!Usable(bounds))
                    bounds = Union(group.GetComponentsInChildren<Collider>().Where(c => c.name.StartsWith(floor)).Select(c => c.bounds));
                if (!Usable(bounds)) throw new InvalidOperationException($"'{name}' 의 바닥 메시와 '{floor}*' 바닥 콜라이더가 모두 없습니다.");
                return new Bounds(new Vector3(bounds.center.x, bounds.max.y, bounds.center.z), bounds.size);
            }
            var door = all.Select(t => t.GetComponent<Gimmick>()).FirstOrDefault(g => g && g.Kind == gimmickKind);
            if (!door && !autoOpen) throw new InvalidOperationException($"{scene.name} 씬에 '{gimmickKind}' 기믹이 없습니다.");

            // 씬에 있던 캐릭터 몸통(로컬 테스트 큐브 등)과 시범 몬스터는 판정에 쓰지 않음
            foreach (var body in all.SelectMany(t => t.GetComponents<CharacterController>())) body.enabled = false;
            foreach (var trial in all.Where(t => t.name == TrialMonsters)) trial.gameObject.SetActive(false);

            var root = new GameObject("Server Battle Bodies");
            SceneManager.MoveGameObjectToScene(root, scene);
            var second = Named(SecondArea);
            var stage = new ServerStage
            {
                Root = root.transform,
                Arena = Deck(ArenaDeck, "Floor_Arena", collision),
                SecondArena = Deck(SecondDeck, "Floor_Arena", secondCollision),
                Gimmick = door ? door.transform.position : Named(ConnectorDoor).position,
                AutoOpen = autoOpen,
                _nextRoom = new Bounds(second.position, new Vector3(36f, 2f, 30f)),
                _start = Deck(StartDeck, "Floor_StartRoom", collision).center,
                _connector = Named(ConnectorDoor).GetComponents<Collider>(),
                _exitDoor = Named(ExitDoor).GetComponents<Collider>(),
                _lift = Named(LiftFloor).GetComponent<Collider>().bounds,
            };
            foreach (var anchor in second.GetComponentsInChildren<Transform>(true).Where(t => t.name.StartsWith(AnchorPrefix, StringComparison.Ordinal)))
                stage._anchors[anchor.name] = anchor.position;
            return stage;
        }
    }
}
