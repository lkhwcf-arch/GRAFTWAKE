using System.Linq;
using System.Reflection;
using N3.Client.Battle;
using N3.Client.Testing;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

namespace N3.Client.Tests
{
    public sealed class PlayerMotionTests
    {
        static float Turn(float degrees, ref bool backward) =>
            CharacterMotion.LegTurn(Quaternion.AngleAxis(degrees, Vector3.up) * Vector3.forward * 6f, Vector3.forward, ref backward);

        [Test]
        public void Legs_FollowMovement_UpToTheWaistLimit()
        {
            var backward = false;
            Assert.That(Turn(0f, ref backward), Is.EqualTo(0f).Within(0.1f), "앞으로");
            Assert.That(Turn(45f, ref backward), Is.EqualTo(45f).Within(0.1f), "오른쪽 앞");
            Assert.That(Turn(-90f, ref backward), Is.EqualTo(-70f).Within(0.1f), "왼쪽 옆걸음은 허리 한도까지");
            Assert.IsFalse(backward);
            Assert.That(Turn(180f, ref backward), Is.EqualTo(0f).Within(0.1f), "뒤로 걷기는 다리를 돌리지 않음");
            Assert.IsTrue(backward);
            Assert.That(Turn(135f, ref backward), Is.EqualTo(-45f).Within(0.1f), "오른쪽 뒤");
        }

        [Test]
        public void Backward_DoesNotFlickerNearTheSide()
        {
            var backward = false;
            Turn(103f, ref backward);
            Assert.IsFalse(backward, "앞으로 뛰던 중 103도는 그대로 앞");
            Turn(120f, ref backward);
            Assert.IsTrue(backward);
            Turn(103f, ref backward);
            Assert.IsTrue(backward, "뒤로 걷던 중 103도는 그대로 뒤");
        }

        // 칼끝 수평 방향 (캐릭터 정면 기준, 오른쪽 +)
        static Vector3 Tip(float yaw) => Quaternion.AngleAxis(yaw, Vector3.up) * Vector3.forward;

        // 판정 시간은 balance 그대로, 동작 시간은 공격 직후 한 프레임에서 시작해 다음 공격 전에 끝남 (광폭화 최대 공속 포함)
        [Test]
        public void BladeSwing_KeepsHitWindow_EndsBeforeNextAttack()
        {
            var player = N3.Shared.Content.BalanceJson.LoadPlayer();
            var blade = System.Array.Find(player.weapons, w => w.IsBlade);
            Assert.AreEqual(blade.damageStartSeconds, PlayerWeapons.SwingHitStart, 1e-4f, "판정 시작 0.08 그대로");
            Assert.AreEqual(blade.damageEndSeconds, PlayerWeapons.SwingHitEnd, 1e-4f, "판정 끝 0.18 그대로");
            Assert.Less(PlayerWeapons.SwingSeconds, blade.attackIntervalSeconds * (1f - player.rage.attackSpeedBonusFractions.Max()), "연속 공격: 복귀 중에 다음 휘두르기가 끊지 않음");
            Assert.Greater(PlayerWeapons.SwingSeconds, PlayerWeapons.SwingHold + 0.1f, "잔광 뒤 천천히 복귀");
        }

        // 05_Crescent: 루트 = Facing(forward, down) * Euler(0,0,75) (BattleFx.Slash), 05_Cut1..5 는 루트 XY 평면 이미지.
        // 이미지 밝기 중심 각도(루트 XY, GPT 실측)를 같은 회전으로 월드에 옮겨, 그 조각이 나오는 시각의 칼끝과 맞는지 봄
        [Test]
        public void BladeSwing_TipFollowsCrescentCuts_Horizontally()
        {
            var forward = Vector3.forward;
            var root = Quaternion.LookRotation(Vector3.down, Vector3.Cross(Vector3.down, forward)) * Quaternion.Euler(0f, 0f, 75f);
            float[] times = { 0.023f, 0.046f, 0.069f, 0.092f, 0.115f }, images = { -128f, -86f, -46f, -19f, 3f };
            for (int i = 0; i < times.Length; i++)
            {
                var cut = root * new Vector3(Mathf.Cos(images[i] * Mathf.Deg2Rad), Mathf.Sin(images[i] * Mathf.Deg2Rad), 0f);
                Assert.AreEqual(0f, cut.y, 1e-4f, "조각은 바닥과 나란함");
                Assert.Less(Vector3.Angle(cut, Tip(PlayerWeapons.SwingYaw(times[i]))), 2f, $"05_Cut{i + 1} ({times[i]}초): 칼끝이 조각 방향");
                Assert.AreEqual(1f, PlayerWeapons.SwingWeight(times[i]), 1e-5f, "조각이 나오는 동안 완전히 휘두른 자세");
            }
            Assert.Greater(PlayerWeapons.SwingYaw(0f), 80f, "오른편에서 시작");
            Assert.Less(Vector3.SignedAngle(forward, Tip(PlayerWeapons.SwingYaw(PlayerWeapons.SwingHold)), Vector3.up), -80f, "왼쪽까지 넓게");
            Assert.AreEqual(1f, PlayerWeapons.SwingWeight(PlayerWeapons.SwingHold), 1e-5f, "잔광 끝까지 유지");
        }

