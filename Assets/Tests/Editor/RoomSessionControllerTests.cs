using System;
using System.IO;
using System.Reflection;
using System.Threading.Tasks;
using N3.Client.Lobby;
using N3.Protocol.V1;
using NUnit.Framework;

namespace N3.Client.Tests
{
    public sealed class RoomSessionControllerTests
    {
        sealed class Gateway : IRoomGateway
        {
            public Func<Task<RoomResult<Room>>> Poll;
            public Func<bool, Task<RoomResult<Room>>> Ready;
            public Func<Task<RoomResult<Room>>> StartRequest = () => Task.FromResult(Ok(Room()));
            public Func<Task<RoomResult<bool>>> LeaveRequest;
            public int Polls, Commands, Leaves;
            public Task<RoomResult<Room>> Mine() { ++Polls; return Poll(); }
            public Task<RoomResult<Room>> SetReady(bool value) { ++Commands; return Ready(value); }
            public Task<RoomResult<Room>> Start() => StartRequest();
            public Task<RoomResult<bool>> Leave() { ++Leaves; return LeaveRequest(); }
        }

        static Room Room(bool ready = false, string id = "old")
        {
            var room = new Room { RoomId = id, HostId = "host" };
            room.Members.Add(new RoomMember { PlayerId = "host" });
            room.Members.Add(new RoomMember { PlayerId = "guest", Ready = ready });
            return room;
        }
        static RoomResult<T> Ok<T>(T value) => new RoomResult<T>(value, null, 200);
        static RoomResult<Room> Http(int status)
            => new RoomResult<Room>(null, new RoomApiError("mine", status, false), status);
        static RoomSessionController Session(Gateway gateway)
        {
            var session = new RoomSessionController("guest", gateway);
            session.StartSession();
            session.Accept(Room());
            return session;
        }

        [Test]
        public async Task ApiBoundaryConvertsBodyReadException()
        {
            var method = typeof(RoomApi).GetMethod("Call", BindingFlags.NonPublic | BindingFlags.Static)
                .MakeGenericMethod(typeof(Room));
            Func<Task<Room>> send = () => throw new IOException("body read");
            var result = await (Task<RoomResult<Room>>)method.Invoke(null, new object[] { "mine", send });
            Assert.IsFalse(result.Ok);
            Assert.AreEqual(RoomApiErrorKind.Connection, result.Error.Kind);
        }

        [Test]
        public void ApiErrorsDistinguishMalformedDataAndConfiguration()
        {
            var malformed = Assert.Throws<Google.Protobuf.InvalidProtocolBufferException>(
                () => N3.Protocol.V1.Room.Parser.ParseFrom(new byte[] { 10, 255 }));
            Assert.AreEqual(RoomApiErrorKind.InvalidResponse,
                RoomApiError.FromException("mine", malformed).Kind);
            Assert.AreEqual(RoomApiErrorKind.Unexpected,
                RoomApiError.FromException("mine", new UriFormatException("bad")).Kind);
            Assert.AreEqual(RoomApiErrorKind.Connection,
                RoomApiError.FromException("mine", new TaskCanceledException()).Kind);
        }

        [Test]
        public async Task ThrowingCommandsReleaseBusyAndAllowRetry()
        {
            var gateway = new Gateway { Ready = _ => throw new InvalidOperationException("gateway") };
            using (var session = Session(gateway))
            {
                var errors = 0;
                session.Error += _ => ++errors;
                await session.SetReadyAsync();
                Assert.IsFalse(session.Busy);
                gateway.Ready = _ => Task.FromResult(Ok(Room(true)));
                await session.SetReadyAsync();
                Assert.IsTrue(session.Current.IsLocalReady);
                Assert.AreEqual(1, errors);
            }
        }

        [Test]
        public void ThrowingPollReleasesFlagAndCanPollAgain()
        {
            var gateway = new Gateway { Poll = () => throw new IOException("poll") };
            using (var session = Session(gateway))
            {
                var errors = 0;
                session.Error += _ => ++errors;
                session.Tick(1);
                gateway.Poll = () => Task.FromResult(Ok(Room(true)));
                session.Tick(1);
                Assert.AreEqual(1, errors);
                Assert.AreEqual(2, gateway.Polls);
                Assert.IsTrue(session.Current.IsLocalReady);
            }
        }

        [Test]
        public async Task OlderPollCannotOverwriteReadyCommand()
        {
            var poll = new TaskCompletionSource<RoomResult<Room>>();
            var gateway = new Gateway { Poll = () => poll.Task, Ready = _ => Task.FromResult(Ok(Room(true))) };
            using (var session = Session(gateway))
            {
                session.Tick(1);
                await session.SetReadyAsync();
                Assert.AreEqual(1, gateway.Commands); // 폴링 중에도 명령 클릭을 무시하지 않습니다.
                poll.SetResult(Ok(Room(false)));
                await Task.Yield();
                Assert.IsTrue(session.Current.IsLocalReady);
            }
        }

        [Test]
        public async Task LeaveIsAllowedDuringPollAndInvalidatesItsResponse()
        {
            var poll = new TaskCompletionSource<RoomResult<Room>>();
            var gateway = new Gateway { Poll = () => poll.Task, LeaveRequest = () => Task.FromResult(Ok(true)) };
            using (var session = Session(gateway))
            {
                var left = 0;
                session.Left += _ => ++left;
                session.Tick(1);
                await session.LeaveAsync();
                poll.SetResult(Ok(Room()));
                await Task.Yield();
                Assert.AreEqual(1, gateway.Leaves);
                Assert.AreEqual(1, left);
                Assert.IsFalse(session.Active);
            }
        }

