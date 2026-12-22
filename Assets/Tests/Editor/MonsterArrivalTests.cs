using N3.Client.Battle;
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
