using N3.Client.Battle;
using N3.Client.Lan;
using N3.Shared.Content;
using NUnit.Framework;
using UnityEngine;

namespace N3.Client.Tests
{
    public sealed class MonsterArrivalTests
    {
        [TestCase(false, false, -2.6f)]
        [TestCase(false, true, -2.1f)]
        [TestCase(true, false, -2.6f)]
        [TestCase(true, true, 3.4f)]
        public void RouteEndsAtRest(bool wall, bool ranged, float height)
        {
            var side = wall ? Vector3.right : Vector3.zero;
            MonsterArrival.Pose(0, side, ranged, out var start, out _);
            Assert.AreEqual(height, start.y, .001f);
            MonsterArrival.Pose(1, side, ranged, out var end, out var rotation);
            Assert.Less(end.magnitude, .001f);
            Assert.Less(Quaternion.Angle(rotation, Quaternion.identity), .01f);
        }

        // 레이저 몬스터(Monster05): 이름·상태가 코드와 맞고, 공격 데이터가 바뀌면 발사 동작 시점도 맞춰야 함을 알림
        [Test]
        public void LaserModel_MatchesTheCodeAndAttackData()
        {
            var prefab = BattleAssets.Get.laserMonster;
            var attack = BalanceJson.LoadMonsters().Find("laser").attack;
            Assert.AreEqual(LanMonsterView.LaserFireSeconds, attack.WindupSeconds, 0.001f, "Attack 클립의 발사 시점 = 준비 시간");
            Assert.IsTrue(System.Array.Exists(prefab.GetComponentsInChildren<Transform>(), t => t.name == "Muzzle"));
            var animator = prefab.GetComponentInChildren<Animator>();
            var controller = (UnityEditor.Animations.AnimatorController)animator.runtimeAnimatorController;
            Assert.IsTrue(System.Array.Exists(controller.layers[0].stateMachine.states, s => s.state.name == "Spawn"));
            foreach (var name in new[] { "Speed", "Attack", "Hit", "Die", "DeathIndex" })
                Assert.IsTrue(System.Array.Exists(controller.parameters, p => p.name == name), name);
            var glow = new UnityEditor.SerializedObject(prefab.GetComponent("SiphonLaser"));
            Assert.IsFalse(glow.FindProperty("drawBeam").boolValue, "광선은 게임이 벽까지 잘라 그림");
        }

        [Test]
        public void PoolIsBoundedAndCancellationReturnsSlot()
        {
            var parent = new GameObject("Arrival test");
            try
            {
                var pool = GWShadowPool.Create(parent.transform);
                Assert.IsNotNull(pool);
                Assert.IsNotNull(pool.shadow);
                if (SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null)
                    Assert.Ignore("Requires a graphics device");
                pool.Initialize();
                var p = new Vector3(40, 0, 0);
                var root = MonsterArrival.Model(BattleAssets.Get.meleeMonster, p, Quaternion.identity,
                    parent.transform, pool, false, out var arrival);
                arrival.Warn(.1f);
                for (int i = 1; i < pool.capacity; i++)
                    Assert.IsNotNull(pool.Rent(parent.transform, 1f));
                Assert.IsNull(pool.Rent(parent.transform, 1f));
                arrival.Stop();
                arrival.Advance(.1f);
                Assert.AreEqual(p, root.position);
                Assert.AreEqual(Vector3.zero, root.GetChild(0).localPosition);
                Assert.IsNotNull(pool.Rent(parent.transform, 1f));
                Assert.IsNull(pool.Rent(parent.transform, 1f));
            }
            finally { Object.DestroyImmediate(parent); }
        }
    }
}
