using System;
using System.Linq;
using N3.Shared.Gimmicks;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace N3.Client.Lan
{
    /// <summary>
    /// Stage1 씬에서 1-1 전투에 쓰는 위치들. 씬에 있는 물체 이름으로 찾습니다.
    /// shortcut: 스폰 위치가 기획 JSON 에 없어 아레나 범위에서 정함, 앵커 좌표가 정해지면 그 값을 씀
    /// </summary>
    public sealed class LanStage
    {
        const string ArenaDeck = "GW_S1_01_Arena_Deck", StartDeck = "ModulePart_Start_room_Walkable_deck", SecondArea = "GW_Stage1_1_2";

        /// <summary>판정용 몸통을 두는 곳.</summary>
        public Transform Root { get; private set; }
        /// <summary>웨이브가 벌어지는 1-1 바닥. center.y 가 바닥 높이입니다.</summary>
        public Bounds Arena { get; private set; }
        public Gimmick Door { get; private set; }
        public Vector3 Gimmick => Door.transform.position;

        Bounds _nextRoom;
        Vector3 _start;

        /// <summary>플레이어 번호(1, 2)별로 서는 바닥 위치.</summary>
        public Vector3 PlayerStart(int playerId) => _start + Vector3.right * (playerId == 1 ? -1.5f : 1.5f);
        public bool InArena(Vector3 p) => Inside(Arena, p, 0.9f);
        public bool InNextRoom(Vector3 p) => Inside(_nextRoom, p, 1f);

        static bool Inside(Bounds area, Vector3 p, float share) =>
            Mathf.Abs(p.x - area.center.x) < area.extents.x * share && Mathf.Abs(p.z - area.center.z) < area.extents.z * share;

        /// <summary>필요한 물체가 없으면 예외.</summary>
        public static LanStage Find(Scene scene, string gimmickKind)
        {
            var all = scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<Transform>()).ToArray();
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
            var root = new GameObject("LAN Battle Bodies");
            SceneManager.MoveGameObjectToScene(root, scene);
            return new LanStage
            {
                Root = root.transform,
                Arena = Deck(ArenaDeck),
                Door = door,
                _nextRoom = new Bounds(Named(SecondArea).position, new Vector3(36f, 2f, 30f)),
                _start = Deck(StartDeck).center,
            };
        }
    }
}
