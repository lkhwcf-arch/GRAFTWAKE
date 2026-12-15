using System;
using System.Threading.Tasks;
using N3.Protocol.V1;

namespace N3.Client.Lobby
{
    public interface IRoomGateway
    {
        Task<RoomResult<Room>> Mine();
        Task<RoomResult<Room>> SetReady(bool ready);
        Task<RoomResult<Room>> Start();
        Task<RoomResult<bool>> Leave();
    }

    public sealed class RoomApiGateway : IRoomGateway
    {
        public Task<RoomResult<Room>> Mine() => RoomApi.Mine();
        public Task<RoomResult<Room>> SetReady(bool ready) => RoomApi.SetReady(ready);
        public Task<RoomResult<Room>> Start() => RoomApi.Start();
        public Task<RoomResult<bool>> Leave() => RoomApi.Leave();
    }

    /// <summary>메인 서버 방 세션. 모든 호출과 Tick은 소유 스레드에서 순서대로 실행합니다.</summary>
    public sealed class RoomSessionController : IDisposable
    {
        const float RefreshSeconds = 1f;
        const float ThrottledSeconds = 3f;
        readonly IRoomGateway _gateway;
        readonly string _localPlayerId;
        float _refreshTimer;
        float _refreshInterval = RefreshSeconds;
        bool _refreshing, _busy, _active, _disposed;
        long _generation, _requestSequence, _latestCommand;

        public RoomSnapshot Current { get; private set; }
        public bool Busy => _busy;
        public bool Active => _active;
        public event Action<RoomSnapshot> StateChanged;
        public event Action<bool> BusyChanged;
        public event Action<RoomApiError> Error;
        public event Action<string> Started;
        // null: 사용자가 직접 퇴장. 그 외: 서버가 더 이상 방을 찾지 못한 사유.
        public event Action<RoomApiError> Left;

        public RoomSessionController(string localPlayerId, IRoomGateway gateway = null)
        {
            _localPlayerId = localPlayerId ?? "";
            _gateway = gateway ?? new RoomApiGateway();
        }

        public void StartSession()
        {
            if (_disposed) return;
            ResetSession();
            _active = true;
            StateChanged?.Invoke(null);
        }

        public void StopSession()
        {
            ResetSession();
        }

        void ResetSession()
        {
            ++_generation;
            _active = false;
            _refreshing = false;
            Current = null;
            _refreshInterval = RefreshSeconds;
            _refreshTimer = RefreshSeconds;
            SetBusy(false);
        }

        public void Tick(float deltaSeconds)
        {
            if (!_active || _disposed || _refreshing || _busy || deltaSeconds <= 0) return;
            _refreshTimer -= deltaSeconds;
            if (_refreshTimer > 0) return;
            _ = RefreshAsync();
        }

        public Task SetReadyAsync()
        {
            if (!CanRequest || Current == null) return Task.CompletedTask;
            var ready = !Current.IsLocalReady;
            return ExecuteAsync("ready", () => _gateway.SetReady(ready));
        }

        public Task StartMissionAsync()
        {
            if (!CanRequest || Current == null) return Task.CompletedTask;
            return ExecuteAsync("start", _gateway.Start);
        }

        public async Task LeaveAsync()
        {
            if (!CanRequest) return;
            var generation = _generation;
            _latestCommand = ++_requestSequence;
            SetBusy(true);
            RoomResult<bool> result;
            try
            {
                result = await _gateway.Leave();
            }
            catch (Exception e)
            {
                result = Failure<bool>("leave", e);
            }
            finally
            {
                if (generation == _generation) SetBusy(false);
            }
            if (!IsCurrent(generation)) return;
            if (result.Ok || IsHttp(result.Error, 404))
            {
                EndSession();
                Left?.Invoke(null);
            }
            else HandleError(result.Error);
        }

        async Task RefreshAsync()
        {
            var generation = _generation;
            var sequence = ++_requestSequence;
            _refreshing = true;
            RoomResult<Room> result;
            try
            {
                result = await _gateway.Mine();
            }
            catch (Exception e)
            {
                result = Failure<Room>("mine", e);
            }
            finally
            {
                if (generation == _generation)
                {
                    _refreshing = false;
                    _refreshTimer = _refreshInterval;
                }
            }
            // 명령 출발 전에 시작한 폴링은 성공/실패 모두 폐기합니다.
            if (!IsCurrent(generation) || sequence < _latestCommand) return;
            if (result.Ok) Apply(result.Value);
            else HandleError(result.Error);
        }

        async Task ExecuteAsync(string action, Func<Task<RoomResult<Room>>> send)
        {
            var generation = _generation;
            _latestCommand = ++_requestSequence;
            SetBusy(true);
            RoomResult<Room> result;
            try
            {
                result = await send();
            }
            catch (Exception e)
            {
                result = Failure<Room>(action, e);
            }
            finally
            {
                if (generation == _generation) SetBusy(false);
            }
            if (!IsCurrent(generation)) return;
            if (result.Ok) Apply(result.Value);
            else HandleError(result.Error);
        }

        static RoomResult<T> Failure<T>(string action, Exception e)
        {
            var error = RoomApiError.FromException(action, e);
            return new RoomResult<T>(default, error, error.StatusCode);
        }

        void HandleError(RoomApiError error)
        {
            if (IsHttp(error, 404))
            {
                EndSession();
                Left?.Invoke(error);
                return;
            }
            if (IsHttp(error, 401)) EndSession();
            if (IsHttp(error, 429))
            {
                _refreshInterval = ThrottledSeconds;
                _refreshTimer = ThrottledSeconds;
            }
            Error?.Invoke(error);
        }

        static bool IsHttp(RoomApiError error, int status)
            => error != null && error.Kind == RoomApiErrorKind.Http && error.StatusCode == status;

        void Apply(Room room)
        {
            if (room == null)
            {
                HandleError(new RoomApiError("mine", RoomApiErrorKind.InvalidResponse));
                return;
            }
            Current = RoomSnapshot.From(room, _localPlayerId);
            _refreshInterval = RefreshSeconds;
            _refreshTimer = RefreshSeconds;
            if (Current.State == RoomState.Started)
            {
                var roomId = Current.RoomId;
                EndSession();
                Started?.Invoke(roomId);
                return;
            }
            StateChanged?.Invoke(Current);
        }

        public void Accept(Room room)
        {
            if (!_active || _disposed || room == null) return;
            _latestCommand = ++_requestSequence;
            Apply(room);
        }

        void SetBusy(bool value)
        {
            if (_busy == value) return;
            _busy = value;
            BusyChanged?.Invoke(value);
        }

        void EndSession()
        {
            _active = false;
            ++_generation;
            _refreshing = false;
            SetBusy(false);
        }

        bool IsCurrent(long generation) => !_disposed && _active && generation == _generation;
        bool CanRequest => _active && !_busy && !_disposed;

        public void Dispose()
        {
            ResetSession();
            _disposed = true;
            StateChanged = null;
            BusyChanged = null;
            Error = null;
            Started = null;
            Left = null;
        }
    }
}