        [Test]
        public async Task ReusedSessionDiscardsOldPoll()
        {
            var poll = new TaskCompletionSource<RoomResult<Room>>();
            var gateway = new Gateway { Poll = () => poll.Task };
            using (var session = Session(gateway))
            {
                session.Tick(1);
                session.StopSession();
                Assert.IsNull(session.Current);
                session.StartSession();
                Assert.IsNull(session.Current);
                session.Accept(Room(id: "new"));
                var changes = 0;
                session.StateChanged += _ => ++changes;
                poll.SetResult(Ok(Room(id: "old")));
                await Task.Yield();
                Assert.AreEqual("new", session.Current.RoomId);
                Assert.AreEqual(0, changes);
            }
        }

        [Test]
        public async Task OldCommandFinallyCannotReleaseNewSessionsBusyFlag()
        {
            var oldRequest = new TaskCompletionSource<RoomResult<Room>>();
            var newRequest = new TaskCompletionSource<RoomResult<Room>>();
            var gateway = new Gateway { Ready = _ => oldRequest.Task };
            using (var session = Session(gateway))
            {
                var oldTask = session.SetReadyAsync();
                session.StopSession();
                session.StartSession();
                session.Accept(Room(id: "new"));
                gateway.Ready = _ => newRequest.Task;
                var newTask = session.SetReadyAsync();
                oldRequest.SetResult(Ok(Room()));
                await oldTask;
                Assert.IsTrue(session.Busy);
                newRequest.SetResult(Ok(Room(true, "new")));
                await newTask;
                Assert.IsFalse(session.Busy);
                Assert.AreEqual("new", session.Current.RoomId);
            }
        }

        [Test]
        public async Task DisabledSessionsDoNotEmitLateLeave()
        {
            var reply = new TaskCompletionSource<RoomResult<bool>>();
            var gateway = new Gateway { LeaveRequest = () => reply.Task };
            using (var session = Session(gateway))
            {
                var left = 0;
                session.Left += _ => ++left;
                var task = session.LeaveAsync();
                session.StopSession();
                session.StartSession();
                session.Accept(Room(id: "new"));
                reply.SetResult(Ok(true));
                await task;
                Assert.AreEqual(0, left);
                Assert.AreEqual("new", session.Current.RoomId);
            }
        }

        [Test]
        public void UnauthorizedStopsPolling()
        {
            var gateway = new Gateway { Poll = () => Task.FromResult(Http(401)) };
            using (var session = Session(gateway))
            {
                session.Tick(1);
                session.Tick(30);
                Assert.IsFalse(session.Active);
                Assert.AreEqual(1, gateway.Polls);
            }
        }

        [Test]
        public void ThrottleWaitsThreeSecondsAndSuccessRestoresOneSecond()
        {
            var gateway = new Gateway { Poll = () => Task.FromResult(Http(429)) };
            using (var session = Session(gateway))
            {
                session.Tick(1);
                session.Tick(2);
                Assert.AreEqual(1, gateway.Polls);
                gateway.Poll = () => Task.FromResult(Ok(Room()));
                session.Tick(1);
                Assert.AreEqual(2, gateway.Polls);
                session.Tick(1);
                Assert.AreEqual(3, gateway.Polls);
            }
        }

        [Test]
        public async Task MissingRoomHasReasonButExplicitLeaveDoesNot()
        {
            var gateway = new Gateway { Poll = () => Task.FromResult(Http(404)) };
            using (var session = Session(gateway))
            {
                RoomApiError reason = null;
                session.Left += value => reason = value;
                session.Tick(1);
                Assert.AreEqual(404, reason.StatusCode);
                session.StartSession();
                gateway.LeaveRequest = () => Task.FromResult(Ok(true));
                await session.LeaveAsync();
                Assert.IsNull(reason);
            }
        }

        [Test]
        public void StartedEmitsOnlyTransitionAndStopsPolling()
        {
            var gateway = new Gateway();
            using (var session = Session(gateway))
            {
                var changed = 0;
                var started = 0;
                session.StateChanged += _ => ++changed;
                session.Started += _ => ++started;
                var room = Room();
                room.State = RoomState.Started;
                session.Accept(room);
                session.Tick(30);
                Assert.AreEqual(0, changed);
                Assert.AreEqual(1, started);
                Assert.AreEqual(0, gateway.Polls);
            }
        }

        [Test]
        public async Task BusyChangeBracketsCommandAndThrownLeave()
        {
            var reply = new TaskCompletionSource<RoomResult<Room>>();
            var gateway = new Gateway { Ready = _ => reply.Task, LeaveRequest = () => throw new IOException("leave") };
            using (var session = Session(gateway))
            {
                var changes = new System.Collections.Generic.List<bool>();
                session.BusyChanged += changes.Add;
                var task = session.SetReadyAsync();
                CollectionAssert.AreEqual(new[] { true }, changes);
                reply.SetResult(Ok(Room(true)));
                await task;
                await session.LeaveAsync();
                CollectionAssert.AreEqual(new[] { true, false, true, false }, changes);
                Assert.IsTrue(session.Active);
            }
        }
    }
}
