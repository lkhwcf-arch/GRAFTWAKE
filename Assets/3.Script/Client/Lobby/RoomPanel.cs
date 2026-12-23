using N3.Client.Auth;
using N3.Client.Flow;
using N3.Client.Lan;
using N3.Protocol.V1;
using N3.Client.UI;
using UnityEngine;

namespace N3.Client.Lobby
{
    /// <summary>
    /// 방 화면 (Assets/2.Model/Prefabs/UI/RoomPanel.prefab, Lobby 씬). 서버 세션(RoomSessionController)과 화면 표시(RoomPanelView)를 잇습니다.
    /// 방이 시작되면 전투로, 방이 사라지거나 나가면 LobbyPanel로 돌아갑니다.
    /// </summary>
    public sealed class RoomPanel : UiPanel
    {
        RoomPanelView _view;
        RoomSessionController _session;
        bool _entering;
        bool _showingError;

        // 세션 알림은 비동기로 늦게 올 수 있어, 화면이 꺼졌거나 지워진 뒤면 무시합니다
        bool Showing => this != null && isActiveAndEnabled;

        void OnLeft(RoomApiError reason)
        {
            if (!Showing) return;
            BackToLobby(reason == null ? null : RoomText.Error(reason));
        }

        protected override void OnPrepare()
        {
            _view = new RoomPanelView(this);
            _session = new RoomSessionController(PlayerSession.PlayerId, LanRooms.Enabled ? new LanRooms() : null);
            Bind(_view.Ready, OnReadyClicked);
            Bind(_view.Start, OnStartClicked);
            Bind(_view.Leave, OnLeaveClicked);
            _session.StateChanged += OnStateChanged;
            _session.BusyChanged += OnBusyChanged;
            _session.Error += OnError;
            _session.Started += OnStarted;
            _session.Left += OnLeft;
        }

        protected override void OnShown()
        {
            _entering = false;
            _showingError = false;
            _view.SetMessage("");
            _session.StartSession();
        }

        void Update() => _session.Tick(Time.unscaledDeltaTime);

        protected override void OnHidden() => _session.StopSession();

        protected override void OnRelease()
        {
            _session.StateChanged -= OnStateChanged;
            _session.BusyChanged -= OnBusyChanged;
            _session.Error -= OnError;
            _session.Started -= OnStarted;
            _session.Left -= OnLeft;
            _session.Dispose();
        }

        public void Apply(Room room) => _session.Accept(room);

        async void OnReadyClicked() => await _session.SetReadyAsync();
        async void OnStartClicked() => await _session.StartMissionAsync();
        async void OnLeaveClicked() => await _session.LeaveAsync();

        void OnStateChanged(RoomSnapshot state)
        {
            if (!Showing) return;
            if (state != null && _showingError && !_entering)
            {
                _view.SetMessage("");
                _showingError = false;
            }
            _view.Render(state, _session.Busy, _entering);
        }

        void OnBusyChanged(bool busy)
        {
            if (!Showing) return;
            _view.SetInteractionState(_session.Current, busy || !_session.Active, _entering);
        }

        void OnError(RoomApiError error)
        {
            if (!Showing || _entering) return;
            _showingError = true;
            _view.SetMessage(RoomText.Error(error));
            _view.SetInteractionState(_session.Current, _session.Busy || !_session.Active, _entering);
        }

        void OnStarted(string roomId)
        {
            if (!Showing || _entering) return;
            _entering = true;
            _showingError = false;
            _view.SetMessage(RoomText.EnteringBattle);
            _view.SetInteractionState(_session.Current, _session.Busy, _entering);
            if (!LanRooms.Enabled) SceneFlow.EnterBattle(roomId); // LAN 방은 LanSession 이 전투 씬을 불러옴
        }

        void BackToLobby(string notice)
        {
            var lobby = Open<LobbyPanel>();
            if (lobby != null && notice != null) lobby.Notify(notice);
        }

    }
}
