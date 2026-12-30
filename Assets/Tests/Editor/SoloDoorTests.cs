using N3.Client.Testing;
using N3.Shared.Content;
using NUnit.Framework;
using UnityEngine;

namespace N3.Client.Tests
{
    public sealed class SoloDoorTests
    {
        [Test]
        public void AutoOpens_OnlyLocal1_1()
        {
            Assert.IsTrue(SoloTestRunner.AutoOpens(new MapDesignJson { mapId = "stage_01_01" }), "1-1 은 마지막 웨이브 뒤 자동 개방");
            Assert.IsFalse(SoloTestRunner.AutoOpens(new MapDesignJson { mapId = "stage_01_02" }), "다른 맵은 기존 목표 단계(E·시간 초과 실패) 유지");
        }

        [Test]
        public void OpenConnector_DisablesOnlyConnectorDoor()
        {
            var door = new GameObject("Door_ConnectorGate", typeof(BoxCollider));
            var exit = new GameObject("Door_ExitGate", typeof(BoxCollider));
            try
            {
                SoloTestRunner.OpenConnector(new[] { door.transform, exit.transform, null });
                Assert.IsFalse(door.GetComponent<Collider>().enabled, "1-1→1-2 통로가 열려야 함");
                Assert.IsTrue(exit.GetComponent<Collider>().enabled, "1-2 출구는 그대로");
            }
            finally
            {
                Object.DestroyImmediate(door);
                Object.DestroyImmediate(exit);
            }
        }

        [Test]
        public void OpenExitDoor_DisablesOnlyExitDoor()
        {
            var door = new GameObject("Door_ConnectorGate", typeof(BoxCollider));
            var exit = new GameObject("Door_ExitGate", typeof(BoxCollider));
            try
            {
                SoloTestRunner.OpenExitDoor(new[] { door.transform, exit.transform, null });
                Assert.IsFalse(exit.GetComponent<Collider>().enabled, "1-2 정리 뒤 출구가 열려야 함");
                Assert.IsTrue(door.GetComponent<Collider>().enabled, "1-1→1-2 통로는 따로");
            }
            finally
            {
                Object.DestroyImmediate(door);
                Object.DestroyImmediate(exit);
            }
        }

        [Test]
        public void NextRoom_OnlyAfterLocal1_1()
        {
            var next = SoloTestRunner.NextRoom(new MapDesignJson { mapId = "stage_01_01" });
            Assert.IsNotNull(next, "1-1 뒤 Resources/Balance/stage_01_02.json 으로 이어감");
            Assert.AreEqual(3, next.map.waves.Length, "1-2 는 웨이브 3개");
            Assert.IsNull(SoloTestRunner.NextRoom(new MapDesignJson { mapId = "stage_01_02" }), "다른 맵은 1-2 로 이어지지 않음");
        }

        // 빌드에 든 2스테이지 데이터: 방 3개, 앵커가 씬의 두 방에 모두 있고, 몬스터 수치·모델이 있음
        [Test]
        public void StageTwoData_HasAnchorsStatsAndModels()
        {
            var rooms = StageMapJson.LoadStageTwo();
            Assert.AreEqual(3, rooms.Length);
            var monsters = BalanceJson.LoadMonsters();
            var scene = UnityEditor.SceneManagement.EditorSceneManager.OpenPreviewScene(N3.Client.Stage.StageTwo.ScenePath);
            try
            {
                var anchors = N3.Shared.Maps.StageTwoLayout.FindAnchors(scene);
                Assert.IsNotNull(N3.Client.Battle.BattleAssets.Get.Monster("grabber").GetComponent<N3.Client.Battle.GrabberArm>(), "포획형 팔");
                for (int i = 0; i < rooms.Length; i++)
                {
                    var placed = new System.Collections.Generic.List<Vector3>();
                    var arena = N3.Shared.Maps.StageTwoLayout.RoomArena(3 + i);
                    N3.Shared.Maps.StageTwoLayout.AnchorsIn(anchors, 3 + i, placed);
                    Assert.AreEqual(5, placed.Count, "방마다 앵커 5개");
                    foreach (var wave in rooms[i].map.waves)
                        foreach (var spawn in wave.monsters)
                        {
                            Assert.IsTrue(placed.Contains(N3.Shared.Maps.StageTwoLayout.Anchor(anchors, 3 + i, spawn.anchorName)), spawn.anchorName + " 이 씬에 있음");
                            Assert.IsNotNull(monsters.Find(spawn.monsterType), spawn.monsterType);
                            Assert.IsNotNull(N3.Client.Battle.BattleAssets.Get.Monster(spawn.monsterType), spawn.monsterType);
                        }
                }
            }
            finally { UnityEditor.SceneManagement.EditorSceneManager.ClosePreviewScene(scene); }
        }

