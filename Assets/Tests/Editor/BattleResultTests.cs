using N3.Client.Battle;
using N3.Protocol.V1;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;
using BattleResult = N3.Client.Battle.BattleResult;

namespace N3.Client.Tests
{
    public sealed class BattleResultTests
    {
        static BattleStart Start()
        {
            var start = new BattleStart();
            start.PlayerIds.Add(new[] { "P1", "P2" });
            return start;
        }

        static BattleSnapshot Snapshot()
        {
            var state = new BattleSnapshot { Tick = 30 * 125, TeamKills = 10, Phase = BattlePhase.Complete };
            state.Players.Add(new PlayerState { PlayerId = "P2", Kills = 7 });
            state.Players.Add(new PlayerState { PlayerId = "P1", Kills = 3 });
            return state;
        }

        [Test]
        public void RecordsFollowTheRoster_AndSurviveClearedSourceData()
        {
            var start = Start();
            var state = Snapshot();
            var result = BattleResult.Create(start, state, new BattleEnd());
            state.Players.Clear();
            state.TeamKills = 99;
            start.PlayerIds.Clear();
            Assert.AreEqual("P1", result.Players[0].Id);
            Assert.AreEqual(3u, result.Players[0].Kills);
            Assert.AreEqual("P2", result.Players[1].Id);
            Assert.AreEqual(7u, result.Players[1].Kills);
            Assert.AreEqual(10u, result.TeamKills);
            Assert.AreEqual("02:05", result.TimeText);
            Assert.IsTrue(result.Cleared);
        }

        [Test]
        public void MissingRecords_AreUnknown_AndFailedBattlesKeepTheirReason()
        {
            var state = Snapshot();
            state.Players.RemoveAt(0);
            state.Phase = BattlePhase.Failed;
            state.FailReason = "전원 쓰러짐";
            var result = BattleResult.Create(Start(), state, new BattleEnd());
            Assert.IsNull(result.Players[1].Kills);
            Assert.IsFalse(result.Cleared);
            Assert.AreEqual("전원 쓰러짐", result.Reason);
            Assert.IsNull(BattleResult.Create(Start(), null, new BattleEnd()));
        }

        [Test]
        public void ArtPanelDisplaysBothRecords_AndDoesNotInventRescueCounts()
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/2.Model/Prefabs/UI/ResultPanel.prefab");
            Assert.IsNotNull(prefab, "ResultPanel prefab/meta must import successfully");
            var root = Object.Instantiate(prefab);
            try
            {
                var panel = root.GetComponent<ResultPanel>() ?? root.AddComponent<ResultPanel>();
                panel.Display(BattleResult.Create(Start(), Snapshot(), new BattleEnd()));
                string Text(string name) => N3.Client.UI.Panels.Child<Text>(panel, name).text;
                Assert.AreEqual("P1", Text("HostName"));
                Assert.AreEqual("P2", Text("MateName"));
                Assert.AreEqual("3", Text("HostKillCount"));
                Assert.AreEqual("7", Text("MateKillCount"));
                Assert.AreEqual("팀 총 처치: 10", Text("TotalKillCount"));
                Assert.AreEqual("동료 구조 —", Text("HostRescueCount"));
                Assert.AreEqual("동료 구조 —", Text("MateRescueCount"));
                Assert.AreEqual("플레이 시간 02:05", Text("ClearTime"));
                Assert.AreEqual("현재 구역을 클리어했습니다.", Text("Progress"));
            }
            finally { Object.DestroyImmediate(root); }
        }
    }
}
