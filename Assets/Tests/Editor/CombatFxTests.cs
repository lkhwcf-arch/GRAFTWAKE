using System.Linq;
using N3.Client.Battle;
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
                CombatFx.Blood(top, 1.4f, false, 4f); // 몬스터 피격과 같은 값
                var made = Object.FindObjectsByType<MeshRenderer>(FindObjectsSortMode.None)
                    .Where(r => r.name == "Blood" && Mathf.Abs(r.transform.position.y - top.y) < 0.1f).ToList();
                Assert.AreEqual(3, made.Count, "본 자국 + 웅덩이 2");
                Assert.GreaterOrEqual(made.Count(r => r.sharedMaterial.mainTexture.name == "BloodSplash"), 2, "흩뿌림은 진한 웅덩이");
                foreach (var r in made) Object.DestroyImmediate(r.gameObject);
            }
            finally { Object.DestroyImmediate(floor); }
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
            var hud = Object.Instantiate(BattleAssets.Get.battleHud);
            try
            {
                hud.Prepare(8f);
                var wave = new GameObject("Wave", typeof(RectTransform)).AddComponent<GWKillWaveV2>();
                wave.transform.SetParent(hud.transform, false);
                var link = new SerializedObject(hud);
                link.FindProperty("wave").objectReferenceValue = wave;
                link.ApplyModifiedPropertiesWithoutUndo();
                int Kills() => new SerializedObject(wave).FindProperty("kills").intValue;
                var data = N3.Shared.Content.BalanceJson.LoadPlayer();
                Lan.LanSnapshot At(uint kills) => new Lan.LanSnapshot { TeamKills = kills, Players = new Lan.LanPlayerState[0] };

                hud.Show(At(120), 1, data, 1f);
                Assert.AreEqual(120, Kills(), "처음: 누적값으로 맞춤");
                hud.Show(At(150), 1, data, 2f);
                Assert.AreEqual(150, Kills());
                hud.ResetKills();
                hud.Show(At(40), 1, data, 3f);
                Assert.AreEqual(40, Kills(), "재접속·복귀: 다시 맞춤");
            }
            finally { Object.DestroyImmediate(hud.gameObject); }
        }
    }
}