        // 포획형 자리: 가까우면 벌리는 쪽, 멀면 좁히는 쪽, 5m 안과 가려진 자리는 뺌
        [Test]
        public void GrabSpot_ChangesTheDistance()
        {
            var anchors = new[] { new Vector3(-9f, 0f, 0f), new Vector3(9f, 0f, 0f) };
            bool Clear(Vector3 from, Vector3 to) => true;
            Assert.IsTrue(GrabHold.PickSpot(anchors, anchors[0], new[] { new Vector3(-1f, 0f, 0f), new Vector3(1f, 0f, 0f) }, 20f, Clear, out var at, out var who));
            Assert.That(Mathf.Abs(at.x + (who == 0 ? 9f : -9f)), Is.LessThan(0.01f), "가까우면 바깥으로 당김");
            var far = new[] { new Vector3(-3f, 0f, 9f), new Vector3(12f, 0f, 9f) };
            Assert.IsTrue(GrabHold.PickSpot(anchors, anchors[0], far, 20f, Clear, out at, out who));
            Assert.That((far[1 - who] - (at + (far[who] - at).normalized * GrabHold.HoldDistance)).magnitude, Is.LessThan(15f), "멀면 좁힘");
            Assert.IsFalse(GrabHold.PickSpot(anchors, anchors[0], new[] { new Vector3(-6f, 0f, 0f), new Vector3(6f, 0f, 0f) }, 20f, Clear, out _, out _), "모두 5m 안");
            Assert.IsFalse(GrabHold.PickSpot(anchors, anchors[0], new[] { Vector3.zero }, 20f, (a, b) => false, out _, out _), "가려짐");
        }

        // 1-1 웨이브 시작: 2스테이지 방 목록을 읽지 않고 stage_01_01.json 의 수대로 스폰 목록이 참
        [Test]
        public void FirstRoom_BeginsWave()
        {
            const System.Reflection.BindingFlags Private = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
            var map = MapDesignJson.Load();
            var runner = new GameObject("Solo").AddComponent<SoloTestRunner>();
            try
            {
                typeof(SoloTestRunner).GetField("_map", Private).SetValue(runner, map);
                typeof(SoloTestRunner).GetMethod("BeginWave", Private).Invoke(runner, new object[] { 0 });
                var left = (System.Collections.ICollection)typeof(SoloTestRunner).GetField("_left", Private).GetValue(runner);
                Assert.AreEqual(2, left.Count, "근거리·원거리");
                Assert.AreEqual("Waves", typeof(SoloTestRunner).GetField("_phase", Private).GetValue(runner).ToString());
            }
            finally { Object.DestroyImmediate(runner.gameObject); }
        }

        [Test]
        public void SecondRoomWaves_KeepJsonKindsCountsAnchors()
        {
            var next = StageMapJson.Load("stage_01_02");
            var laser = false;
            for (int i = 0; i < next.map.waves.Length; i++)
            {
                var entries = SoloTestRunner.WaveEntries(null, next, 2, i);
                var json = next.map.waves[i].monsters;
                Assert.AreEqual(json.Length, entries.Count, $"웨이브 {i + 1} 줄 수");
                for (int j = 0; j < json.Length; j++)
                {
                    Assert.AreEqual(json[j].monsterType, entries[j].Kind);
                    Assert.AreEqual(json[j].spawnCount, entries[j].Left);
                    Assert.AreEqual(json[j].anchorName, entries[j].Anchor, "1-2 는 앵커 스폰");
                }
                laser |= entries.Exists(e => e.Kind == "laser");
            }
            Assert.IsTrue(laser, "1-2 웨이브에 레이저 포함");
        }
    }
}
