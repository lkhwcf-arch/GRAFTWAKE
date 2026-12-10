using System;
using System.Linq;
using System.Threading.Tasks;
using N3.Client.Auth;
using N3.Client.Flow;
using N3.Protocol.V1;
using UnityEngine;
using UnityEngine.UI;
using static N3.Client.UI.Panels;

namespace N3.Client.Lobby
{
    /// <summary>
    /// 방 프리팹 (Assets/2.Model/Prefabs/UI/RoomPanel.prefab). 1초마다 /rooms/mine으로 방 상태를 갱신합니다.
    /// - 입장 유저: [준비]/[준비 취소]
    /// - 방장: [시작] (서버가 알려 주는 can_start일 때만 누를 수 있음)
    /// 방이 STARTED가 되면 (방장은 시작 응답, 입장 유저는 갱신으로 확인) 둘 다 전투 씬으로 이동해 전투 서버에 접속합니다.
    /// </summary>
    public sealed class RoomPanel : MonoBehaviour
    {
        const float RefreshSeconds = 1f;

        // 프리팹 안 오브젝트는 이름으로 찾습니다 (Awake). 이름 규칙: Assets/2.Model/Prefabs/UI/README.md
        Text roomTitle, members, message; // roomTitle: "번호. 제목"
        Button ready, start, leave;

        Room _room;
        bool _refreshing;
        bool _busy;
        bool _entering;

        bool IsHost => _room != null && _room.HostId == PlayerSession.PlayerId;
        bool IsReady => _room != null && _room.Members.Any(m => m.PlayerId == PlayerSession.PlayerId && m.Ready);

        void Awake()
        {
            roomTitle = Child<Text>(this, "RoomTitle");
            members = Child<Text>(this, "Members");
            ready = Child<Button>(this, "ReadyButton");
            start = Child<Button>(this, "StartButton");
            leave = Child<Button>(this, "LeaveButton");
            message = Child<Text>(this, "Message");

            ready.onClick.AddListener(() => Request(() => RoomApi.SetReady(!IsReady)));
            start.onClick.AddListener(() => Request(RoomApi.Start));
            leave.onClick.AddListener(Leave);
            ApplyTexts();
        }

        void OnEnable()
        {
            message.text = "";
            _entering = false;
            InvokeRepeating(nameof(Refresh), RefreshSeconds, RefreshSeconds);
        }

        void OnDisable() => CancelInvoke(nameof(Refresh));

        internal void ApplyTexts()
        {
            SetLabel(start, RoomText.Start);
            SetLabel(leave, RoomText.Leave);
            SetLabel(ready, RoomText.Ready);
        }

        /// <summary>서버에서 받은 방 상태를 화면에 반영합니다. STARTED면 전투로 들어갑니다.</summary>
        public void Apply(Room room)
        {
            _room = room;
            if (room.State == RoomState.Started)
            {
                EnterBattle();
                return;
            }
            roomTitle.text = RoomText.RoomHeader(room.RoomNo, RoomText.Title(room.Title, room.HostId));
            members.text = string.Join("\n", room.Members.Select(m =>
                m.PlayerId == room.HostId ? RoomText.Host(m.PlayerId) : RoomText.Member(m.PlayerId, m.Ready)));
            ready.gameObject.SetActive(!IsHost);
            start.gameObject.SetActive(IsHost);
            SetLabel(ready, IsReady ? RoomText.Unready : RoomText.Ready);
            UpdateButtons();
        }

        async void Refresh()
        {
            if (_refreshing || _busy || _entering) return;
            _refreshing = true;
            var result = await RoomApi.Mine();
            _refreshing = false;
            if (this == null || !isActiveAndEnabled || _entering) return;
            if (result.Ok) Apply(result.Value);
            else if (result.Status == 404) BackToLobby(result.Error); // 방장이 나가 방이 사라짐 등
            else message.text = result.Error;
        }

        async void Request(Func<Task<RoomResult<Room>>> send)
        {
            if (_busy) return; // 요청 중에는 다시 보내지 않음
            _busy = true;
            UpdateButtons();
            var result = await send();
            _busy = false;
            if (this == null) return;
            if (result.Ok) Apply(result.Value);
            else message.text = result.Error;
            UpdateButtons();
        }

        async void Leave()
        {
            if (_busy) return;
            _busy = true;
            var result = await RoomApi.Leave();
            _busy = false;
            if (this == null) return;
            if (result.Ok || result.Status == 404) BackToLobby(null);
            else message.text = result.Error;
        }

        void BackToLobby(string notice)
        {
            var lobby = Show<LobbyPanel>(this);
            if (lobby != null && notice != null) lobby.Notify(notice);
        }

        void UpdateButtons()
        {
            ready.interactable = !_busy && !_entering;
            leave.interactable = !_busy && !_entering;
            start.interactable = !_busy && !_entering && _room != null && _room.CanStart;
        }

        void EnterBattle()
        {
            if (_entering) return;
            _entering = true;
            UpdateButtons();
            message.text = RoomText.EnteringBattle;
            SceneFlow.EnterBattle(_room.RoomId);
        }
    }
}
