using N3.Client.Battle;
using N3.Client.Lan;
using N3.Client.UI;
using N3.Client.View;
using N3.Shared.Content;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UI;

namespace N3.Client.Tests
{
    /// <summary>2차 화질: 커서 조각을 화면 해상도로 다시 그리기, 1P/2P 글자, 대시 잠금.</summary>
    public sealed class SharpHudTests
    {
        const int Size = 48;
        static readonly Vector2 Center = new Vector2(24f, 24f);

        // 왼쪽 위 기준 (x, y) 에 칠함. GetPixels32 순서(아래 줄부터)로 저장
        static Color32[] Paint(System.Func<int, int, bool> filled)
        {
            var pixels = new Color32[Size * Size];
            for (int y = 0; y < Size; y++)
                for (int x = 0; x < Size; x++)
                    if (filled(x, y)) pixels[(Size - 1 - y) * Size + x] = new Color32(230, 200, 150, 200);
            return pixels;
        }

        static (int opaque, int partial, RectInt bounds) Count(Color32[] mask, RectInt area)
        {
            int opaque = 0, partial = 0, minX = int.MaxValue, minY = int.MaxValue, maxX = int.MinValue, maxY = int.MinValue;
            for (int row = 0; row < area.height; row++)
                for (int x = 0; x < area.width; x++)
                {
                    var a = mask[row * area.width + x].a;
                    if (a == 255) opaque++;
                    else if (a > 0) partial++;
                    if (a < 128) continue;
                    var y = area.height - 1 - row;
                    minX = Mathf.Min(minX, x); maxX = Mathf.Max(maxX, x);
                    minY = Mathf.Min(minY, y); maxY = Mathf.Max(maxY, y);
                }
            return (opaque, partial, new RectInt(minX + area.x, minY + area.y, maxX - minX + 1, maxY - minY + 1));
        }

        [Test]
        public void RifleBar_IsACrispBar_14Long_AtMost6Wide_WithTheOriginalColor()
        {
            // 소총 위 막대: 2x4 px, 조준점 위쪽
            var shape = WeaponCursor.Analyze(Paint((x, y) => x >= 23 && x <= 24 && y >= 10 && y <= 13), Size, Size, Center);
            Assert.AreEqual(WeaponCursor.Form.Bar, shape.form);
            Assert.AreEqual(230f / 255f, shape.tint.r, 1e-3f, "그림 색 그대로");
            Assert.AreEqual(150f / 255f, shape.tint.b, 1e-3f);
            Assert.AreEqual(200f / 255f, shape.tint.a, 1e-3f, "그림 알파 그대로");
            var mask = WeaponCursor.Mask(shape, 3.5f, 6f, out var area);
            var (opaque, partial, bounds) = Count(mask, area);
            Assert.AreEqual(0, partial, "막대는 정수 픽셀 경계 (번짐 없음)");
            Assert.AreEqual(6, bounds.width, "폭 7 → 상한 6");
            Assert.AreEqual(14, bounds.height, "길이 4 × 3.5");
            Assert.AreEqual(6 * 14, opaque);
            Assert.AreEqual(0f, bounds.center.x, 0.5f, "조준점 세로줄 가운데");
        }

        // 실제 소총 조각(01_Rifle_Left·Down)의 알파: 반투명 가장자리 줄 때문에 채움 비율이 낮아 호로 잘못 판정되던 그림
        static Color32[] Soft(params (int x, int y, byte a)[] dots)
        {
            var pixels = new Color32[Size * Size];
            foreach (var (x, y, a) in dots) pixels[(Size - 1 - y) * Size + x] = new Color32(230, 200, 150, a);
            return pixels;
        }

