using System;
using System.Collections.Generic;
using System.Linq;
using N3.Shared.Gimmicks;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace N3.Server
{
    /// <summary>
    /// 방 씬(전투 씬 사본)에서 1-1 전투에 쓰는 위치와 문 콜라이더. 클라이언트 LAN 판정(LanStage)과 같은 물체 이름으로 찾습니다.
    /// 서버 빌드에는 클라이언트 스크립트(문 콜라이더 제어·테스트 큐브 이동)가 빠져 있어, 판정에 끼어드는 것을 여기서 정리합니다.
    /// shortcut: 스폰 위치가 기획 JSON 에 없어 아레나 범위에서 정함, 앵커 좌표가 정해지면 그 값을 씀
    /// shortcut: Stage1 격벽 교대(클라이언트 Stage1ArenaPreview)는 서버에서 움직이지 않음, 격벽 판정이 정해지면 서버 상태로 보냄
    /// </summary>
    public sealed class ServerStage
    {
        const string ArenaDeck = "GW_S1_01_Arena_Deck", StartDeck = "ModulePart_Start_room_Walkable_deck", SecondArea = "GW_Stage1_1_2";
        const string StartDoor = "Door_ExitGate", ConnectorDoor = "Door_ConnectorGate"; // 시작방 문(늘 열림), 1-1 → 1-2 문(기믹을 풀면 열림)
        const string TrialMonsters = "GW_Stage1_1_1_Monsters_Trial"; // 씬에 세워 둔 시범 몬스터

        /// <summary>판정용 몸통을 두는 곳.</summary>
        public Transform Root { get; private set; }
        /// <summary>웨이브가 벌어지는 1-1 바닥. center.y 가 바닥 높이입니다.</summary>
        public Bounds Arena { get; private set; }
        public Vector3 Gimmick { get; private set; }
        public bool AutoOpen { get; private set; }

        Bounds _nextRoom;
        Vector3 _start;
        Collider[] _connector;

        /// <summary>참가자 순서(1, 2)별로 서는 바닥 위치.</summary>
        public Vector3 PlayerStart(int index) => _start + Vector3.right * (index == 1 ? -1.5f : 1.5f);
        public bool InArena(Vector3 p) => Inside(Arena, p, 0.9f);
        public bool InNextRoom(Vector3 p) => Inside(_nextRoom, p, 1f);

        static bool Inside(Bounds area, Vector3 p, float share) =>
            Mathf.Abs(p.x - area.center.x) < area.extents.x * share && Mathf.Abs(p.z - area.center.z) < area.extents.z * share;

        /// <summary>문 기믹을 풀면: 1-1 → 1-2 문 콜라이더를 끔 (클라이언트는 같은 때 문 열림 연출).</summary>
        public void OpenConnector()
        {
            foreach (var collider in _connector) collider.enabled = false;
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

        /// <summary>필요한 물체가 없으면 예외. 몸통을 만들기 전에 한 번 부릅니다.</summary>
        public static ServerStage Prepare(Scene scene, string gimmickKind, bool autoOpen = false)
        {
            var all = scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<Transform>()).ToArray();
            Transform Named(string name) => Array.Find(all, t => t.name == name) ?? throw new InvalidOperationException($"{scene.name} 씬에 '{name}' 이 없습니다.");
            var collision = Named(ConnectorDoor).parent; // 1-1 충돌 묶음 (바닥 콜라이더 Floor_*)
            // 화면 메시 범위(LAN 판정과 같음). Linux 서버 빌드의 메시 제거로 크기가 없으면 같은 바닥의 콜라이더 범위를 씀
            Bounds Deck(string name, string floor)
            {
                var bounds = Union(Named(name).GetComponentsInChildren<Renderer>().Select(r => r.bounds));
                if (!Usable(bounds))
                    bounds = Union(collision.GetComponentsInChildren<Collider>().Where(c => c.name.StartsWith(floor)).Select(c => c.bounds));
                if (!Usable(bounds)) throw new InvalidOperationException($"'{name}' 의 바닥 메시와 '{floor}*' 바닥 콜라이더가 모두 없습니다.");
                return new Bounds(new Vector3(bounds.center.x, bounds.max.y, bounds.center.z), bounds.size);
            }
            var door = all.Select(t => t.GetComponent<Gimmick>()).FirstOrDefault(g => g && g.Kind == gimmickKind);
            if (!door && !autoOpen) throw new InvalidOperationException($"{scene.name} 씬에 '{gimmickKind}' 기믹이 없습니다.");

            // 씬에 있던 캐릭터 몸통(로컬 테스트 큐브 등)과 시범 몬스터는 판정에 쓰지 않음
            foreach (var body in all.SelectMany(t => t.GetComponents<CharacterController>())) body.enabled = false;
            foreach (var trial in all.Where(t => t.name == TrialMonsters)) trial.gameObject.SetActive(false);
            foreach (var collider in Named(StartDoor).GetComponents<Collider>()) collider.enabled = false;

            var root = new GameObject("Server Battle Bodies");
            SceneManager.MoveGameObjectToScene(root, scene);
            return new ServerStage
            {
                Root = root.transform,
                Arena = Deck(ArenaDeck, "Floor_Arena"),
                Gimmick = door ? door.transform.position : Named(ConnectorDoor).position,
                AutoOpen = autoOpen,
                _nextRoom = new Bounds(Named(SecondArea).position, new Vector3(36f, 2f, 30f)),
                _start = Deck(StartDeck, "Floor_StartRoom").center,
                _connector = Named(ConnectorDoor).GetComponents<Collider>(),
            };
        }
    }
}