        // 첫 프레임은 대기 자세, 오른편→왼쪽으로만 돌며 점점 느려지고, 끝에 대기 자세로 이어짐. 튀지 않음
        [Test]
        public void BladeSwing_StartsAtRest_DeceleratesThenReturns_WithoutJumps()
        {
            Assert.AreEqual(0f, PlayerWeapons.SwingWeight(-1f), "휘두르지 않음");
            Assert.AreEqual(0f, PlayerWeapons.SwingWeight(0f), "Swing 한 프레임: 대기 자세 그대로 (튀지 않음)");
            Assert.Greater(PlayerWeapons.SwingWeight(1f / 60f), 0.7f, "60fps 다음 프레임엔 이미 오른편 자세");
            Assert.AreEqual(0f, PlayerWeapons.SwingChest(-1f), "휘두르지 않으면 상체 그대로");
            Assert.Less(PlayerWeapons.SwingWeight(PlayerWeapons.SwingSeconds - 0.005f), 0.01f, "끝에 대기 자세로 이어짐");
            Assert.AreEqual(0f, PlayerWeapons.SwingWeight(PlayerWeapons.SwingSeconds));
            Assert.AreEqual(0f, PlayerWeapons.SwingChest(PlayerWeapons.SwingSeconds), "상체도 원래대로");

            const float step = 0.005f;
            float lastYaw = PlayerWeapons.SwingYaw(0f), lastWeight = 0f, lastChest = 0f, firstSpeed = 0f, speed = 0f;
            for (var t = step; t <= PlayerWeapons.SwingSeconds + step; t += step)
            {
                float yaw = PlayerWeapons.SwingYaw(t), weight = PlayerWeapons.SwingWeight(t), chest = PlayerWeapons.SwingChest(t);
                Assert.LessOrEqual(yaw, lastYaw + 1e-4f, $"{t:0.000}초: 되돌아가지 않음");
                Assert.Less(lastYaw - yaw, 12f, $"{t:0.000}초: 칼끝이 튀지 않음");
                Assert.Less(Mathf.Abs(weight - lastWeight), 0.4f, $"{t:0.000}초: 자세 비중이 튀지 않음");
                Assert.Less(Mathf.Abs(chest - lastChest), 12f, $"{t:0.000}초: 상체가 튀지 않음 (시작 0.023초 비틀기 포함)");
                if (t <= PlayerWeapons.SwingRise + 1e-4f) firstSpeed = Mathf.Max(firstSpeed, lastYaw - yaw);
                if (t > 0.115f && t <= PlayerWeapons.SwingHold) speed = Mathf.Max(speed, lastYaw - yaw);
                lastYaw = yaw;
                lastWeight = weight;
                lastChest = chest;
            }
            Assert.Less(speed, firstSpeed * 0.5f, "마지막 조각 뒤 잔광 따라 감속");
            Assert.AreEqual(0f, PlayerWeapons.SwingYaw(PlayerWeapons.SwingHold) - PlayerWeapons.SwingYaw(PlayerWeapons.SwingHold - step), 0.1f, "잔광 끝에서 멈춤");
        }

        // 과하게 꺾이지 않음: 상체 비틀기 30도 이내, 팔이 (비틀린) 가슴을 가로지르지 않고, 손가락(칼끝보다 30도 왼쪽: PlayerSetup KnifeTilt 60)과 팔 방향 차이 45도 이내
        [Test]
        public void BladeSwing_StaysWithinBodyLimits()
        {
            for (var t = 0f; t <= PlayerWeapons.SwingSeconds; t += 0.005f)
            {
                float yaw = PlayerWeapons.SwingYaw(t), chest = PlayerWeapons.SwingChest(t), hand = PlayerWeapons.SwingHandYaw(yaw);
                Assert.LessOrEqual(Mathf.Abs(chest), 30f, $"{t:0.000}초: 상체 비틀기");
                if (PlayerWeapons.SwingWeight(t) < 1f) continue;
                Assert.GreaterOrEqual(hand - chest, -50f, $"{t:0.000}초: 오른팔이 가슴 앞을 지나지 않음");
                Assert.LessOrEqual(Mathf.Abs(hand - (yaw - 30f)), 45f, $"{t:0.000}초: 손목이 과하게 꺾이지 않음");
            }
        }

