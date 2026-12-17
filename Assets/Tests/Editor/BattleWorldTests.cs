using System.Collections.Generic;
using System.Linq;
using N3.Client.Battle;
using N3.Client.Lan;
using NUnit.Framework;
using UnityEngine;
using PlayerInput = N3.Protocol.V1.PlayerInput;

namespace N3.Client.Tests
{
    /// <summary>서버 전투 화면(BattleWorld)을 끄면 LAN 화면·입력도 멈추고, 서버에는 누름 횟수를 그대로 둔 멈춤 입력을 보내는지 확인합니다.</summary>
    public sealed class BattleWorldTests
    {
        GameObject _holder;

        [TearDown]
        public void TearDown() => Object.DestroyImmediate(_holder);

        [Test]
        public void Disable_StopsTheWorldAndSendsAStopWithTheSameCounts()
        {
            // 에디트 모드에서는 Unity 가 Awake·OnEnable 을 부르지 않으므로 직접 부름
            _holder = new GameObject("BattleWorldTests");
            var world = _holder.AddComponent<BattleWorld>();
            var sent = new List<PlayerInput>();
            world.Output = sent.Add;
            world.Awake();
            world.OnEnable();
            var lan = _holder.GetComponent<LanWorld>();
            Assert.IsTrue(lan.enabled);
            Assert.IsNotNull(lan.Send, "서버 전투에서는 LanWorld 가 BattleWorld 로 보냄");

            lan.Send(new LanInput
            {
                MoveX = 1f, MoveZ = -0.5f, AimYaw = 90f, Fire = true, Interact = true, WeaponSlot = 2,
                FireCount = 3, ReloadCount = 2, DashCount = 1, UltimateCount = 4,
            });
            world.OnDisable();
            Assert.IsFalse(lan.enabled, "꺼진 동안 입력·화면 멈춤");
            Assert.AreEqual(2, sent.Count);
            var stop = sent.Last();
            Assert.AreEqual(0f, stop.MoveX);
            Assert.AreEqual(0f, stop.MoveZ);
            Assert.IsFalse(stop.Fire);
            Assert.IsFalse(stop.Interact);
            Assert.AreEqual(90f, stop.AimYaw);
            Assert.AreEqual((3u, 2u, 1u, 4u), (stop.FireCount, stop.ReloadCount, stop.DashCount, stop.UltimateCount), "횟수가 같아야 서버가 새 누름으로 보지 않음");

            world.OnEnable();
            Assert.IsTrue(lan.enabled, "다시 켜면 이어서");
            world.OnDisable();
        }
    }
}