        [Test]
        public void RifleSideAndDownBars_WithSoftEdges_AreBars_TheSameLengthAsUp()
        {
            var center = new Vector2(25f, 26.5f);
            var left = WeaponCursor.Analyze(Soft(
                (18, 25, 72), (19, 25, 138), (20, 25, 137), (21, 25, 138), (22, 25, 111),
                (18, 26, 122), (19, 26, 235), (20, 26, 231), (21, 26, 234), (22, 26, 188),
                (18, 27, 18), (19, 27, 36), (20, 27, 35), (21, 27, 36), (22, 27, 28)), Size, Size, center);
            Assert.AreEqual(WeaponCursor.Form.Bar, left.form, "왼쪽 막대");
            Assert.AreEqual(new Vector2(2.5f, 1f), left.half, "5×2 (알파 ~35 가장자리 줄 제외)");

            byte[] column = { 74, 159, 158, 158, 141, 21 }, column2 = { 101, 216, 215, 217, 192, 29 };
            var dots = new System.Collections.Generic.List<(int, int, byte)>();
            for (int i = 0; i < column.Length; i++) { dots.Add((24, 28 + i, column[i])); dots.Add((25, 28 + i, column2[i])); }
            var down = WeaponCursor.Analyze(Soft(dots.ToArray()), Size, Size, center);
            Assert.AreEqual(WeaponCursor.Form.Bar, down.form, "아래 막대");
            Assert.AreEqual(new Vector2(1f, 2.5f), down.half, "2×5: 위 막대와 같은 길이");
        }

        [Test]
        public void CenterDot_IsRound()
        {
            var shape = WeaponCursor.Analyze(Paint((x, y) => x >= 23 && x <= 25 && y >= 23 && y <= 25), Size, Size, new Vector2(24.5f, 24.5f));
            Assert.AreEqual(WeaponCursor.Form.Dot, shape.form);
            var mask = WeaponCursor.Mask(shape, 3.5f, 6f, out var area);
            var (_, partial, bounds) = Count(mask, area);
            Assert.Greater(partial, 0, "가장자리 부드럽게");
            Assert.AreEqual(10.5f, bounds.width, 1.5f, "3px × 3.5");
            int Alpha(int x, int y) => mask[(area.height - 1 - (y - area.y)) * area.width + (x - area.x)].a;
            Assert.Less(Alpha(bounds.xMin, bounds.yMin), 128, "모서리는 비어 있음 (네모 아님)");
        }

        [Test]
        public void ShotgunArc_IsASmoothArc_AtTheSameRadius()
        {
            // 반지름 14.5px 오른쪽 위 1/4 호를 1px 계단으로 찍은 그림 (산탄 scale 2 → 화면 29px)
            var shape = WeaponCursor.Analyze(Paint((x, y) =>
            {
                var p = new Vector2(x + 0.5f, y + 0.5f) - Center;
                return p.x > 3f && p.y < -3f && Mathf.Abs(p.magnitude - 14.5f) < 0.5f;
            }), Size, Size, Center);
            Assert.AreEqual(WeaponCursor.Form.Arc, shape.form);
            Assert.AreEqual(14.5f, shape.radius, 0.3f);
            Assert.AreEqual(1f, shape.width, 0.35f);
            Assert.AreEqual(-45f, shape.angle * Mathf.Rad2Deg, 3f, "오른쪽 위");
            var mask = WeaponCursor.Mask(shape, 2f, 6f, out var area);
            int Alpha(Vector2 p) => mask[(area.height - 1 - (Mathf.FloorToInt(p.y) - area.y)) * area.width + (Mathf.FloorToInt(p.x) - area.x)].a;
            var mid = new Vector2(Mathf.Cos(shape.angle), Mathf.Sin(shape.angle));
            Assert.Greater(Alpha(mid * 29f), 100, "반지름 29px 위");
            Assert.AreEqual(0, Alpha(mid * 24f), "안쪽은 비어 있음");
            Assert.AreEqual(0, Alpha(mid * 34f));
            // 같은 반지름의 여러 각도에서 고르게 덮임 → 계단(깍두기) 없음
            for (var deg = -75f; deg <= -15f; deg += 5f)
            {
                var d = new Vector2(Mathf.Cos(deg * Mathf.Deg2Rad), Mathf.Sin(deg * Mathf.Deg2Rad));
                var best = 0;
                for (var r = 27.5f; r <= 30.5f; r += 0.5f) best = Mathf.Max(best, Alpha(d * r));
                Assert.Greater(best, 128, $"{deg}° 에서 끊김 없음");
            }
        }

        [Test]
        public void EmptyPart_FallsBackToTheOriginalImage()
        {
            Assert.AreEqual(WeaponCursor.Form.None, WeaponCursor.Analyze(new Color32[Size * Size], Size, Size, Center).form);
        }

