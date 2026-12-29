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
        public void Validation_RejectsBadSnapshots_WithoutCarryingState()
        {
            BattleSnapshot With(params string[] ids)
            {
                var snapshot = new BattleSnapshot();
                foreach (var id in ids) snapshot.Players.Add(new PlayerState { PlayerId = id, Position = new Vec3() });
                return snapshot;
            }
            var roster = new[] { "p1", "p2" };
            Assert.IsNull(BattleValidation.FindSnapshotError(With("p1", "p2"), roster));
            StringAssert.StartsWith("중복 player_id", BattleValidation.FindSnapshotError(With("p1", "p1"), roster));
            Assert.IsNull(BattleValidation.FindSnapshotError(With("p1"), roster), "이전 검사의 id 가 남지 않음");
            StringAssert.StartsWith("참가자가 아닌", BattleValidation.FindSnapshotError(With("p3"), roster));
            Assert.IsNull(BattleValidation.FindSnapshotError(With("p3"), null), "명단 전: 명단 검사 생략");
            var nan = With("p1");
            nan.Players[0].Position.X = float.NaN;
            StringAssert.StartsWith("유한하지 않은 위치", BattleValidation.FindSnapshotError(nan, roster));
            var missing = new BattleSnapshot();
            missing.Players.Add(new PlayerState { PlayerId = "p1" });
            StringAssert.StartsWith("위치 없음", BattleValidation.FindSnapshotError(missing, roster));
        }

        [Test]
        public void Validation_ReadStart_ChecksMapBytesAndHash()
        {
            string Read(BattleStart start, bool corrupt = false) =>
                BattleValidation.ReadStart(Google.Protobuf.MessageExtensions.ToByteArray(start), corrupt, out _, out _);
            var map = Google.Protobuf.MessageExtensions.ToByteArray(new MapDefinition { MapId = "m" });
            byte[] hash;
            using (var sha = System.Security.Cryptography.SHA256.Create()) hash = sha.ComputeHash(map);
            BattleStart Start(byte[] sha256) => new BattleStart { MapData = Google.Protobuf.ByteString.CopyFrom(map), MapSha256 = Google.Protobuf.ByteString.CopyFrom(sha256) };

            Assert.AreEqual("맵 데이터 없음", Read(new BattleStart()));
            StringAssert.StartsWith("맵 해시 길이", Read(Start(new byte[4])));
            StringAssert.StartsWith("맵 해시 불일치", Read(Start(new byte[32])));
            StringAssert.StartsWith("맵 해시 불일치", Read(Start(hash), true), "스모크 맵 손상");
            var passed = Read(Start(hash));
            Assert.IsFalse(passed != null && passed.StartsWith("맵 해시"), "해시가 맞으면 맵 내용 검사로 넘어감: " + passed);
        }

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

        // 도착 간격이 들쭉날쭉하고(±40ms) 10% 를 잃어도: 되감지 않고, 상대가 멈추면 그 자리에 붙어 다시 떨리지 않음
        [Test]
        public void PlaybackUnderJitterAndLoss_NeverRewinds_AndSettles([Values(1, 2, 3)] int seed)
        {
            const double Stop = 5d; // 5초 동안 달리다 정지
            var random = new Random(seed);
            var playback = new SnapshotPlayback();
            var arriving = new List<(double at, uint tick)>();
            for (int n = 0; n < 160; n++)
                if (random.NextDouble() >= 0.1) arriving.Add((n * 0.05 + 0.04 + random.NextDouble() * 0.08, (uint)(n * 1.5)));
            arriving.Sort((a, b) => a.at.CompareTo(b.at));
            uint newest = 0;
            var last = float.NegativeInfinity;
            var worst = 0f;
            for (int frame = 0; frame < 8 * 60; frame++)
            {
                double now = frame / 60d;
                while (arriving.Count > 0 && arriving[0].at <= now)
                {
                    var tick = arriving[0].tick;
                    arriving.RemoveAt(0);
                    if (newest != 0 && tick <= newest) continue; // 늦게 온 옛 스냅샷은 BattleClient 가 버림
                    newest = tick;
                    playback.Add(At(tick, Math.Min(tick / 30d, Stop)), now);
                }
                if (!playback.Step(1 / 60d, out var from, out var to, out var t, out _)) continue;
                var shown = UnityEngine.Mathf.Lerp(from.Players[0].Position.X, to.Players[0].Position.X, t);
                Assert.That(shown, Is.GreaterThanOrEqualTo(last - 0.0001f), "되감김, 프레임 " + frame);
                if (frame > 60) worst = Math.Max(worst, shown - last);
                last = shown;
                if (now > Stop + 0.6) Assert.AreEqual((float)(Speed * Stop), shown, 0.001f, "멈춘 뒤 수렴, 프레임 " + frame);
            }
            Assert.That(worst, Is.LessThan(Speed * 0.12f), "한 프레임에 크게 튀지 않음");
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

        // 씬 전환: 새 BattleStart 뒤 첫 스냅샷까지는 끊김으로 세지 않고, 늦게 온 이전 씬 스냅샷은 버림
        [Test]
        public void NextStageStart_DropsOldSceneSnapshotsAndWaitsForTheLoad() => Session(manager =>
        {
            void Send(uint tick, uint room)
            {
                var snapshot = At(tick, 0);
                snapshot.Room = room;
                Call("HandleSnapshot", manager, Google.Protobuf.MessageExtensions.ToByteArray(snapshot));
            }
            Set("_joined", true);
            Set("_battleActive", true);
            Send(10, 2);
            Assert.AreEqual(2u, BattleClient.LatestSnapshot.Room);

            var map = Google.Protobuf.MessageExtensions.ToByteArray(new MapDefinition { MapId = "stage_02_01" });
            byte[] hash;
            using (var sha = System.Security.Cryptography.SHA256.Create()) hash = sha.ComputeHash(map);
            var start = new BattleStart { FirstRoom = 3, MapData = Google.Protobuf.ByteString.CopyFrom(map), MapSha256 = Google.Protobuf.ByteString.CopyFrom(hash) };
            start.PlayerIds.Add(new[] { "p1", "p2" });
            Call("HandleBattleStart", manager, Google.Protobuf.MessageExtensions.ToByteArray(start));
            Assert.AreEqual(N3.Shared.Maps.BattleScene.StageTwo, N3.Shared.Maps.BattleScene.For(BattleClient.LatestMap));
            Send(11, 2);
            Assert.IsNull(BattleClient.LatestSnapshot, "이전 씬 상태");
            Wait(manager, 25f);
            Assert.IsTrue(Alive(manager), "씬을 불러오는 중");
            Send(12, 3);
            Assert.AreEqual(3u, BattleClient.LatestSnapshot.Room);
        });

        [Test]
        public void ConnectingExpiresButWaitingForOthersDoesNot() => Session(manager =>
        {
            Set("_joined", true);
            Wait(manager, 60f);
            Assert.IsTrue(Alive(manager), "다른 참가자를 기다리는 중");
            Set("_joined", false);
            Wait(manager, 9.5f);
            Assert.IsTrue(Alive(manager));
            Wait(manager, 1f);
            Assert.IsFalse(Alive(manager));
        });

        [Test]
        public void DisconnectAfterJoiningClosesWithoutReconnecting() => Session(manager =>
        {
            Call("OnDisconnected", manager);
            Assert.IsTrue(Alive(manager), "입장 전: 다시 시도");
            Set("_retryPending", false);
            Set("_joined", true);
            Set("_battleActive", true);
            Call("OnDisconnected", manager);
            Assert.IsFalse(Alive(manager), "입장 뒤: 바로 닫음");
            Assert.IsFalse(BattleClient.IsBattleActive);
            Assert.IsTrue(BattleClient.ClosedByFailure);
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
