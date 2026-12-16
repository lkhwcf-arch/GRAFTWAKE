using N3.Client.Battle;
using N3.Client.Testing;
using N3.Shared.Content;
using NUnit.Framework;
using UnityEngine;

namespace N3.Client.Tests
{
    public sealed class SoloBalanceTests
    {
        const string Player = @"{""health"":{""maxHp"":100,""initialHp"":100},""movement"":{""baseSpeedUnitsPerSecond"":6},""stamina"":{""maximum"":100},""dash"":{""durationSeconds"":0.2},
            ""weapons"":[{""id"":""shotgun"",""slot"":2,""damagePerPellet"":8,""pelletsPerShot"":8,""attackIntervalSeconds"":0.75,""magazineSize"":6,""rangeUnits"":9,
            ""projectileSpeedUnitsPerSecond"":20,""linearFalloffStartUnits"":3,""damageMultiplierAtMaxRange"":0.5}]}";
        const string Monsters = @"{""monsters"":[
            {""id"":""melee"",""maxHp"":30,""moveSpeedUnitsPerSecond"":3.5,""attackStartRangeUnits"":1.4,""attack"":{""kind"":""sector"",""trackingSeconds"":0.25,""directionLockedSeconds"":0.2,
              ""activeSeconds"":0.15,""recoverySeconds"":0.8,""minWindupStartToStartSeconds"":1.4}},
            {""id"":""ranged"",""maxHp"":20,""moveSpeedUnitsPerSecond"":2.5,""attackStartRangeUnits"":12,""attack"":{""kind"":""projectileFan"",""windupSeconds"":0.6,
              ""finalDirectionLockedSeconds"":0.2,""projectileAnglesDegrees"":[-15,0,15],""recoverySeconds"":0.4,""minFireToNextWindupSeconds"":2.4}},
            {""id"":""laser"",""maxHp"":45,""moveSpeedUnitsPerSecond"":2,""attackStartRangeUnits"":16,""attack"":{""kind"":""instantBeam"",""trackingSeconds"":0.9,
              ""directionLockedSeconds"":0.5,""recoverySeconds"":1,""minFireToFireSeconds"":4.5}}]}";

        [Test]
        public void Player_ShotgunFalloff()
        {
            var shotgun = BalanceJson.ParsePlayer(Player, out var error).weapons[0];
            Assert.IsNull(error);
            Assert.That(shotgun.DamageAt(3f), Is.EqualTo(8f).Within(0.001f));
            Assert.That(shotgun.DamageAt(6f), Is.EqualTo(6f).Within(0.001f));
            Assert.That(shotgun.DamageAt(9f), Is.EqualTo(4f).Within(0.001f));
        }

        [Test]
        public void Monsters_AttackTiming()
        {
            var data = BalanceJson.ParseMonsters(Monsters, out var error);
            Assert.IsNull(error);
            foreach (var (id, windup, turn, cycle) in new[] { ("melee", 0.45f, 0.25f, 1.4f), ("ranged", 0.6f, 0.4f, 3f), ("laser", 1.4f, 0.9f, 4.5f) })
            {
                var attack = data.Find(id).attack;
                Assert.That(attack.WindupSeconds, Is.EqualTo(windup).Within(0.001f), id);
                Assert.That(attack.TurnSeconds, Is.EqualTo(turn).Within(0.001f), id);
                Assert.That(attack.CycleSeconds, Is.EqualTo(cycle).Within(0.001f), id);
            }
        }

        [Test]
        public void WrongFile_IsRejected()
        {
            Assert.IsNull(BalanceJson.ParsePlayer(Monsters, out var error));
            Assert.IsNotEmpty(error);
            Assert.IsNull(BalanceJson.ParseMonsters(Player, out error));
            Assert.IsNotEmpty(error);
            Assert.IsNull(BalanceJson.ParsePlayer("{ broken", out error));
            Assert.IsNotEmpty(error);
        }

        [Test]
        public void Hits_SectorAndSegment()
        {
            bool In(Vector3 p) => BattleMath.InSector(Vector3.zero, Vector3.forward, 2f, 100f, p, p, 0.1f);
            Assert.IsTrue(In(new Vector3(0f, 5f, 1.9f)), "정면, 높이는 무시");
            Assert.IsTrue(In(Quaternion.AngleAxis(45f, Vector3.up) * Vector3.forward * 1.5f), "각도 안");
            Assert.IsFalse(In(Quaternion.AngleAxis(70f, Vector3.up) * Vector3.forward * 1.5f), "각도 밖");
            Assert.IsFalse(In(Vector3.forward * 2.3f), "거리 밖");
            Assert.That(BattleMath.SegmentDistance(Vector3.zero, Vector3.forward * 4f, new Vector3(-1f, 0f, 2f), new Vector3(1f, 0f, 2f)), Is.EqualTo(0f), "교차");
            Assert.That(BattleMath.SegmentDistance(Vector3.zero, Vector3.forward * 4f, new Vector3(1f, 0f, 2f), new Vector3(3f, 0f, 2f)), Is.EqualTo(1f).Within(0.001f), "옆으로 1m");
        }
    }
}
