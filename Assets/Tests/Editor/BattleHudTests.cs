using N3.Client.Battle;
using N3.Client.Lan;
using N3.Client.UI;
using N3.Shared.Content;
using NUnit.Framework;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace N3.Client.Tests
{
    /// <summary>HUD 프리팹의 이름이 코드와 맞고, 받은 상태가 그대로 표시되는지 확인합니다.</summary>
    public sealed class BattleHudTests
    {
        [Test]
        public void ShowsTheReceivedState()
        {
            var hud = Object.Instantiate(Resources.Load<BattleHud>("UI/BattleHud"));
            try
            {
                var data = BalanceJson.LoadPlayer();
                Assert.AreEqual(8f, MapDesignJson.Load().music.combo.inactivityTimeoutSeconds, "콤보 시간은 맵 JSON 값");
                hud.Prepare(8f);
                var state = new LanSnapshot
                {
                    Tick = 30 * 198, TeamKills = 42, Phase = LanPhase.Waves, UltimatePoints = 45f,
                    Players = new[]
                    {
                        new LanPlayerState { Id = 1, Hp = data.health.maxHp * 0.5f, Stamina = data.dash.cost * 1.5f, WeaponSlot = 1, Ammo = 24, Rage = data.rage.maxGauge * 0.25f },
                        new LanPlayerState { Id = 2, Hp = data.health.maxHp, Stamina = 0f, WeaponSlot = 3 },
                    },
                };
                hud.Show(state, 1, data, 10f);
                hud.Show(state, 1, data, 14f);
                float Fill(string name) => Panels.Child<Image>(hud, name).fillAmount;
                float Alpha(string name) => Panels.Child<Image>(hud, name).color.a;
                string Number(string name) => Panels.Child<TMP_Text>(hud, name).text;
                Assert.AreEqual(0.5f, Fill("Health_1P_Fill"), 0.001f);
                Assert.AreEqual(1f, Fill("Health_2P_Fill"), 0.001f);
                Assert.AreEqual(0.5f, Fill("Kills_Ring_Fill"), 0.001f, "콤보 8초 중 4초 남음");
                Assert.AreEqual(0.25f, Fill("Rage_Fill"), 0.001f, "내 게이지");
                Assert.AreEqual(1f, Alpha("Dash_1"));
                Assert.Less(Alpha("Dash_2"), 1f, "스태미나가 한 번치뿐");
                Assert.AreEqual(1f, Alpha("Weapon_1"));
                Assert.Less(Alpha("Weapon_2"), 1f);
                Assert.AreEqual("24/30", Number("Ammo"));
                Assert.AreEqual("42", Number("Kills"));
                Assert.AreEqual("03:18", Number("Elapsed"));

                hud.Show(state, 2, data, 20f);
                Assert.AreEqual("", Number("Ammo"), "칼은 탄이 없음");
                Assert.AreEqual(0f, Fill("Kills_Ring_Fill"));
            }
            finally { Object.DestroyImmediate(hud.gameObject); }
        }

        [Test]
        public void ReloadGauge_ShowsWindowMissAndPerfect()
        {
            var hud = Object.Instantiate(Resources.Load<BattleHud>("UI/BattleHud"));
            try
            {
                hud.Prepare(8f);
                var timer = new ReloadTimer();
                float Alpha() => Panels.Child<CanvasGroup>(hud, "Reload").alpha;
                var fill = Panels.Child<Image>(hud, "Reload_Fill");
                var zone = Panels.Child<Image>(hud, "Reload_Zone").rectTransform;
                var marker = Panels.Child<RectTransform>(hud, "Reload_Marker");
                hud.ShowReload(timer, 0f);
                Assert.AreEqual(0f, Alpha(), "재장전 중이 아니면 숨김");

                timer.Begin(10f, 2f);
                hud.ShowReload(timer, 10f + 2f * ActiveReload.Start);
                Assert.AreEqual(1f, Alpha());
                Assert.AreEqual(ActiveReload.Start, fill.fillAmount, 0.001f);
                Assert.AreEqual(zone.anchoredPosition.x - zone.sizeDelta.x * 0.5f, marker.anchoredPosition.x, 0.5f, "성공 구간 시작이 띠의 왼쪽 끝");
                hud.ShowReload(timer, 10f + 2f * ActiveReload.End);
                Assert.AreEqual(zone.anchoredPosition.x + zone.sizeDelta.x * 0.5f, marker.anchoredPosition.x, 0.5f, "끝이 오른쪽 끝");

                Assert.AreEqual(ActiveReload.Result.Ignored, timer.Click(10.1f), "시작 직후는 안 셈");
                Assert.AreEqual(ActiveReload.Result.Miss, timer.Click(10.6f));
                Assert.AreEqual(ActiveReload.Result.Ignored, timer.Click(11.1f), "한 번만");
                hud.ShowReload(timer, 11.1f);
                Assert.AreNotEqual(Color.white, fill.color, "놓치면 어두워짐");
                timer.End(12f);
                hud.ShowReload(timer, 12f);
                Assert.AreEqual(0f, Alpha());

                // 서버 상태로 따라가기: 클릭 뒤 서버가 끝내면 성공, 안 받아 주면 원래 진행
                timer.Follow(true, 1, 2f, 20f, 0.1f);
                Assert.AreEqual(ActiveReload.Result.Perfect, timer.Click(21f));
                Assert.AreEqual(0.55f, timer.Share(21.2f), 0.001f, "확인을 기다리는 동안 멈춤");
                timer.Follow(false, 1, 2f, 21.2f, 0.1f);
                Assert.AreEqual(1, timer.Perfects);
                hud.ShowReload(timer, 21.25f);
                Assert.Greater(Alpha(), 0f, "성공 번쩍임");
                hud.ShowReload(timer, 22f);
                Assert.AreEqual(0f, Alpha());
                timer.Follow(true, 1, 2f, 30f, 0f);
                timer.Click(31.1f);
                Assert.AreEqual(0.8f, timer.Share(31.6f), 0.001f, "확인이 없으면 원래 진행");
                timer.Follow(true, 2, 1.8f, 31.7f, 0f);
                Assert.AreEqual(0f, timer.Share(31.7f), 0.001f, "무기를 바꿔 재장전하면 처음부터");
                Assert.AreEqual(1, timer.Perfects);
                timer.End(35f);

                // 왕복 0.45초: 확인도 그만큼 늦게 옴. 서버가 안 받아 원래대로 끝난 것은 성공이 아님
                timer.Follow(true, 1, 1.2f, 40f, 0.45f);
                Assert.AreEqual(ActiveReload.Result.Perfect, timer.Click(40.2f));
                timer.Follow(false, 1, 1.2f, 40.75f, 0.45f);
                Assert.AreEqual(2, timer.Perfects, "지연이 커도 성공 확인");
                timer.Follow(true, 1, 1.2f, 50f, 0.45f);
                timer.Click(50.3f);
                timer.Follow(false, 1, 1.2f, 51.2f, 0.45f);
                Assert.AreEqual(2, timer.Perfects, "원래 시간에 끝남");
            }
            finally { Object.DestroyImmediate(hud.gameObject); }
        }

        [Test]
        public void Combo_CountsConsecutiveTeamKills_ClearsOnTimeout()
        {
            var hud = Object.Instantiate(Resources.Load<BattleHud>("UI/BattleHud"));
            try
            {
                hud.Prepare(8f);
                var wave = hud.GetComponentInChildren<KillWave>(true);
                Assert.IsNotNull(wave, "BattleHud 프리팹에 킬 물결이 있어야 함");
                var data = BalanceJson.LoadPlayer();
                string shown = null;
                float ring = 0f;
                int aura = 0;
                void Show(uint teamKills, float now)
                {
                    hud.Show(new LanSnapshot { TeamKills = teamKills, Phase = LanPhase.Waves, Players = new LanPlayerState[0] }, 1, data, now);
                    shown = Panels.Child<TMP_Text>(hud, "Kills").text;
                    ring = Panels.Child<Image>(hud, "Kills_Ring_Fill").fillAmount;
                    aura = wave.Kills;
                }

                Assert.AreEqual("0", Panels.Child<TMP_Text>(hud, "Kills").text, "시작: 첫 상태 전에도 0");
                Show(0, 0f);
                Assert.AreEqual(("0", 0f, 0), (shown, ring, aura), "처치 전: 0");
                Show(185, 1f);
                Assert.AreEqual(("185", 185), (shown, aura), "첫 상태의 처치는 그대로 콤보");
                Show(185, 5f);
                Assert.AreEqual("185", shown, "같은 수: 갱신 없이 유지");
                Assert.AreEqual(0.5f, ring, 0.001f, "같은 수는 링을 다시 채우지 않음");
                Show(185, 9f);
                Assert.AreEqual(("0", 0f, 0), (shown, ring, aura), "8초 정확히: 같은 수여도 숫자 0, 링·물결 지움");
                Assert.IsFalse(wave.enabled, "물결 숨김");
                Show(186, 10f);
                Assert.AreEqual(("1", 1), (shown, aura), "끊긴 뒤 누적 186 은 콤보 1");
                Assert.IsTrue(wave.enabled);
                Assert.AreEqual(1f, ring, 0.001f);

                Show(189, 11f);
                Assert.AreEqual(("4", 4), (shown, aura), "여러 마리 한꺼번에: 늘어난 만큼");
                Show(195, 19f);
                Assert.AreEqual("6", shown, "중간 0 프레임 없이 시간 초과 뒤 처치: 늘어난 만큼부터");

                Show(0, 20f);
                Assert.AreEqual(("0", 0f, 0), (shown, ring, aura), "누적이 줄면(다시 시작) 0");
                Show(1, 21f);
                Assert.AreEqual(("1", 1), (shown, aura), "185->0->1");

                Show(3, 22f);
                hud.ResetKills();
                Show(40, 23f);
                Assert.AreEqual(("0", 0f, 0), (shown, ring, aura), "복귀: 누적을 새 콤보로 보지 않고 옛 콤보도 0");
                Show(41, 24f);
                Assert.AreEqual(("1", 1), (shown, aura));
                hud.ResetKills();
                Show(41, 40f);
                Assert.AreEqual("0", shown, "시간 지난 옛 콤보를 되살리지 않음");
            }
            finally { Object.DestroyImmediate(hud.gameObject); }
        }

        [Test]
        public void Combo_HoldsBetweenRooms_AndAcrossLiftSceneChange()
        {
            var hud = Object.Instantiate(Resources.Load<BattleHud>("UI/BattleHud"));
            var next = Object.Instantiate(Resources.Load<BattleHud>("UI/BattleHud"));
            var fresh = Object.Instantiate(Resources.Load<BattleHud>("UI/BattleHud"));
            try
            {
                var data = BalanceJson.LoadPlayer();
                string Show(BattleHud on, LanPhase phase, uint kills, float now)
                {
                    on.Show(new LanSnapshot { TeamKills = kills, Phase = phase, Players = new LanPlayerState[0] }, 1, data, now);
                    return Panels.Child<TMP_Text>(on, "Kills").text;
                }

                hud.Prepare(8f);
                Assert.AreEqual("0", Show(hud, LanPhase.Waves, 0, 0f));
                Assert.AreEqual("30", Show(hud, LanPhase.Waves, 30, 1f));
                Assert.AreEqual("30", Show(hud, LanPhase.Cleared, 30, 5f));
                Assert.AreEqual("30", Show(hud, LanPhase.Cleared, 30, 60f), "문이 열린 뒤 다음 방까지: 멈춤");
                Assert.AreEqual("30", Show(hud, LanPhase.StartDelay, 30, 62f));
                Assert.AreEqual(1f, Panels.Child<Image>(hud, "Kills_Ring_Fill").fillAmount, 0.001f, "링은 가득 찬 채");
                Assert.AreEqual("30", Show(hud, LanPhase.Waves, 30, 77f), "첫 몬스터에게 닿을 16초");
                Assert.AreEqual("33", Show(hud, LanPhase.Waves, 33, 77.5f));
                Assert.AreEqual("0", Show(hud, LanPhase.Waves, 33, 85.5f), "웨이브 중에는 그대로 8초");
                Assert.AreEqual("7", Show(hud, LanPhase.Waves, 40, 86f));
                Assert.AreEqual("7", Show(hud, LanPhase.Complete, 40, 90f), "승강기 탑승");

                next.Prepare(8f);
                next.ResetKills();
                Assert.AreEqual("7", Show(next, LanPhase.Waiting, 40, 120f), "2스테이지 새 HUD 가 이어받음");
                Assert.AreEqual("9", Show(next, LanPhase.Waves, 42, 130f));

                fresh.Prepare(8f);
                fresh.ResetKills();
                Assert.AreEqual("0", Show(fresh, LanPhase.Waiting, 40, 140f), "한 번만 이어받음");

                Show(next, LanPhase.Complete, 42, 141f);
                fresh.ResetKills();
                Assert.AreEqual("0", Show(fresh, LanPhase.Waiting, 0, 142f), "새 전투는 0 부터");
            }
            finally
            {
                Object.DestroyImmediate(hud.gameObject);
                Object.DestroyImmediate(next.gameObject);
                Object.DestroyImmediate(fresh.gameObject);
            }
        }

        [Test]
        public void CreatureHit_GushesOneWay_TowardDirection_WithoutFloorDecal()
        {
            var gush = BattleAssets.Get.bloodGush;
            Assert.IsNotEmpty(gush, "BattleAssets.bloodGush 연결");
            foreach (var prefab in gush)
            {
                Assert.IsNotNull(prefab);
                StringAssert.StartsWith("Assets/KriptoFX/VolumetricBloodFX/Prefabs/", UnityEditor.AssetDatabase.GetAssetPath(prefab));
                Assert.AreEqual(1, prefab.GetComponentsInChildren<BFX_ManualAnimationUpdate>(true).Length, prefab.name + ": 사방으로 터지지 않게 줄기 하나만");
            }

            var effect = BattleFx.CreatureHit(new Vector3(0f, 2f, 0f), new Vector3(-1f, 0.3f, 0f));
            try
            {
                Assert.IsNotNull(effect);
                Assert.Less(Vector3.Distance(Vector3.left, effect.transform.right), 1e-3f, "피 줄기(로컬 +X)가 direction 의 수평 방향으로");
                Assert.IsEmpty(effect.GetComponentsInChildren<BFX_DecalSettings>(), "바닥 혈흔 없음");
            }
            finally
            {
                Object.DestroyImmediate(effect);
            }
        }

        [Test]
        public void MonsterHit_TintsOnlyTheStream_AndLeavesPlayerBloodUnchanged()
        {
            var assets = BattleAssets.Get;
            var original = assets.monsterBlood;
            var props = new MaterialPropertyBlock();
            GameObject monster = null, player = null;
            try
            {
                assets.monsterBlood = new Color32(200, 20, 30, 128);
                monster = BattleFx.MonsterHit(Vector3.up, Vector3.right);
                player = BattleFx.CreatureHit(Vector3.up, Vector3.right);
                var stream = monster.GetComponentInChildren<BFX_ManualAnimationUpdate>(true).GetComponent<Renderer>();
                stream.GetPropertyBlock(props);
                Assert.AreEqual(assets.monsterBlood, (Color32)props.GetColor("_MonsterBlood"), "rgb = 색, 알파 = 밝기");
                var effects = new[] { monster, player };
                for (int e = 0; e < effects.Length; e++)
                {
                    Assert.IsEmpty(effects[e].GetComponentsInChildren<BFX_DecalSettings>(), "바닥 혈흔 없음");
                    var renderers = effects[e].GetComponentsInChildren<Renderer>(true);
                    for (int i = 0; i < renderers.Length; i++)
                    {
                        if (renderers[i] == stream) continue;
                        renderers[i].GetPropertyBlock(props);
                        Assert.IsFalse(props.HasColor("_MonsterBlood"), "줄기 말고는 색 없음");
                    }
                }
            }
            finally
            {
                assets.monsterBlood = original;
                Object.DestroyImmediate(monster);
                Object.DestroyImmediate(player);
            }
        }

        [Test]
        public void Dash_ShowsReady_Spent_Recharging_Waiting_AndDowned()
        {
            var hud = Object.Instantiate(Resources.Load<BattleHud>("UI/BattleHud"));
            try
            {
                var data = BalanceJson.LoadPlayer();
                var cost = data.dash.cost;
                hud.Prepare(8f);
                LanSnapshot At(float stamina, float hp) => new LanSnapshot { Players = new[] { new LanPlayerState { Id = 1, Hp = hp, Stamina = stamina, WeaponSlot = 1 } } };
                Image Of(string name) => Panels.Child<Image>(hud, name);
                var max = data.health.maxHp;

                hud.Show(At(cost * 0.5f, max), 1, data, 1f);
                Assert.Less(Of("Dash_1").color.a, 1f, "쓴 칸은 흐린 바탕");
                Assert.AreEqual(0.5f, Of("Dash_1_Fill").fillAmount, 0.001f, "채워진 만큼 표시");
                Assert.AreEqual(Image.Type.Filled, Of("Dash_1_Fill").type);
                Assert.AreEqual(Of("Dash_1").sprite, Of("Dash_1_Fill").sprite, "기존 그림을 그대로 씀");
                Assert.AreEqual(0f, Of("Dash_2_Fill").fillAmount);
                var waiting = Of("Dash_1_Fill").color.a;

                hud.Show(At(cost * 1.25f, max), 1, data, 2f);
                Assert.AreEqual(1f, Of("Dash_1").color.a, "찬 칸은 사용 가능");
                Assert.AreEqual(0f, Of("Dash_1_Fill").fillAmount);
                Assert.AreEqual(0.25f, Of("Dash_2_Fill").fillAmount, 0.001f);
                Assert.Greater(Of("Dash_2_Fill").color.a, waiting, "스태미나가 오르는 중: 회복 중으로 밝게");
                hud.Show(At(cost * 1.25f, max), 1, data, 2.1f);
                Assert.Greater(Of("Dash_2_Fill").color.a, waiting, "스냅샷 사이 같은 값은 회복 중 유지");
                hud.Show(At(cost * 1.25f, max), 1, data, 3f);
                Assert.AreEqual(waiting, Of("Dash_2_Fill").color.a, 0.001f, "멈춰 있으면 회복 대기");

                hud.Show(At(cost * 2f, 0f), 1, data, 4f);
                Assert.Less(Of("Dash_1").color.a, 1f, "쓰러짐(제압): 스태미나가 있어도 쓸 수 없음");
                Assert.Less(Of("Dash_2").color.a, 1f);
                Assert.AreEqual(0f, Of("Dash_1_Fill").fillAmount);
                Assert.AreEqual(0f, Of("Dash_2_Fill").fillAmount);

                hud.Show(At(cost * 2f, max), 1, data, 5f);
                Assert.AreEqual(1f, Of("Dash_1").color.a, "소생 뒤 두 칸 다 사용 가능");
                Assert.AreEqual(1f, Of("Dash_2").color.a);
            }
            finally { Object.DestroyImmediate(hud.gameObject); }
        }

        [Test]
        public void Markers_SnapToWholePixels()
        {
            var hud = Object.Instantiate(Resources.Load<BattleHud>("UI/BattleHud"));
            try
            {
                hud.Prepare(8f);
                foreach (var name in new[] { "Marker_1P", "Marker_2P" })
                {
                    var canvas = Panels.Child<RectTransform>(hud, name).GetComponent<Canvas>();
                    Assert.IsNotNull(canvas, name + ": 따로 캔버스 (움직여도 HUD 전체를 다시 만들지 않음)");
                    Assert.IsTrue(canvas.overridePixelPerfect && canvas.pixelPerfect, name + ": 정수 픽셀 정렬");
                }
            }
            finally { Object.DestroyImmediate(hud.gameObject); }
        }

        [Test]
        public void Flash_ChangesKillTextAndRingColor_ThenRestores()
        {
            var hud = Object.Instantiate(Resources.Load<BattleHud>("UI/BattleHud"));
            try
            {
                hud.Prepare(8f);
                var text = Panels.Child<TMP_Text>(hud, "Kills");
                var ring = Panels.Child<Image>(hud, "Kills_Ring_Fill");
                var (textColor, ringColor) = (text.color, ring.color);
                hud.Flash(0f);
                Assert.AreNotEqual(textColor, text.color, "50킬 순간 숫자 색이 바뀜");
                Assert.AreNotEqual(ringColor, ring.color, "링 색도 같이");
                hud.Flash(1f);
                Assert.AreEqual((textColor, ringColor), (text.color, ring.color), "끝나면 원래 색");
                hud.Flash(float.PositiveInfinity);
                Assert.AreEqual((textColor, ringColor), (text.color, ring.color), "달성한 적 없음");
            }
            finally { Object.DestroyImmediate(hud.gameObject); }
        }
    }
}
