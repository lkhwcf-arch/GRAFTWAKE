using UnityEngine;
using UnityEngine.UI;
using static N3.Client.UI.Panels;

namespace N3.Client.Lobby
{
    /// <summary>RoomPanel의 Unity 오브젝트·문구·표시 상태만 담당합니다. 서버 세션은 RoomSessionController, 둘을 잇는 것은 RoomPanel. 이름 규칙: Docs/README.md</summary>
    public sealed class RoomPanelView
    {
        readonly Component _root;
        Text roomTitle, hostMember, mateMember, message; // 참가자 줄: 방장은 왼쪽 병사 아래, 참여자는 오른쪽 병사 아래
        Button ready, start, leave;
        Image soldierA, soldierB;
        Transform host, mate, mateReadyLabel, mateWaitingLabel;
        Text hostDesig, mateDesig;

        // 버튼 연결은 RoomPanel이 Bind로 합니다 (UiPanel이 끊음). 여기서는 보이기·누를 수 있는지·글자만 정합니다
        internal Button Ready => ready;
        internal Button Start => start;
        internal Button Leave => leave;

        public RoomPanelView(Component root)
        {
            _root = root;
            roomTitle = Child<Text>(_root, "RoomTitle");
            hostMember = Child<Text>(_root, "HostMember");
            mateMember = Child<Text>(_root, "MateMember");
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
            ApplyTexts();
        }

        public void Render(RoomSnapshot state, bool busy, bool entering)
        {
            if (state == null)
            {
                roomTitle.text = "";
                hostMember.text = "";
                mateMember.text = "";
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
            hostMember.text = state.Host != null ? RoomText.Host(state.Host.PlayerId) : "";
            mateMember.text = state.Mate != null ? RoomText.Member(state.Mate.PlayerId, state.Mate.Ready) : "";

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
