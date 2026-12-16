using System.Collections.Generic;
using N3.Shared.Maps;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace N3.Client.Tests
{
    /// <summary>1스테이지 콜라이더 프리팹: 걸어서 갈 수 있는 칸을 모두 훑어, 벽에 틈이 없고 발밑에 바닥이 있는지 확인합니다.</summary>
    public sealed class StageCollisionTests
    {
        const string Folder = "Assets/2.Model/Prefabs/Maps/Stage1/Collision/";
        const float Cell = 0.2f, Radius = 0.3f; // 플레이어 반지름
        const int StartX = 0, StartZ = 175;     // 시작방 (0, 35)
        static readonly Vector3 Platform12 = new Vector3(0f, 0f, -54.6f);

        readonly Collider[] _touching = new Collider[1];
        Scene _scene;
        PhysicsScene _physics;

        [SetUp]
        public void SetUp()
        {
            _scene = EditorSceneManager.NewPreviewScene();
            _physics = _scene.GetPhysicsScene();
            Place("GW_Stage1_1_1_Collision", Vector3.zero);
            Place("GW_Stage1_1_2_Collision", Platform12);
            Place("GW_Stage1_DeadZone", Vector3.zero);
            Physics.SyncTransforms();
        }

        [TearDown]
        public void TearDown() => EditorSceneManager.ClosePreviewScene(_scene);

        [Test]
        public void ClosedConnectorGate_KeepsPlayerIn1_1()
        {
            var reached = Walk();
            Assert.That(reached, Does.Contain(new Vector2Int(0, 0)), "1-1 아레나");
            Assert.That(reached, Has.None.Matches<Vector2Int>(c => c.y * Cell < -16f), "닫힌 문 너머로 샘");
        }

        [Test]
        public void OpenGates_ReachLiftAndNeverLeaveTheFloor()
        {
            Open("Door_ConnectorGate");
            Open("Door_ExitGate");
            var reached = Walk();
            Assert.That(reached, Does.Contain(new Vector2Int(0, -273)), "1-2 아레나");
            Assert.That(reached, Does.Contain(new Vector2Int(0, -480)), "리프트");
            foreach (var c in reached)
            {
                var at = Position(c);
                Assert.IsTrue(_physics.Raycast(at, Vector3.down, out var hit, 2f, ~0, QueryTriggerInteraction.Ignore), $"바닥 없음 {at}");
                Assert.That(hit.point.y, Is.EqualTo(-0.52f).Within(0.01f), $"단차 {at}");
            }
        }

        [Test]
        public void DeadZone_CoversTheMapBelowEveryFloor()
        {
            var zone = Object.FindObjectsByType<DeadZone>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            Assert.That(zone, Has.None.Matches<DeadZone>(z => !z.GetComponent<BoxCollider>().isTrigger));
            // 벽 바깥 모서리에 잘못 스폰돼도 걸리지 않고 데드존까지 떨어짐
            foreach (var x in new[] { -17f, 17f })
                foreach (var z in new[] { 15f, -15f, -39.6f, -69.6f })
                {
                    Assert.IsTrue(_physics.Raycast(new Vector3(x, 10f, z), Vector3.down, out var hit, 100f, ~0, QueryTriggerInteraction.Collide));
                    Assert.IsTrue(hit.collider.GetComponent<DeadZone>(), $"({x}, {z}) 에서 {hit.collider.name} 에 걸림");
                }
        }

        void Place(string name, Vector3 position)
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(Folder + name + ".prefab");
            Assert.That(prefab.GetComponentsInChildren<Renderer>(true), Is.Empty, "충돌 전용 프리팹");
            ((GameObject)PrefabUtility.InstantiatePrefab(prefab, _scene)).transform.position = position;
        }

        void Open(string door)
        {
            foreach (var root in _scene.GetRootGameObjects())
            {
                var found = root.transform.Find(door);
                if (found) found.GetComponent<Collider>().enabled = false;
            }
            Physics.SyncTransforms();
        }

        static Vector3 Position(Vector2Int c) => new Vector3(c.x * Cell, 0.6f, c.y * Cell); // 경사로·턱보다 위, 벽보다 아래

        // 칸을 옆으로 퍼뜨려 플레이어 크기의 공이 갈 수 있는 곳을 모읍니다.
        HashSet<Vector2Int> Walk()
        {
            var start = new Vector2Int(StartX, StartZ);
            var reached = new HashSet<Vector2Int> { start };
            var queue = new Queue<Vector2Int>(reached);
            while (queue.Count > 0)
            {
                var from = queue.Dequeue();
                foreach (var side in new[] { Vector2Int.up, Vector2Int.down, Vector2Int.left, Vector2Int.right })
                {
                    var to = from + side;
                    if (reached.Contains(to)) continue;
                    if (_physics.SphereCast(Position(from), Radius, new Vector3(side.x, 0f, side.y), out _, Cell, ~0, QueryTriggerInteraction.Ignore)) continue;
                    // SphereCast는 시작할 때 이미 닿은 벽을 세지 않으므로 도착 칸도 확인
                    if (_physics.OverlapSphere(Position(to), Radius, _touching, ~0, QueryTriggerInteraction.Ignore) > 0) continue;
                    reached.Add(to);
                    Assert.That(Mathf.Abs(to.x * Cell), Is.LessThan(18f), $"맵 밖으로 샘 {Position(to)}");
                    Assert.That(to.y * Cell, Is.InRange(-99f, 40f), $"맵 밖으로 샘 {Position(to)}");
                    queue.Enqueue(to);
                }
            }
            return reached;
        }
    }
}
