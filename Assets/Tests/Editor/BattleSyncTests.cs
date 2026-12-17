using System;
using System.Collections.Generic;
using System.Reflection;
using N3.Client.Battle;
using N3.Protocol.V1;
using NUnit.Framework;

namespace N3.Client.Tests
{
    public sealed class BattleSyncTests
    {
        const float Speed = 6f;

        static BattleSnapshot At(uint tick, double seconds)
        {
            var snapshot = new BattleSnapshot { Tick = tick };
            snapshot.Players.Add(new PlayerState { PlayerId = "p1", Position = new Vec3 { X = (float)(Speed * seconds) } });
            return snapshot;
        }

        // 60fps로 재생하며 3프레임마다 스냅샷 도착 (초당 20회, tick은 30/초라 1~2씩 증가)
        static List<float> Play(uint firstTick, Func<int, bool> lost)
        {
            var playback = new SnapshotPlayback();
            var shown = new List<float>();
            for (int frame = 0; frame < 240; frame++)
            {
                double now = frame / 60d;
                if (frame % 3 == 0 && !lost(frame / 3))
                {
                    uint step = (uint)(frame / 2);
                    playback.Add(At(unchecked(firstTick + step), step / 30d), now);
                }
                if (playback.Step(1 / 60d, out var from, out var to, out var t, out _))
                    shown.Add(UnityEngine.Mathf.Lerp(from.Players[0].Position.X, to.Players[0].Position.X, t));
            }
            return shown;
        }

        static void AssertSmooth(List<float> shown)
        {
            const float perFrame = Speed / 60f;
            for (int i = 60; i < shown.Count; i++)
                Assert.That(shown[i] - shown[i - 1], Is.EqualTo(perFrame).Within(perFrame * 0.1f), "프레임 " + i);
        }

        [Test]
        public void PlaybackMovesAtServerSpeed() => AssertSmooth(Play(0, _ => false));

        [Test]
        public void PlaybackHidesSingleLostSnapshots() => AssertSmooth(Play(0, n => n % 10 == 5));

        [Test]
        public void PlaybackContinuesAcrossTickWrap() => AssertSmooth(Play(uint.MaxValue - 60, _ => false));

        // 프레임이 1초 멈춘 동안 쌓인 스냅샷을 한꺼번에 받거나(clientOnly), 서버 쪽도 함께 멈춘 뒤에도 바로 매끄럽게 이어져야 합니다
        [TestCase(true)]
        [TestCase(false)]
        public void PlaybackRecoversRightAfterHitch(bool clientOnly)
        {
            var playback = new SnapshotPlayback();
            var shown = new List<float>();
            double now = 0;
            int sent = 0;
            for (int frame = 0; frame < 180; frame++)
            {
                double delta = frame == 60 ? 1d : 1 / 60d;
                now += delta;
                if (frame == 60 && !clientOnly) sent = (int)(now * 20);
                for (; sent <= now * 20; sent++)
                {
                    uint step = (uint)(sent * 1.5);
                    playback.Add(At(step, step / 30d), now);
                }
                playback.Step(delta, out var from, out var to, out var t, out _);
                shown.Add(UnityEngine.Mathf.Lerp(from.Players[0].Position.X, to.Players[0].Position.X, t));
            }
            const float perFrame = Speed / 60f;
            for (int i = 75; i < shown.Count; i++) // 멈춘 뒤 0.25초부터
                Assert.That(shown[i] - shown[i - 1], Is.EqualTo(perFrame).Within(perFrame * 0.1f), "프레임 " + i);
        }

        [Test]
        public void PlaybackStopsAtLastSnapshotAndClears()
        {
            var playback = new SnapshotPlayback();
            playback.Add(At(0, 0), 0);
            playback.Add(At(2, 2 / 30d), 0.05);
            BattleSnapshot to = null;
            float seconds = 1f;
            for (int i = 0; i < 60; i++) playback.Step(1 / 60d, out _, out to, out _, out seconds);
            Assert.AreEqual(2u, to.Tick);
            Assert.AreEqual(0f, seconds);
            playback.Clear();
            Assert.IsFalse(playback.Step(1 / 60d, out _, out _, out _, out _));
        }

