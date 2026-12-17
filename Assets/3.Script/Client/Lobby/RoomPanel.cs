using N3.Client.Auth;
using N3.Client.Flow;
using N3.Client.Lan;
using N3.Protocol.V1;
using UnityEngine;
using static N3.Client.UI.Panels;

namespace N3.Client.Lobby
{
    /// <summary>방 화면의 조립 지점. 서버 세션과 Unity 오브젝트 표현은 별도 클래스가 담당합니다.</summary>
    public sealed class RoomPanel : MonoBehaviour
    {
        RoomPanelView _view;
        RoomSessionController _session;
        bool _entering;
        bool _showingError;

        void OnLeft(RoomApiError reason)
        {
            if (this == null || !isActiveAndEnabled) return;
            BackToLobby(reason == null ? null : RoomText.Error(reason));
        }

        void Awake()
        {
            _view = new RoomPanelView(this);
            _session = new RoomSessionController(PlayerSession.PlayerId, LanRooms.Enabled ? new LanRooms() : null);
            _view.ReadyClicked += OnReadyClicked;
            _view.StartClicked += OnStartClicked;
            _view.LeaveClicked += OnLeaveClicked;
            _session.StateChanged += OnStateChanged;
            _session.BusyChanged += OnBusyChanged;
            _session.Error += OnError;
            _session.Started += OnStarted;
            _session.Left += OnLeft;
        }

        void OnEnable()
        {
            _entering = false;
            _showingError = false;
            _view.SetMessage("");
            _session.StartSession();
        }

        void Update() => _session.Tick(Time.unscaledDeltaTime);

        void OnDisable() => _session.StopSession();

        void OnDestroy()
        {
            if (_session == null) return;
            _view.ReadyClicked -= OnReadyClicked;
            _view.StartClicked -= OnStartClicked;
            _view.LeaveClicked -= OnLeaveClicked;
            _session.StateChanged -= OnStateChanged;
            _session.BusyChanged -= OnBusyChanged;
            _session.Error -= OnError;
            _session.Started -= OnStarted;
            _session.Left -= OnLeft;
            _view.Dispose();
            _session.Dispose();
        }

        public void Apply(Room room) => _session.Accept(room);

        async void OnReadyClicked() => await _session.SetReadyAsync();
        async void OnStartClicked() => await _session.StartMissionAsync();
        async void OnLeaveClicked() => await _session.LeaveAsync();

        void OnStateChanged(RoomSnapshot state)
        {
            if (this == null || !isActiveAndEnabled) return;
            if (state != null && _showingError && !_entering)
            {
                _view.SetMessage("");
                _showingError = false;
            }
            _view.Render(state, _session.Busy, _entering);
        }

        void OnBusyChanged(bool busy)
        {
            if (this == null || !isActiveAndEnabled) return;
            _view.SetInteractionState(_session.Current, busy || !_session.Active, _entering);
        }

        void OnError(RoomApiError error)
        {
            if (this == null || !isActiveAndEnabled || _entering) return;
            _showingError = true;
            _view.SetMessage(RoomText.Error(error));
            _view.SetInteractionState(_session.Current, _session.Busy || !_session.Active, _entering);
        }

        void OnStarted(string roomId)
        {
            if (this == null || !isActiveAndEnabled || _entering) return;
            _entering = true;
            _showingError = false;
            _view.SetMessage(RoomText.EnteringBattle);
            _view.SetInteractionState(_session.Current, _session.Busy, _entering);
            if (!LanRooms.Enabled) SceneFlow.EnterBattle(roomId); // LAN 방은 LanSession 이 전투 씬을 불러옴
        }

        void BackToLobby(string notice)
        {
            var lobby = Show<LobbyPanel>(this);
            if (lobby != null && notice != null) lobby.Notify(notice);
        }

    }
}