        // 전투 무기 교체: 총은 손이 닿을 때까지 등에 있고, 그 전에 쏘면 바로 조준 자세. 칼은 들지 않으면 오른쪽 허벅지 칼집
        [Test]
        public void Equip_TakesGunFromTheBack_BladeReturnsToTheRightSheath()
        {
            var player = Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>("Assets/2.Model/Prefabs/Player_Character/Player_Character.prefab"));
            try
            {
                var weapons = player.GetComponentInChildren<PlayerWeapons>();
                typeof(PlayerWeapons).GetMethod("Awake", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(weapons, null);
                var parts = player.GetComponentsInChildren<Transform>(true);
                Transform knife = parts.First(t => t.name == "Knife_Visual"), rifle = parts.First(t => t.name == "Rifle_Visual");
                Transform sheath = knife.parent, back = rifle.parent;
                var stowed = knife.localPosition;

                weapons.Equip(PlayerWeapons.Kind.Blade, 0f);
                Assert.AreEqual("mixamorig:RightHand", knife.parent.name);

                weapons.Equip(PlayerWeapons.Kind.Rifle, 0.15f);
                Assert.AreSame(sheath, knife.parent);
                Assert.AreEqual("mixamorig:RightUpLeg", sheath.parent.name);
                Assert.Greater(weapons.transform.InverseTransformPoint(sheath.position).x, 0f, "칼집은 오른쪽");
                Assert.AreSame(back, rifle.parent, "손이 닿기 전에는 총이 등에 있음");

                Assert.IsTrue(weapons.TryGetMuzzle(out var muzzle), "교체 중에 쏘면 총을 서둘러 올림");
                Assert.AreEqual("mixamorig:Spine2", rifle.parent.name);
                Assert.Less((knife.localPosition - stowed).magnitude, 1e-5f, "칼이 칼집 자리로 돌아감");
                typeof(PlayerWeapons).GetMethod("FinishGlide", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(weapons, null);
                Assert.IsTrue(weapons.TryGetMuzzle(out var raised));
                Assert.Less((raised - muzzle).magnitude, 1e-3f, "올리는 중에 쏴도 총구 화염은 다 올린 총구 자리");
            }
            finally
            {
                Object.DestroyImmediate(player);
            }
        }

        // 교체 번짐: 지나온 자리만 잠깐 남고, 멈추면 사라짐. 달리기만으로는 번지지 않음
        [Test]
        public void WeaponTrail_KeepsRecentPath_InCharacterSpace_ThenFades()
        {
            var root = new GameObject("Root").transform;
            var item = GameObject.CreatePrimitive(PrimitiveType.Cube).transform;
            try
            {
                item.SetParent(root, false);
                var trail = new N3.Client.View.WeaponTrail();
                trail.Step(item, root, 1f);
                root.position = Vector3.forward * 5f; // 캐릭터가 달린 거리는 빼고
                item.localPosition = Vector3.right;
                trail.Step(item, root, 1.02f);
                Assert.IsTrue(trail.Find(1.01f, out var middle, out _));
                Assert.Less((middle - Vector3.right * 0.5f).magnitude, 1e-4f, "무기가 움직인 만큼만");
                trail.Step(null, root, 1.05f);
                Assert.IsTrue(trail.Find(1.01f, out _, out _), "멈춘 직후에는 남아 있음");
                trail.Step(null, root, 1.2f);
                Assert.IsFalse(trail.Find(1.01f, out _, out _), "곧 사라짐");
            }
            finally
            {
                Object.DestroyImmediate(root.gameObject);
            }
        }

        // 무기를 든 채 움직이거나 멈추거나 바꿀 때 하반신 레이어가 빈손 서기(05_Idle)를 거치지 않아야 함
        [Test]
        public void ArmedPlayer_NeverPassesThroughTheStandingPose()
        {
            var controller = AssetDatabase.LoadAssetAtPath<AnimatorController>("Assets/5.Animation/Player_Animation/Player.controller");
            var machine = controller.layers[0].stateMachine;
            Assert.IsEmpty(machine.anyStateTransitions, "하반신 레이어에 AnyState 전환");
            foreach (var child in machine.states)
                foreach (var transition in child.state.transitions.Where(t => t.destinationState.name == "05_Idle"))
                    Assert.IsTrue(transition.conditions.Any(c => c.parameter == "Weapon" && c.mode == AnimatorConditionMode.Equals && c.threshold == 0f),
                        child.state.name + " → 05_Idle 은 빈손일 때만");
            Assert.IsFalse(machine.states.Any(s => s.state.name.StartsWith("08_")), "꺼내기·넣기는 상체 레이어에서만");
        }
    }
}
