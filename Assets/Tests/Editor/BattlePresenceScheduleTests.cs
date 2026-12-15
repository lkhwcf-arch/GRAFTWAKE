using N3.Protocol.V1;
using N3.Server;
using NUnit.Framework;

namespace N3.Client.Tests
{
    public sealed class BattlePresenceScheduleTests
    {
        [Test]
        public void FirstReportIsImmediateAndCannotOverlap()
        {
            var schedule = new BattlePresenceSchedule();
            Assert.IsTrue(schedule.TryBegin(0, BattlePresencePhase.Prepared));
            Assert.IsFalse(schedule.TryBegin(5, BattlePresencePhase.Prepared));
            Assert.IsFalse(schedule.TryBegin(5, BattlePresencePhase.Running));
        }

        [Test]
        public void CompletedRequestWaitsTwoSecondsBeforeNextAttempt()
        {
            var schedule = new BattlePresenceSchedule();
            schedule.TryBegin(0, BattlePresencePhase.Prepared);
            schedule.Complete(1);
            Assert.IsFalse(schedule.TryBegin(2.999, BattlePresencePhase.Prepared));
            Assert.IsTrue(schedule.TryBegin(3, BattlePresencePhase.Prepared));
        }

        [Test]
        public void ActualBattleStartDoesNotWaitForPreparedInterval()
        {
            var schedule = new BattlePresenceSchedule();
            schedule.TryBegin(0, BattlePresencePhase.Prepared);
            schedule.Complete(0.1);
            Assert.IsTrue(schedule.TryBegin(0.2, BattlePresencePhase.Running));
        }

        [Test]
        public void PhaseChangeDuringRequestIsSentAfterCompletion()
        {
            var schedule = new BattlePresenceSchedule();
            schedule.TryBegin(0, BattlePresencePhase.Prepared);
            Assert.IsFalse(schedule.TryBegin(0.1, BattlePresencePhase.Running));
            schedule.Complete(0.2);
            Assert.IsTrue(schedule.TryBegin(0.2, BattlePresencePhase.Running));
        }

        [Test]
        public void FinallyCompletionAllowsRetryAfterFailure()
        {
            var schedule = new BattlePresenceSchedule();
            schedule.TryBegin(0, BattlePresencePhase.Running);
            try { throw new System.IO.IOException("테스트용 전송 실패"); }
            catch (System.IO.IOException) { }
            finally { schedule.Complete(1); }
            Assert.IsTrue(schedule.TryBegin(3, BattlePresencePhase.Running));
        }

        [Test]
        public void StopCannotBeUndoneByLateCompletion()
        {
            var schedule = new BattlePresenceSchedule();
            schedule.TryBegin(0, BattlePresencePhase.Prepared);
            schedule.Stop();
            schedule.Complete(1);
            Assert.IsFalse(schedule.TryBegin(100, BattlePresencePhase.Running));
        }

        [Test]
        public void OneRoomsRequestDoesNotBlockAnotherRoom()
        {
            var first = new BattlePresenceSchedule();
            var second = new BattlePresenceSchedule();
            Assert.IsTrue(first.TryBegin(0, BattlePresencePhase.Prepared));
            Assert.IsTrue(second.TryBegin(0, BattlePresencePhase.Prepared));
            first.Stop();
            second.Complete(1);
            Assert.IsTrue(second.TryBegin(3, BattlePresencePhase.Running));
        }
    }
}
