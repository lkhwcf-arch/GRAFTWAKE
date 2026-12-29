using N3.Client.Battle;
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

        [TestCase(false)]
        [TestCase(true)]
        public void Aim_AtShotHeight_ShotPassesUnderTheCursor(bool orthographic)
        {
            var go = new GameObject("AimTest");
            var target = new RenderTexture(1920, 1080, 0);
            try
            {
                var view = go.AddComponent<UnityEngine.Camera>();
                view.targetTexture = target;
                view.orthographic = orthographic;
                view.orthographicSize = 8f;
                go.transform.position = Camera;
                go.transform.LookAt(Player);
                var shotY = Player.y + N3.Client.Lan.LanPlayer.ShotHeight; // 발 + 탄 높이 (Server·Solo 도 1.3)
                var chest = new Vector3(Player.x, shotY, Player.z);
                var wanted = new Vector3(4f, shotY, -3f);
                Vector2 cursor = view.WorldToScreenPoint(wanted);

                Assert.IsTrue(BattleMath.AimPoint(view, cursor, shotY, out var aim));
                Assert.Less((aim - wanted).magnitude, 0.01f, "탄 높이 평면 위의 점");
                // 몸통 가운데에서 그 방향으로 나는 탄은 조준점 거리에서 커서 바로 아래
                var flat = BattleMath.Flat(aim - chest);
                Assert.Less(((Vector2)view.WorldToScreenPoint(chest + flat) - cursor).magnitude, 0.5f);

                // 예전 방식(발바닥 평면): 같은 커서에서 탄이 화면에서 한참 벗어남
                Assert.IsTrue(BattleMath.AimPoint(view, cursor, Player.y, out var feet));
                var old = chest + BattleMath.Flat(feet - chest);
                Assert.Greater(((Vector2)view.WorldToScreenPoint(old) - cursor).magnitude, 10f, "발바닥 기준이면 커서와 어긋남");
            }
            finally
            {
                Object.DestroyImmediate(go);
                Object.DestroyImmediate(target);
            }
        }

        [Test]
        public void ShotTrail_LeavesTheMuzzle_FliesStraightToTheWall()
        {
            var origin = new Vector3(5000f, 1.3f, 0f); // 씬 콜라이더와 떨어진 곳(X), 거리 검증 축(Z)은 0 주변이라 float 정밀도 유지
            var direction = Vector3.forward;
            var muzzle = origin + new Vector3(0.2f, -0.15f, 0.7f);
            var (offset, join) = ShotTrail.Start(origin, direction, muzzle, 5f);
            Assert.AreEqual(5f, join, "첫 벽에서 합류");
            Assert.Less((ShotTrail.At(origin, offset, 0f, join) - muzzle).magnitude, 1e-4f, "보이는 탄은 총구에서 출발");
            Assert.AreEqual(origin + direction * 5f, ShotTrail.At(origin + direction * 5f, offset, 5f, join), "벽에서는 판정 탄 자리(탄흔)");
            Assert.Less(Vector3.Angle(ShotTrail.At(origin + direction, offset, 1f, join) - muzzle, origin + direction * 5f - muzzle), 0.1f, "총구에서 벽까지 꺾이지 않음");
            Assert.Less(Vector3.Angle(ShotTrail.At(origin + direction * 4f, offset, 4f, join) - muzzle, origin + direction * 5f - muzzle), 0.1f, "총구에서 벽까지 꺾이지 않음");
            var (_, open) = ShotTrail.Start(origin, direction, muzzle, float.PositiveInfinity);
            Assert.AreEqual(muzzle + direction * 20f, ShotTrail.At(origin + direction * 20f, offset, 20f, open), "벽이 없으면 판정 탄도와 나란히 직진");
            var last = float.NegativeInfinity;
            for (var s = 0f; s <= 6f; s += 0.25f)
            {
                var z = ShotTrail.At(origin + direction * s, offset, s, join).z;
                Assert.Greater(z, last, "뒤로 가지 않음");
                last = z;
            }

            var (_, close) = ShotTrail.Start(origin, direction, muzzle, 0.2f);
            Assert.AreEqual(0.7f + ShotTrail.MinJoin, close, 1e-4f, "총구보다 가까운 벽: 총구 바로 앞에서 합류");
            var (none, _) = ShotTrail.Start(origin, direction, null, 5f);
            Assert.AreEqual(Vector3.zero, none, "칼·맨손: 판정 탄 그대로");
            Assert.AreEqual(origin, ShotTrail.At(origin, none, 0f, 0f));

            var wall = GameObject.CreatePrimitive(PrimitiveType.Cube);
            try
            {
                wall.transform.position = origin + new Vector3(0f, 0f, 0.4f);
                wall.transform.localScale = new Vector3(3f, 3f, 0.1f);
                Physics.SyncTransforms();
                var (blocked, _) = ShotTrail.Start(origin, direction, muzzle, 5f);
                Assert.AreEqual(Vector3.zero, blocked, "총구가 벽 너머면 벽 너머에서 탄이 나오지 않음");
            }
            finally { Object.DestroyImmediate(wall); }
        }

        [Test]
        public void Cursor_DrawsOnWholePixels_CenteredOnTheMouse()
        {
            Assert.AreEqual(2f, WeaponCursor.Scale(2f, 1080), "1080p 는 기존 크기");
            Assert.AreEqual(3f, WeaponCursor.Scale(2f, 1440), "확대는 정수배");
            Assert.AreEqual(4f, WeaponCursor.Scale(2f, 2160));
            Assert.AreEqual(0.5f, WeaponCursor.Scale(1f, 540), 1e-5f, "축소는 비율 그대로");
            var mouse = new Vector2(100.4f, 200.7f);
            var center = new Vector2(15.5f, 15f);
            var rect = WeaponCursor.Place(mouse, center, new Vector2(32f, 31f), Vector2.zero, 3f);
            foreach (var v in new[] { rect.x, rect.y, rect.width, rect.height }) Assert.AreEqual(Mathf.Round(v), v, "정수 픽셀");
            var aim = rect.position + center * 3f;
            Assert.LessOrEqual(Mathf.Abs(aim.x - mouse.x), 0.5f, "조준점이 마우스 위");
            Assert.LessOrEqual(Mathf.Abs(aim.y - mouse.y), 0.5f);
            var kicked = WeaponCursor.Place(mouse, center, new Vector2(32f, 31f), new Vector2(4f, 0f), 3f);
            Assert.AreEqual(rect.x + 12f, kicked.x, 1f, "벌어짐(kick)은 그림 픽셀 × 배율");
            Assert.AreEqual(rect.size, kicked.size);
        }

        [TestCase(true)]
        [TestCase(false)]
        public void Muzzle_IsTheFrontOfTheGun_EvenWhenTheMeshIsNotReadable(bool readable)
        {
            var item = new GameObject("Gun");
            var mesh = new Mesh();
            try
            {
                var part = new GameObject("Body", typeof(MeshFilter));
                part.transform.SetParent(item.transform, false);
                var corners = new Vector3[8];
                for (int i = 0; i < 8; i++) corners[i] = new Vector3((i & 1) == 0 ? -0.1f : 0.1f, (i & 2) == 0 ? -0.1f : 0.1f, (i & 4) == 0 ? 0f : 2f);
                mesh.vertices = corners;
                if (!readable) mesh.UploadMeshData(true);
                part.GetComponent<MeshFilter>().sharedMesh = mesh;
                var slot = new PlayerWeapons.Slot { item = item.transform, leftPoint = new Vector3(0f, 0f, 0.5f) }; // 총은 +z 로 잡힘
                Assert.AreEqual(readable, mesh.isReadable);
                Assert.Less((PlayerWeapons.FindMuzzle(slot) - new Vector3(0f, 0f, 2f)).magnitude, 0.01f, "총구 = 앞 끝 (왼손 자리 아님)");
            }
            finally
            {
                Object.DestroyImmediate(item);
                Object.DestroyImmediate(mesh);
            }
        }
    }
}
