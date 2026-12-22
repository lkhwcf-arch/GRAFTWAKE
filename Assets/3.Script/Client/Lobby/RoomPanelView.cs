using System;
using System.Linq;
using UnityEngine;
using UnityEngine.UI;
using static N3.Client.UI.Panels;

namespace N3.Client.Lobby
{
    /// <summary>RoomPanel의 Unity 오브젝트·문구·표시 상태만 담당합니다. 서버 세션은 RoomSessionController, 둘을 잇는 것은 RoomPanel. 이름 규칙: Docs/README.md</summary>
    public sealed class RoomPanelView : IDisposable
    {
        readonly Component _root;
        Text roomTitle, members, message;
        Button ready, start, leave;
        Image soldierA, soldierB;
        Transform host, mate, mateReadyLabel, mateWaitingLabel;
        Text hostDesig, mateDesig;

        public event Action ReadyClicked;
        public event Action StartClicked;
        public event Action LeaveClicked;

        public RoomPanelView(Component root)
        {
            _root = root;
            roomTitle = Child<Text>(_root, "RoomTitle");
            members = Child<Text>(_root, "Members");
            ready = Child<Button>(_root, "ReadyButton");
            start = Child<Button>(_root, "StartButton");
            leave = Child<Button>(_root, "LeaveButton");
            message = Child<Text>(_root, "Message");
            soldierA = Child<Image>(_root, "SoldierA");
            soldierB = Child<Image>(_root, "SoldierB");
            host = Child<Transform>(_root, "Host");
            mate = Child<Transform>(_root, "Mate");
            hostDesig = Child<Text>(_root, "HostDesig");
            mateDesig = Child<Text>(_root, "MateDesig");
            mateReadyLabel = Child<Transform>(_root, "ReadyLabel");
            mateWaitingLabel = Child<Transform>(_root, "WaitingLabel");

            ready.onClick.AddListener(OnReadyClicked);
            start.onClick.AddListener(OnStartClicked);
            leave.onClick.AddListener(OnLeaveClicked);
            ApplyTexts();
        }

        void OnReadyClicked() => ReadyClicked?.Invoke();
        void OnStartClicked() => StartClicked?.Invoke();
        void OnLeaveClicked() => LeaveClicked?.Invoke();

        public void Dispose()
        {
            if (ready != null) ready.onClick.RemoveListener(OnReadyClicked);
            if (start != null) start.onClick.RemoveListener(OnStartClicked);
            if (leave != null) leave.onClick.RemoveListener(OnLeaveClicked);
            ReadyClicked = null;
            StartClicked = null;
            LeaveClicked = null;
        }

        public void Render(RoomSnapshot state, bool busy, bool entering)
        {
            if (state == null)
            {
                roomTitle.text = "";
                members.text = "";
                hostDesig.text = "";
                mateDesig.text = "";
                soldierA.gameObject.SetActive(true);
                host.gameObject.SetActive(true);
                soldierB.gameObject.SetActive(false);
                mate.gameObject.SetActive(false);
                mateReadyLabel.gameObject.SetActive(false);
                mateWaitingLabel.gameObject.SetActive(false);
                ready.gameObject.SetActive(false);
                start.gameObject.SetActive(false);
                SetInteractionState(null, busy, entering);
                return;
            }
            roomTitle.text = RoomText.RoomHeader(state.RoomNo, RoomText.Title(state.Title, state.HostId));
            members.text = string.Join("\n", new[] { state.Host, state.Mate }
                .Where(m => m != null)
                .Select(m => m == state.Host ? RoomText.Host(m.PlayerId) : RoomText.Member(m.PlayerId, m.Ready)));

            soldierA.gameObject.SetActive(true);
            soldierB.gameObject.SetActive(state.HasMate);
            host.gameObject.SetActive(true);
            mate.gameObject.SetActive(state.HasMate);
            hostDesig.text = state.HostId;
            mateDesig.text = state.Mate?.PlayerId ?? "";
            mateReadyLabel.gameObject.SetActive(state.HasMate && state.Mate.Ready);
            mateWaitingLabel.gameObject.SetActive(state.HasMate && !state.Mate.Ready);
            ready.gameObject.SetActive(!state.IsLocalHost);
            start.gameObject.SetActive(state.IsLocalHost);
            SetLabel(ready, state.IsLocalReady ? RoomText.Unready : RoomText.Ready);
            SetInteractionState(state, busy, entering);
        }

        public void SetInteractionState(RoomSnapshot state, bool busy, bool entering)
        {
            ready.interactable = !busy && !entering && state != null;
            leave.interactable = !busy && !entering;
            start.interactable = !busy && !entering && state != null && state.CanStart;
        }

        public void SetMessage(string value) => message.text = value ?? "";

        public void ApplyTexts()
        {
            SetLabel(start, RoomText.Start);
            SetLabel(leave, RoomText.Leave);
            SetLabel(ready, RoomText.Ready);
        }
    }
}
