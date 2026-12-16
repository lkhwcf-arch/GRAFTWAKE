using N3.Client.Testing;
using N3.Client.View;
using NUnit.Framework;
using UnityEngine;

namespace N3.Client.Tests
{
    public sealed class ViewAndSpacingTests
    {
        static readonly Vector3 Player = new Vector3(0f, 0.23f, 0f);
        static readonly Vector3 Camera = Player + new Vector3(10.83f, 20.32f, 10.83f); // 시험 카메라 배치

        static Bounds Wall(float z, float height) => new Bounds(new Vector3(0f, height / 2f - 0.52f, z), new Vector3(8f, height, 1f));

        [Test]
        public void SeeThrough_OnlyTallObjectsInFront()
        {
            Assert.IsTrue(SeeThrough.Hides(Wall(1.5f, 15f), Camera, Player), "카메라 쪽 높은 문");
            Assert.IsTrue(SeeThrough.Hides(Wall(0f, 15f), Camera, Player), "문 안을 지나는 중");
            Assert.IsFalse(SeeThrough.Hides(Wall(-1f, 15f), Camera, Player), "바로 뒤에 있는 문");
            Assert.IsFalse(SeeThrough.Hides(Wall(1.5f, 1.6f), Camera, Player), "난간처럼 낮은 것");
            Assert.IsFalse(SeeThrough.Hides(Wall(14f, 5f), Camera, Player), "시선 아래에 있는 먼 문");
        }

        [Test]
        public void Monsters_ArePushedApartUntilBodiesTouch()
        {
            Assert.That(SoloMonster.Overlap(Vector3.zero, Vector3.forward, new Vector3(3f, 0f, 0f), Vector3.forward), Is.EqualTo(Vector3.zero), "나란히 3m");
            Assert.That(SoloMonster.Overlap(Vector3.zero, Vector3.forward, new Vector3(0f, 0f, 3f), Vector3.forward), Is.Not.EqualTo(Vector3.zero), "앞뒤로 3m는 몸이 겹침");
            foreach (var start in new[] { Vector3.zero, new Vector3(0.5f, 0f, 0.2f), new Vector3(-1f, 0f, 2f), new Vector3(0f, 3f, 1f) })
            {
                var b = start;
                for (int i = 0; i < 10; i++) b += SoloMonster.Overlap(Vector3.zero, Vector3.forward, b, Vector3.right);
                Assert.That(SoloMonster.Overlap(Vector3.zero, Vector3.forward, b, Vector3.right).magnitude, Is.LessThan(0.01f), $"{start} 에서 시작");
                Assert.That(b.y, Is.EqualTo(start.y), "위아래로는 밀지 않음");
            }
        }
    }
}
