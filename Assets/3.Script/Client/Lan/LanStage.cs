using System;
using System.Collections.Generic;
using System.Linq;
using N3.Shared.Gimmicks;
using N3.Shared.Maps;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace N3.Client.Lan
{
    /// <summary>
    /// Stage1 씬에서 1-1·1-2 전투에 쓰는 위치들. 전용 서버(ServerStage)와 같은 물체 이름으로 찾습니다. 문 콜라이더는 문 연출(DoorCollider)이 여닫습니다.
    /// 1-2 스폰은 방 JSON 의 anchorName 과 같은 이름의 씬 물체(MonsterSpawn_*). 2스테이지의 방 바닥과 앵커는 전용 서버와 같은 StageTwoLayout 을 씁니다.
    /// shortcut: 1-1 스폰 위치가 기획 JSON 에 없어 아레나 범위에서 정함, 앵커 좌표가 정해지면 그 값을 씀
    /// </summary>
    public sealed class LanStage
    {
        const string ArenaDeck = "GW_S1_01_Arena_Deck", StartDeck = "ModulePart_Start_room_Walkable_deck", SecondArea = "GW_Stage1_1_2";
        const string SecondDeck = "GW_S1_1_2_ArenaDeck", LiftFloor = "Floor_Lift", AnchorPrefix = "MonsterSpawn_";

        /// <summary>판정용 몸통을 두는 곳.</summary>
        public Transform Root { get; private set; }
        /// <summary>웨이브가 벌어지는 1-1 바닥. center.y 가 바닥 높이입니다.</summary>
        public Bounds Arena { get; private set; }
        public Gimmick Door { get; private set; }
        public Vector3 Gimmick => Door.transform.position;
        /// <summary>1-2 바닥.</summary>
        public Bounds SecondArena { get; private set; }
        /// <summary>처음 방 번호 (1 = 1-1, 3 = 2-1).</summary>
        public int FirstRoom { get; private set; } = 1;

        Bounds _nextRoom, _lift;
        Vector3 _start;
        List<(string name, Vector3 at)> _hallAnchors; // 2스테이지일 때만
        readonly Dictionary<string, Vector3> _anchors = new Dictionary<string, Vector3>();

        /// <summary>플레이어 번호(1, 2)별로 서는 바닥 위치.</summary>
        public Vector3 PlayerStart(int playerId) => _hallAnchors != null ? StageTwoLayout.PlayerStart(playerId) : _start + Vector3.right * (playerId == 1 ? -1.5f : 1.5f);
        public bool InNextRoom(Vector3 p) => Inside(_nextRoom, p, 1f);
        /// <summary>방 번호별 바닥 (1 = 1-1, 2 = 1-2, 3부터 2스테이지).</summary>
        public Bounds RoomArena(int room) => _hallAnchors != null ? StageTwoLayout.RoomArena(room) : room == 1 ? Arena : SecondArena;
        public bool InRoom(int room, Vector3 p) => Inside(RoomArena(room), p, 0.9f);
        /// <summary>1-2 다리 끝, 2스테이지로 가는 승강기 위.</summary>
        public bool OnLift(Vector3 p) => Inside(_lift, p, 1f);

        /// <summary>방의 스폰 앵커 바닥 위치 (ServerStage 와 같음). 없으면 예외.</summary>
        public Vector3 Anchor(int room, string name) => _hallAnchors != null ? StageTwoLayout.Anchor(_hallAnchors, room, name) :
            _anchors.TryGetValue(name, out var at) ? at : throw new InvalidOperationException($"씬의 {SecondArea} 아래에 스폰 앵커 '{name}' 이 없습니다.");

        /// <summary>방의 앵커 자리 전부를 into 에 더함 (포획형 자리 후보).</summary>
        public void AnchorsIn(int room, List<Vector3> into)
        {
            if (_hallAnchors != null) StageTwoLayout.AnchorsIn(_hallAnchors, room, into);
            else into.AddRange(_anchors.Values);
        }

        /// <summary>2스테이지의 room 을 깨면: 다음 방으로 가는 문을 엶 (화면의 문짝과 충돌).</summary>
        public void OpenHallExit(int room) => Stage.StageTwo.OpenExit(Root.gameObject.scene, room);

        static bool Inside(Bounds area, Vector3 p, float share) =>
            Mathf.Abs(p.x - area.center.x) < area.extents.x * share && Mathf.Abs(p.z - area.center.z) < area.extents.z * share;

        /// <summary>필요한 물체가 없으면 예외.</summary>
        public static LanStage Find(Scene scene, string gimmickKind)
        {
            var all = N3.Client.Battle.StageDressing.Walk(scene, false);
            Transform Named(string name) => Array.Find(all, t => t.name == name) ?? throw new InvalidOperationException($"{scene.name} 씬에 '{name}' 이 없습니다.");
            Bounds Deck(string name)
            {
                var renderers = Named(name).GetComponentsInChildren<Renderer>();
                if (renderers.Length == 0) throw new InvalidOperationException($"'{name}' 에 바닥 메시가 없습니다.");
                var bounds = renderers[0].bounds;
                foreach (var r in renderers) bounds.Encapsulate(r.bounds);
                return new Bounds(new Vector3(bounds.center.x, bounds.max.y, bounds.center.z), bounds.size);
            }
            var door = all.Select(t => t.GetComponent<Gimmick>()).FirstOrDefault(g => g && g.Kind == gimmickKind);
            if (!door) throw new InvalidOperationException($"{scene.name} 씬에 '{gimmickKind}' 기믹이 없습니다.");
            var second = Named(SecondArea);
            var lift = Named(LiftFloor).GetComponent<Collider>();
            var stage = new LanStage
            {
                Root = Bodies(scene),
                Arena = Deck(ArenaDeck),
                Door = door,
                SecondArena = Deck(SecondDeck),
                _nextRoom = new Bounds(second.position, new Vector3(36f, 2f, 30f)),
                _lift = lift.bounds,
                _start = Deck(StartDeck).center,
            };
            foreach (var anchor in second.GetComponentsInChildren<Transform>(true).Where(t => t.name.StartsWith(AnchorPrefix, StringComparison.Ordinal)))
                stage._anchors[anchor.name] = anchor.position;
            return stage;
        }

        /// <summary>승강기로 도착한 2스테이지 (StageTwo.Install 뒤).</summary>
        public static LanStage StageTwo(Scene scene) => new LanStage { Root = Bodies(scene), Arena = StageTwoLayout.Arena, FirstRoom = StageTwoLayout.Room, _hallAnchors = StageTwoLayout.FindAnchors(scene) };

        static Transform Bodies(Scene scene)
        {
            var root = new GameObject("LAN Battle Bodies");
            SceneManager.MoveGameObjectToScene(root, scene);
            return root.transform;
        }
    }
}