        static object Call(string name, params object[] args)
            => typeof(BattleClient).GetMethod(name, BindingFlags.NonPublic | BindingFlags.Static).Invoke(null, args);
        static void Set(string name, object value)
            => typeof(BattleClient).GetField(name, BindingFlags.NonPublic | BindingFlags.Static).SetValue(null, value);

        // 마지막 성공 뒤 10초 직전까지 유지하고, 성공하면 0부터 다시 셉니다
        static void Session(Action<ClientNetworkManager> test)
        {
            var gameObject = new UnityEngine.GameObject("test manager");
            gameObject.SetActive(false); // NetworkManager.Awake를 실행하지 않음
            try
            {
                var manager = gameObject.AddComponent<ClientNetworkManager>();
                Call("BeginSession", manager, "room", "p1");
                test(manager);
            }
            finally
            {
                Call("ResetStatics");
                UnityEngine.Object.DestroyImmediate(gameObject);
            }
        }

        static void Wait(ClientNetworkManager manager, float seconds)
        {
            for (int i = 0; i < (int)(seconds * 10); i++) Call("Tick", manager, 0.1f);
        }

        static bool Alive(ClientNetworkManager manager) => (bool)Call("IsCurrentSession", manager);

        [TestCase(BattlePhase.Complete)]
        [TestCase(BattlePhase.Failed)]
        public void FinishedSnapshot_WaitsForBattleEndWithoutASyncRetry(BattlePhase phase) => Session(manager =>
        {
            Set("_joined", true);
            Set("_battleActive", true);
            var snapshot = At(3, 0);
            snapshot.Phase = phase;
            Call("HandleSnapshot", manager, Google.Protobuf.MessageExtensions.ToByteArray(snapshot));
            Wait(manager, 5f);
            Assert.IsTrue(Alive(manager));
            Assert.AreEqual(0f, BattleClient.SyncLostSeconds);
        });

        [Test]
        public void SnapshotLossExpiresTenSecondsAfterLastSuccess() => Session(manager =>
        {
            Set("_joined", true);
            Set("_battleActive", true);
            Wait(manager, 60f);
            Assert.IsTrue(Alive(manager), "첫 스냅샷 전: 상대 준비를 기다리는 중");

            Google.Protobuf.IMessage snapshot = At(1, 0);
            Call("HandleSnapshot", manager, Google.Protobuf.MessageExtensions.ToByteArray(snapshot));
            Wait(manager, 9.5f);
            Assert.IsTrue(Alive(manager));
            snapshot = At(2, 0);
            Call("HandleSnapshot", manager, Google.Protobuf.MessageExtensions.ToByteArray(snapshot));
            Assert.AreEqual(0f, BattleClient.SyncLostSeconds);
            Wait(manager, 9.5f);
            Assert.IsTrue(Alive(manager), "성공 뒤 다시 10초");
            Wait(manager, 1f);
            Assert.IsFalse(Alive(manager));
            Assert.IsTrue(BattleClient.ClosedByFailure);
            Assert.AreEqual(0f, BattleClient.SyncLostSeconds, "닫힌 뒤 재시도 창이 남지 않음");
        });

        [Test]
        public void ConnectingExpiresButWaitingForOthersDoesNot() => Session(manager =>
        {
            Set("_joined", true);
            Wait(manager, 60f);
            Assert.IsTrue(Alive(manager), "다른 참가자를 기다리는 중");
            Set("_reconnecting", true);
            Wait(manager, 9.5f);
            Assert.IsTrue(Alive(manager));
            Wait(manager, 1f);
            Assert.IsFalse(Alive(manager));
        });

        [Test]
        public void FrozenTimeCountsAtMostOneSecond() => Session(manager =>
        {
            Call("Tick", manager, 300f);
            Assert.IsTrue(Alive(manager));
            Assert.AreEqual(1f, BattleClient.SyncLostSeconds);
        });
    }
}
