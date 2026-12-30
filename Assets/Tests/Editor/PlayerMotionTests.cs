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

        // 원본 클립을 앞으로만 재생하고, 판정(0.08~0.18초) 동안 칼이 정면(38프레임)에서 왼쪽 아래(46)로 지나감. 자세 비중은 튀지 않음
        [Test]
        public void BladeSwing_CutsDuringHitWindow_WithoutJumps()
        {
            Assert.LessOrEqual(PlayerWeapons.SwingFrame(PlayerWeapons.SwingHitStart), 38f, "판정 시작: 칼이 아직 정면");
            Assert.GreaterOrEqual(PlayerWeapons.SwingFrame(PlayerWeapons.SwingHitEnd), 46f, "판정 끝: 왼쪽 아래까지 벰");
            Assert.AreEqual(0f, PlayerWeapons.SwingWeight(-1f), "휘두르지 않음");
            Assert.AreEqual(0f, PlayerWeapons.SwingWeight(0f), "Swing 한 프레임: 대기 자세 그대로");
            Assert.AreEqual(1f, PlayerWeapons.SwingWeight(PlayerWeapons.SwingHitStart), "베는 동안 클립 그대로");
            Assert.AreEqual(1f, PlayerWeapons.SwingWeight(PlayerWeapons.SwingHold), 1e-5f, "잔광 끝까지 유지");
            Assert.AreEqual(0f, PlayerWeapons.SwingWeight(PlayerWeapons.SwingSeconds), "끝에 대기 자세");

            const float step = 0.005f;
            float frame = PlayerWeapons.SwingFrame(0f), weight = 0f;
            for (var t = step; t <= PlayerWeapons.SwingSeconds; t += step)
            {
                float nextFrame = PlayerWeapons.SwingFrame(t), nextWeight = PlayerWeapons.SwingWeight(t);
                Assert.GreaterOrEqual(nextFrame, frame - 1e-4f, $"{t:0.000}초: 되감지 않음");
                Assert.Less(Mathf.Abs(nextWeight - weight), 0.4f, $"{t:0.000}초: 자세 비중이 튀지 않음");
                frame = nextFrame;
                weight = nextWeight;
            }
            Assert.LessOrEqual(frame, PlayerWeapons.SwingFrames, "원본 길이 안");
        }

        // GW_SwordSlash 는 상체 회전만 씀: 다리·골반 곡선이 없고, 모든 뼈가 플레이어에 있음 (경로가 틀리면 조용히 안 움직임)
        [Test]
        public void BladeSwing_MovesOnlyTheUpperBody()
        {
            var clip = AssetDatabase.LoadAssetAtPath<AnimationClip>("Assets/5.Animation/Player_Animation/Blade_Swing.anim");
            var weapons = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/2.Model/Prefabs/Player_Character/Player_Character.prefab").GetComponentInChildren<PlayerWeapons>();
            var bindings = AnimationUtility.GetCurveBindings(clip);
            Assert.IsNotEmpty(bindings);
            for (var i = 0; i < bindings.Length; i++)
            {
                StringAssert.Contains("mixamorig:Spine1", bindings[i].path);
                StringAssert.StartsWith("m_LocalRotation", bindings[i].propertyName);
                Assert.IsNotNull(weapons.transform.Find(bindings[i].path), bindings[i].path);
            }
            Assert.AreEqual(PlayerWeapons.SwingFrames + 1, new SerializedObject(weapons).FindProperty("swingChest").arraySize, "프레임마다 상체 방향");

            var controller = AssetDatabase.LoadAssetAtPath<AnimatorController>("Assets/5.Animation/Player_Animation/Player.controller");
            var state = controller.layers.First(l => l.name == "Arms").stateMachine.states.First(s => s.state.name == "Blade_Swing").state;
            Assert.AreSame(clip, state.motion);
            Assert.IsTrue(state.timeParameterActive && state.timeParameter == "SwingTime", "재생 위치는 PlayerWeapons 가 정함");
        }

        // 뛰면서 상체가 흔들려도 총구는 탄이 나가는 선(GunAim)에 그대로
        [TestCase(PlayerWeapons.Kind.Rifle)]
        [TestCase(PlayerWeapons.Kind.Shotgun)]
        public void HeldGun_KeepsTheMuzzleOnTheShotLine_WhileTheBodySways(PlayerWeapons.Kind kind)
        {
            const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
            var player = Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>("Assets/2.Model/Prefabs/Player_Character/Player_Character.prefab"));
            try
            {
                var weapons = player.GetComponentInChildren<PlayerWeapons>();
                typeof(PlayerWeapons).GetMethod("Awake", Private).Invoke(weapons, null);
                weapons.Equip(kind, 0f);
                typeof(PlayerWeapons).GetField("_steady", Private).SetValue(weapons, 1f);
                weapons.transform.rotation = Quaternion.Euler(0f, 130f, 0f);
                var hips = player.GetComponentsInChildren<Transform>(true).First(t => t.name == "mixamorig:Hips");
                var rest = hips.position;
                foreach (var sway in new[] { Vector3.zero, new Vector3(0.12f, -0.05f, 0f), new Vector3(-0.1f, 0.03f, 0.05f) })
                {
                    hips.position = rest + sway;
                    typeof(PlayerWeapons).GetMethod("LateUpdate", Private).Invoke(weapons, null);
                    Assert.IsTrue(weapons.TryGetMuzzle(out var muzzle));
                    var at = Quaternion.Inverse(weapons.transform.rotation) * (muzzle - weapons.transform.position);
                    Assert.AreEqual(N3.Shared.Content.GunAim.Side, at.x, 1e-3f, "좌우 " + sway);
                    Assert.AreEqual(N3.Shared.Content.GunAim.MuzzleHeight, at.y, 1e-3f, "높이 " + sway);
                }
            }
            finally
            {
                Object.DestroyImmediate(player);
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
