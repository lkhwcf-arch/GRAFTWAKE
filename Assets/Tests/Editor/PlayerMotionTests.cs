using System.Linq;
using N3.Client.Battle;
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
