using System.Linq;
using N3.Client.Battle;
using N3.Client.UI;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace N3.Client.Tests
{
    /// <summary>전투 화면 연출 중 상태가 남는 것: 다음 방 가리기(되돌림), HUD 킬 물결 연결.</summary>
    public sealed class CombatFxTests
    {
        [Test]
        public void NextArea_HidesOnlyRendering_RestoresAndKeepsAlreadyHidden()
        {
            var area = new GameObject("GW_Stage1_1_2");
            try
            {
                var floor = GameObject.CreatePrimitive(PrimitiveType.Cube);
                floor.transform.SetParent(area.transform);
                var off = GameObject.CreatePrimitive(PrimitiveType.Cube);
                off.transform.SetParent(area.transform);
                off.GetComponent<Renderer>().forceRenderingOff = true; // 원래 숨겨 둔 것
                var hidden = CombatFx.HideNextArea(area.scene);
                Assert.Contains(floor.GetComponent<Renderer>(), hidden);
                CollectionAssert.DoesNotContain(hidden, off.GetComponent<Renderer>());
                Assert.IsTrue(floor.GetComponent<Renderer>().forceRenderingOff);
                Assert.IsTrue(floor.GetComponent<Renderer>().enabled, "enabled 는 그대로");
                Assert.IsTrue(floor.GetComponent<Collider>().enabled, "충돌 그대로");
                CombatFx.ShowNextArea(hidden);
                CombatFx.ShowNextArea(hidden); // 여러 번 불러도 됨
                Assert.IsFalse(floor.GetComponent<Renderer>().forceRenderingOff);
                Assert.IsTrue(off.GetComponent<Renderer>().forceRenderingOff, "원래 숨겨 둔 것은 그대로");
            }
            finally { Object.DestroyImmediate(area); }
        }

        [Test]
        public void StageDressing_RehidesFromCachedRoots_WithoutDuplicates_AndHazeOnce()
        {
            var area = new GameObject("GW_Stage1_1_2");
            var mist = GameObject.CreatePrimitive(PrimitiveType.Plane);
            mist.name = "GW_Stage1_AbyssMist";
            System.Collections.Generic.List<MeshRenderer> Hazes() =>
                Object.FindObjectsByType<MeshRenderer>(FindObjectsSortMode.None).Where(r => r.name == "GW_Stage1_HeatHaze").ToList();
            try
            {
                var floor = GameObject.CreatePrimitive(PrimitiveType.Cube).GetComponent<Renderer>();
                floor.transform.SetParent(area.transform);
                var all = StageDressing.Walk(area.scene);
                var roots = StageDressing.NextAreaRoots(all);
                var hidden = StageDressing.Hide(roots);
                StageDressing.Show(hidden);
                StageDressing.Hide(roots, hidden); // F5 다시 시작: 씬을 다시 훑지 않고 숨김
                StageDressing.Hide(roots, hidden); // 두 번 불러도 중복 없음
                Assert.IsTrue(floor.forceRenderingOff);
                Assert.AreEqual(1, hidden.Count);
                StageDressing.Show(hidden);
                Assert.IsFalse(floor.forceRenderingOff);

                if (!Shader.Find("GRAFTWAKE/Heat Haze")) return;
                StageDressing.Haze(all);
                StageDressing.Haze(StageDressing.Walk(area.scene)); // 재진입: 하나만
                Assert.AreEqual(1, Hazes().Count);
            }
            finally
            {
                foreach (var r in Hazes()) Object.DestroyImmediate(r.gameObject);
                Object.DestroyImmediate(area);
                Object.DestroyImmediate(mist);
            }
        }

        [Test]
        public void HitFlash_RestoresMaterials_KeepsOneOnRehit_FollowsMaterialChange()
        {
            Assume.That(Shader.Find("GRAFTWAKE/Hit Flash") != null, "Hit Flash 셰이더 없음");
            var body = GameObject.CreatePrimitive(PrimitiveType.Cube);
            var a = new Material(Shader.Find("Sprites/Default"));
            var b = new Material(Shader.Find("Sprites/Default"));
            try
            {
                var r = body.GetComponent<Renderer>();
                r.sharedMaterial = a;
                HitFlash.Play(body);
                Assert.AreEqual(2, r.sharedMaterials.Length, "끝에 붉은 재질 하나");
                Assert.AreSame(a, r.sharedMaterials[0]);
                HitFlash.Play(body); // 재피격: 겹쳐 붙지 않음
                Assert.AreEqual(2, r.sharedMaterials.Length);
                var flash = body.GetComponent<HitFlash>();
                flash.End();
                CollectionAssert.AreEqual(new[] { a }, r.sharedMaterials, "원래 재질로");
                Assert.IsFalse(r.HasPropertyBlock(), "원래 블록이 없던 렌더러는 비움");

                r.sharedMaterial = b; // 피격 사이에 재질이 바뀜: 재사용 배열을 쓰면 안 됨
                HitFlash.Play(body);
                Assert.AreSame(b, r.sharedMaterials[0]);
                flash.End();
                CollectionAssert.AreEqual(new[] { b }, r.sharedMaterials);

                var spot = new GameObject("Spot", typeof(Light)); // 몸에 붙은 스포트라이트의 빛기둥은 붉어지지 않음
                spot.transform.SetParent(body.transform, false);
                var beam = GameObject.CreatePrimitive(PrimitiveType.Quad).GetComponent<Renderer>();
                beam.transform.SetParent(spot.transform, false);
                beam.sharedMaterial = a;
                HitFlash.Play(body);
                Assert.AreEqual(2, r.sharedMaterials.Length, "몸은 붉어짐");
                CollectionAssert.AreEqual(new[] { a }, beam.sharedMaterials, "빛기둥은 그대로");
                flash.End();
            }
            finally
            {
                Object.DestroyImmediate(body);
                Object.DestroyImmediate(a);
                Object.DestroyImmediate(b);
            }
        }

        [Test]
        public void LocalDowned_BlocksOnlyAtZeroHp_AndRecoversOnRevive()
        {
            Lan.LanPlayerState P(byte id, float hp) => new Lan.LanPlayerState { Id = id, Hp = hp };
            Assert.IsFalse(Lan.LanWorld.LocalDowned(null, 1), "스냅샷 전: 입력 허용");
            Assert.IsTrue(Lan.LanWorld.LocalDowned(new[] { P(1, 0f), P(2, 50f) }, 1), "HP 0: 막음");
            Assert.IsFalse(Lan.LanWorld.LocalDowned(new[] { P(1, 50f), P(2, 0f) }, 1), "다른 사람이 쓰러져도 나는 허용");
            Assert.IsFalse(Lan.LanWorld.LocalDowned(new[] { P(1, 30f) }, 1), "소생: 다시 허용");
        }

        [Test]
        public void Hud_KillWave_ResetsOnFirstAndReturn_SetsOnUpdates()
        {
            var hud = Object.Instantiate(Resources.Load<BattleHud>("UI/BattleHud"));
            try
            {
                hud.Prepare(8f);
                var wave = hud.GetComponentInChildren<KillWave>(true);
                Assert.IsNotNull(wave, "BattleHud 프리팹에 킬 물결이 있어야 함");
                int Kills() => wave.Kills;
                var data = N3.Shared.Content.BalanceJson.LoadPlayer();
                Lan.LanSnapshot At(uint kills) => new Lan.LanSnapshot { TeamKills = kills, Phase = Lan.LanPhase.Waves, Players = new Lan.LanPlayerState[0] };

                hud.Show(At(120), 1, data, 1f);
                Assert.AreEqual(120, Kills(), "처음: 누적값으로 맞춤");
                hud.Show(At(150), 1, data, 2f);
                Assert.AreEqual(150, Kills());
                hud.ResetKills();
                hud.Show(At(40), 1, data, 3f);
                Assert.AreEqual(0, Kills(), "복귀: 누적 처치를 새 콤보로 보지 않고 0 에서 다시");
            }
            finally { Object.DestroyImmediate(hud.gameObject); }
        }

        [Test]
        public void KillWave_DrawsArcForTimeLeft_AndRaysOnlyRightAfterKill()
        {
            var hud = Object.Instantiate(Resources.Load<BattleHud>("UI/BattleHud"));
            try
            {
                hud.Prepare(8f);
                var wave = hud.GetComponentInChildren<KillWave>(true);
                // 보이는 점의 수와 그중 오른쪽 절반 (12시에서 시계 방향으로 줄어 오른쪽부터 사라짐)
                (int all, int right) Seen(int share)
                {
                    wave.Share = share;
                    wave.SetVerticesDirty();
                    wave.Rebuild(UnityEngine.UI.CanvasUpdate.PreRender);
                    var mesh = wave.canvasRenderer.GetMesh();
                    var (vertices, colors) = (mesh.vertices, mesh.colors32);
                    var middle = wave.rectTransform.rect.center.x;
                    int all = 0, right = 0;
                    for (int i = 0; i < vertices.Length; i++)
                    {
                        Assert.IsFalse(float.IsNaN(vertices[i].x) || float.IsNaN(vertices[i].y), $"남은 시간 {share}");
                        if (colors[i].a == 0) continue;
                        all++;
                        if (vertices[i].x > middle + 1f) right++;
                    }
                    return (all, right);
                }
                wave.ResetKills(3);
                Assert.Greater(Seen(1000).right, 0, "가득: 한 바퀴");
                var half = Seen(450);
                Assert.Greater(half.all, 0);
                Assert.AreEqual(0, half.right, "절반 아래: 왼쪽만 남음");
                Assert.AreEqual(0, Seen(0).all, "시간이 끝나면 아무것도 안 보임");
                wave.SetKills(4);
                Assert.Greater(Seen(450).right, 0, "처치 순간: 빛살은 사방으로");
                wave.ResetKills(4);
                Assert.AreEqual(0, Seen(450).right, "반동 없이 맞추면 빛살 없음");
            }
            finally { Object.DestroyImmediate(hud.gameObject); }
        }

        // 연출이 끊겼을 때: 이어서 하지 않고 지난 만큼 건너뛰며, 숫자는 반드시 제자리로
        [Test]
        public void KillWave_WhenFramesAreLost_SkipsAheadAndPutsNumberBack()
        {
            var hud = Object.Instantiate(Resources.Load<BattleHud>("UI/BattleHud"));
            try
            {
                hud.Prepare(8f);
                var wave = hud.GetComponentInChildren<KillWave>(true);
                var number = Panels.Child<TMPro.TMP_Text>(hud, "Kills").rectTransform;
                var (home, size) = (number.anchoredPosition, number.localScale);
                void Home(string why)
                {
                    Assert.IsFalse(wave.Kicking, why);
                    Assert.AreEqual((home, size), (number.anchoredPosition, number.localScale), why);
                }
                void Hit(int kills, int after)
                {
                    wave.SetKills(kills);
                    Assert.IsTrue(wave.Kicking);
                    wave.Step(KillWave.Now + after);
                }

                Hit(1, 60);
                Assert.IsTrue(wave.Kicking);
                Assert.AreNotEqual(home, number.anchoredPosition, "흔들리는 중");
                wave.Step(KillWave.Now + 3000);
                Home("3초 멈춘 뒤: 남은 흔들림을 이어서 하지 않음");

                Hit(2, 60);
                wave.SetKills(3);
                Assert.AreEqual(home, number.anchoredPosition, "겹친 처치: 흔들린 자리가 아니라 제자리에서 다시");
                wave.Step(KillWave.Now - 5000);
                Home("시계가 되돌아가도 끝냄");

                Hit(4, 60);
                wave.enabled = false;
                wave.ResetKills(4); // 편집 모드에서는 OnDisable 이 불리지 않음
                Home("흔들리는 중에 꺼짐");
            }
            finally { Object.DestroyImmediate(hud.gameObject); }
        }

        [Test]
        public void Hud_Flash_IgnoresUnsetAndBrokenTimes()
        {
            var hud = Object.Instantiate(Resources.Load<BattleHud>("UI/BattleHud"));
            try
            {
                hud.Prepare(8f);
                var number = Panels.Child<TMPro.TMP_Text>(hud, "Kills");
                Color32 plain = number.color;
                float[] skipped = { float.PositiveInfinity, float.NegativeInfinity, float.NaN, -1f, 0.45f, 1e12f };
                for (int i = 0; i < skipped.Length; i++)
                {
                    hud.Flash(0f);
                    Assert.AreNotEqual(plain, (Color32)number.color, "50킬 순간");
                    hud.Flash(skipped[i]);
                    Assert.AreEqual(plain, (Color32)number.color, $"{skipped[i]}초: 원래 색");
                }
            }
            finally { Object.DestroyImmediate(hud.gameObject); }
        }

        [Test]
        public void LateEvents_KeepShotsButSkipFlashes()
        {
            Assert.IsFalse(Lan.LanWorld.Late(0f));
            Assert.IsFalse(Lan.LanWorld.Late(0.2f), "보통 지연");
            Assert.IsTrue(Lan.LanWorld.Late(0.5f), "끊긴 뒤 몰려 온 것");

            var root = new GameObject("Shots");
            var shots = new Lan.ShotTracers(root.transform, null);
            var before = Object.FindObjectsByType<ParticleSystem>(FindObjectsSortMode.None).Length;
            try
            {
                shots.Add(new Lan.LanShot { FirstId = 1, PlayerId = 1, Origin = new Vector3(500f, 1f, 500f), Yaws = new[] { 0f, 5f }, Speed = 10f, Range = 10f }, null, 0.5f, 1f);
                Assert.AreEqual(2, shots.Count, "아직 날 거리가 남은 탄은 지금 자리에서 이어짐");
                shots.End(new Lan.LanShotEnd { ShotId = 1, Guarded = true, Position = new Vector3(500f, 1f, 505f) }, false);
                Assert.AreEqual(1, shots.Count, "끝난 탄은 지움");
                Assert.AreEqual(before, Object.FindObjectsByType<ParticleSystem>(FindObjectsSortMode.None).Length, "불꽃 없음");
                shots.Add(new Lan.LanShot { FirstId = 3, PlayerId = 1, Origin = new Vector3(500f, 1f, 500f), Yaws = new[] { 0f }, Speed = 10f, Range = 10f }, null, 3f, 1f);
                Assert.AreEqual(1, shots.Count, "이미 다 날아간 탄은 만들지 않음");
            }
            finally { Object.DestroyImmediate(root); }
        }
    }
}
