using System.Linq;
using N3.Client.Battle;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.Animations;

namespace N3.Client.Tests
{
    /// <summary>쓰러짐(10_Down)·사망(10_Death) 판정: 서버가 실패로 확정한 것(소생 시간 초과·광폭화 한계)만 사망.</summary>
    public sealed class CharacterPoseTests
    {
        const string Controller = "Assets/5.Animation/Player_Animation/Player.controller";

        [Test]
        public void PoseOf_OnlyConfirmedDeathIsDeath()
        {
            Assert.AreEqual(CharacterMotion.Pose.Standing, CharacterMotion.PoseOf(false, 0f, true, CharacterMotion.ReviveTimeoutReason), "살아 있는 동료는 실패해도 서 있음");
            Assert.AreEqual(CharacterMotion.Pose.Down, CharacterMotion.PoseOf(true, 5f, false, ""), "소생 대기");
            Assert.AreEqual(CharacterMotion.Pose.Down, CharacterMotion.PoseOf(true, 3f, true, "전원 쓰러짐"), "전원 쓰러짐 실패는 쓰러짐");
            Assert.AreEqual(CharacterMotion.Pose.Down, CharacterMotion.PoseOf(true, 0f, true, null), "1인 HP 0");
            Assert.AreEqual(CharacterMotion.Pose.Down, CharacterMotion.PoseOf(true, 2f, true, CharacterMotion.ReviveTimeoutReason), "시간이 남은 다른 쓰러진 동료");
            Assert.AreEqual(CharacterMotion.Pose.Death, CharacterMotion.PoseOf(true, 0f, true, CharacterMotion.ReviveTimeoutReason));
            Assert.AreEqual(CharacterMotion.Pose.Death, CharacterMotion.PoseOf(true, 0f, true, CharacterMotion.RageDeathReason));
            Assert.AreEqual(CharacterMotion.Pose.Down, CharacterMotion.PoseOf(true, 0f, false, CharacterMotion.ReviveTimeoutReason), "실패 확정 전");
        }

        [Test]
        public void PlayerController_HasDownAndDeathStatesOnBaseLayer()
        {
            var controller = AssetDatabase.LoadAssetAtPath<AnimatorController>(Controller);
            Assert.IsNotNull(controller, Controller);
            var names = controller.layers[0].stateMachine.states.Select(s => s.state.nameHash).ToList();
            Assert.Contains(CharacterMotion.DownState, names);
            Assert.Contains(CharacterMotion.DeathState, names);
        }

        [Test]
        public void HitState_PlaysOnceThenReturnsToEveryWeaponIdle()
        {
            var controller = AssetDatabase.LoadAssetAtPath<AnimatorController>(Controller);
            var hit = controller.layers[0].stateMachine.states.Select(s => s.state).First(s => s.nameHash == CharacterMotion.HitState);
            Assert.IsFalse(((UnityEngine.AnimationClip)hit.motion).isLooping, "한 번 재생");
            var back = hit.transitions.Where(t => t.hasExitTime).Select(t => t.destinationState.name).ToList();
            CollectionAssert.IsSupersetOf(back, new[] { "05_Idle", "Hold_Blade", "Hold_Rifle", "Hold_Shotgun" }, "끝나면 든 무기 대기로");
        }
    }
}