        [Test]
        public void PlayerLabels_AreFontText_InTheSameBoxes_ArrowKept()
        {
            var hud = Object.Instantiate(BattleAssets.Get.battleHud);
            try
            {
                hud.Prepare(8f);
                var font = Panels.Child<Text>(hud, "Info").font;
                for (int i = 1; i <= 2; i++)
                {
                    var marker = Panels.Child<RectTransform>(hud, $"Marker_{i}P");
                    foreach (var box in new[] { marker.Find("Label").GetComponent<Image>(), Panels.Child<Image>(hud, $"Label_{i}P") })
                    {
                        Assert.IsFalse(box.enabled, "흐린 그림은 숨김");
                        Assert.IsTrue(box.gameObject.activeSelf, "자리(배치)는 그대로");
                        var text = box.GetComponentInChildren<Text>(true);
                        Assert.AreEqual($"{i}P", text.text);
                        Assert.AreEqual(font, text.font, "HUD 폰트");
                        Assert.AreEqual(box.rectTransform.rect.size, text.rectTransform.rect.size, "같은 크기");
                        Assert.IsNotNull(text.GetComponent<Shadow>(), "얇은 그림자");
                    }
                    var chevron = marker.Find("Chevron").GetComponent<Image>();
                    Assert.IsTrue(chevron.enabled, "화살표 유지");
                    Assert.AreEqual(BattleHud.CrispChevron, chevron.sprite, "또렷한 화살표로 교체");
                    Assert.AreEqual(new Vector2(25f, 19f), chevron.rectTransform.rect.size, "칸 크기 그대로");
                }
                Assert.AreNotEqual(Panels.Child<Image>(hud, "Label_1P").GetComponentInChildren<Text>().color,
                    Panels.Child<Image>(hud, "Label_2P").GetComponentInChildren<Text>().color, "1P/2P 색 구분");
            }
            finally { Object.DestroyImmediate(hud.gameObject); }
        }

        [Test]
        public void CrispChevron_IsADownTriangle_WithAClearBackground()
        {
            var texture = BattleHud.CrispChevron.texture;
            Assert.AreEqual((100, 76), (texture.width, texture.height), "25x19 의 4배");
            byte Alpha(float x, float y) => texture.GetPixel(Mathf.FloorToInt(x * 4f), texture.height - 1 - Mathf.FloorToInt(y * 4f)).a > 0.5f ? (byte)1 : (byte)0;
            Assert.AreEqual(0, Alpha(1f, 1f), "모서리 비어 있음 (네모 배경 없음)");
            Assert.AreEqual(0, Alpha(12.5f, 17f), "꼭짓점 아래 비어 있음");
            Assert.AreEqual(1, Alpha(12.5f, 6f), "위쪽 가운데 채움");
            Assert.AreEqual(1, Alpha(7.5f, 5f), "위 변 왼쪽 끝 근처 채움");
            Assert.AreEqual(0, Alpha(7.5f, 11f), "아래로 갈수록 좁아짐");
            Assert.AreSame(texture, BattleHud.CrispChevron.texture, "한 번만 만듦");
        }

        [Test]
        public void DashLocked_DimsBothCells_WithoutLeftoverFill_ThenRecovers()
        {
            var hud = Object.Instantiate(BattleAssets.Get.battleHud);
            try
            {
                var data = BalanceJson.LoadPlayer();
                var cost = data.dash.cost;
                hud.Prepare(8f);
                LanSnapshot At(float stamina) => new LanSnapshot { Players = new[] { new LanPlayerState { Id = 1, Hp = data.health.maxHp, Stamina = stamina, WeaponSlot = 1 } } };
                Image Of(string name) => Panels.Child<Image>(hud, name);

                hud.Show(At(cost * 1.5f), 1, data, 1f);
                Assert.AreEqual(1f, Of("Dash_1").color.a);
                Assert.AreEqual(0.5f, Of("Dash_2_Fill").fillAmount, 0.001f);

                hud.Show(At(cost * 1.5f), 1, data, 1.1f, dashLocked: true); // 대시 후딜·홀드
                foreach (var name in new[] { "Dash_1", "Dash_2" })
                {
                    Assert.Less(Of(name).color.a, 1f, name + ": 잠금 중 흐리게");
                    Assert.AreEqual(0f, Of(name + "_Fill").fillAmount, name + ": 채움 잔상 없음");
                }

                hud.Show(At(cost * 1.5f), 1, data, 1.5f);
                Assert.AreEqual(1f, Of("Dash_1").color.a, "잠금 풀리면 바로 복귀");
                Assert.AreEqual(0.5f, Of("Dash_2_Fill").fillAmount, 0.001f);
            }
            finally { Object.DestroyImmediate(hud.gameObject); }
        }
    }
}
