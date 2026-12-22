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
