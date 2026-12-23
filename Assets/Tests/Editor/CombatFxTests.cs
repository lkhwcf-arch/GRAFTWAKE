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
        public void FloorBlood_DoesNotTouchUnityRandom()
        {
            Random.InitState(1234);
            var before = Random.state;
            CombatFx.Blood(new Vector3(0f, -5000f, 0f), 2f, true, 1f); // 바닥 없음: 아무것도 안 생김
            Assert.AreEqual(before, Random.state, "1인 스폰·지연 판정의 난수 순서를 바꾸지 않음");
        }

        [Test]
        public void FloorBlood_NonlethalHit_LeavesDenseSplashPools_OnFloorOnly()
        {
            var floor = GameObject.CreatePrimitive(PrimitiveType.Cube);
            floor.transform.position = new Vector3(0f, 1000f, 0f);
            floor.transform.localScale = new Vector3(20f, 1f, 20f);
            Physics.SyncTransforms();
            var top = new Vector3(0f, 1000.5f, 0f);
            try
            {
                var tint = BattleAssets.Get.monsterFloorBlood;
                CombatFx.Blood(top, 1.4f, false, 4f, tint);
                var made = Object.FindObjectsByType<MeshRenderer>(FindObjectsSortMode.None)
                    .Where(r => r.name == "Blood" && Mathf.Abs(r.transform.position.y - top.y) < 0.1f).ToList();
                Assert.AreEqual(3, made.Count, "본 자국 + 웅덩이 2");
                var props = new MaterialPropertyBlock();
                for (int i = 0; i < made.Count; i++)
                {
                    made[i].GetPropertyBlock(props);
                    Assert.AreEqual(tint, (Color32)props.GetColor("_Color"), "몬스터 혈흔 색");
                }
                Assert.GreaterOrEqual(made.Count(r => r.sharedMaterial.mainTexture.name == "BloodSplash"), 2, "흩뿌림은 진한 웅덩이");
                foreach (var r in made) Object.DestroyImmediate(r.gameObject);
            }
            finally { Object.DestroyImmediate(floor); }
        }

        [Test]
        public void FloorBlood_PoolCapsAtMax_ReusesExpiredFirst_AndSurvivesCleanup()
        {
            var floor = GameObject.CreatePrimitive(PrimitiveType.Cube);
            floor.transform.position = new Vector3(0f, 2000f, 0f);
            floor.transform.localScale = new Vector3(40f, 1f, 40f);
            Physics.SyncTransforms();
            var top = new Vector3(0f, 2000.5f, 0f);
            System.Collections.Generic.List<MeshRenderer> Here(bool inactive) =>
                Object.FindObjectsByType<MeshRenderer>(inactive ? FindObjectsInactive.Include : FindObjectsInactive.Exclude, FindObjectsSortMode.None)
                    .Where(r => r.name == "Blood" && Mathf.Abs(r.transform.position.y - top.y) < 0.1f).ToList();
            try
            {
                for (int i = 0; i < 40; i++) CombatFx.Blood(top, 1f, true, 4f); // 160 개 요청
                Assert.AreEqual(CombatFx.MaxDecals, Here(true).Count, "64 개를 넘지 않고 오래된 것을 옮겨 씀");
                Assert.AreEqual(CombatFx.MaxDecals, CombatFx.DecalCount);

                var expired = Here(false)[0];
                expired.gameObject.SetActive(false); // 수명 끝 (BloodDecal.Update 가 끔)
                CombatFx.Blood(top, 1f, false, 4f);
                Assert.IsTrue(expired.gameObject.activeSelf, "꺼진 것을 먼저 재사용");
                Assert.AreEqual(CombatFx.MaxDecals, Here(true).Count, "새로 만들지 않음");

                foreach (var r in Here(true)) Object.DestroyImmediate(r.gameObject); // 씬 정리
                CombatFx.Blood(top, 1f, false, 4f);
                Assert.AreEqual(3, CombatFx.DecalCount, "사라진 것은 풀에서 빠지고 새로 만듦");
            }
            finally
            {
                foreach (var r in Here(true)) Object.DestroyImmediate(r.gameObject);
                Object.DestroyImmediate(floor);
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
        public void Hud_KillWave_ResetsOnFirstAndRejoin_SetsOnUpdates()
        {
            var hud = Object.Instantiate(Resources.Load<BattleHud>("UI/BattleHud"));
            try
            {
                hud.Prepare(8f);
                var wave = hud.GetComponentInChildren<KillWave>(true);
                Assert.IsNotNull(wave, "BattleHud 프리팹에 킬 물결이 있어야 함");
                int Kills() => wave.Kills;
                var data = N3.Shared.Content.BalanceJson.LoadPlayer();
                Lan.LanSnapshot At(uint kills) => new Lan.LanSnapshot { TeamKills = kills, Players = new Lan.LanPlayerState[0] };

                hud.Show(At(120), 1, data, 1f);
                Assert.AreEqual(120, Kills(), "처음: 누적값으로 맞춤");
                hud.Show(At(150), 1, data, 2f);
                Assert.AreEqual(150, Kills());
                hud.ResetKills();
                hud.Show(At(40), 1, data, 3f);
                Assert.AreEqual(0, Kills(), "재접속·복귀: 누적 처치를 새 콤보로 보지 않고 0 에서 다시");
            }
            finally { Object.DestroyImmediate(hud.gameObject); }
        }
    }
}
