using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using N3.Client.Flow;
using N3.Protocol.V1;
using UnityEngine;
using UnityEngine.UI;
using N3.Client.UI;
using static N3.Client.UI.Panels;

namespace N3.Client.Lobby
{
    /// <summary>
    /// 로비 프리팹 (Assets/2.Model/Prefabs/UI/LobbyPanel.prefab). 들어갈 수 있는 방을 카드 격자로 보여 주고(2초마다 갱신, 한 쪽에 8개),
    /// [이전]/[다음]으로 쪽을 넘깁니다. 제목을 적고 [방 만들기]를 누르면 방을 만듭니다.
    /// 방을 고르거나 만들면 이 패널을 끄고 RoomPanel을 켭니다.
    /// </summary>
    public sealed class LobbyPanel : MonoBehaviour
    {
        internal const int Columns = 2;
        internal const int Rows = 4;
        internal const int MaxTitleLength = 20; // 서버 MAX_TITLE_LENGTH와 같게
        const int PageSize = Columns * Rows;
        const int RoomSize = 2; // 서버 ROOM_SIZE (2인 전용)
        const float RefreshSeconds = 2f;

        [SerializeField] RectTransform roomList;
        [SerializeField] Button roomItem; // 카드 원본 (꺼 둠). 자식 글자: No, Title, Host, Count, State
        [SerializeField] Text empty;
        [SerializeField] Button prev;
        [SerializeField] Text page;
        [SerializeField] Button next;
        [SerializeField] InputField title;
        [SerializeField] Button create;
        [SerializeField] Text message;

        readonly List<Button> _cards = new List<Button>();
        readonly string[] _cardRoomIds = new string[PageSize]; // 카드 i에 지금 보이는 방
        IList<Room> _rooms = Array.Empty<Room>();
        int _page; // 0부터
        bool _refreshing;
        bool _busy;

        void Awake()
        {
            UiTheme.Apply(transform);
            create.onClick.AddListener(() => Request(() => RoomApi.Create(title.text)));
            prev.onClick.AddListener(() => ShowPage(_page - 1));
            next.onClick.AddListener(() => ShowPage(_page + 1));
            title.characterLimit = MaxTitleLength;
            ApplyTexts();
            ShowPage(0);
        }

        void OnEnable()
        {
            message.text = SceneFlow.TakeNotice() ?? "";
            InvokeRepeating(nameof(Refresh), 0f, RefreshSeconds);
        }

        void OnDisable() => CancelInvoke(nameof(Refresh));

        internal void ApplyTexts()
        {
            SetLabel(create, RoomText.Create);
            SetLabel(prev, RoomText.Prev);
            SetLabel(next, RoomText.Next);
            SetPlaceholder(title, RoomText.TitlePlaceholder);
            empty.text = RoomText.Empty;
        }

        async void Refresh()
        {
            if (_refreshing) return;
            _refreshing = true;
            var result = await RoomApi.List();
            _refreshing = false;
            if (this == null || !isActiveAndEnabled) return;
            if (!result.Ok)
            {
                message.text = result.Error;
                return;
            }
            _rooms = result.Value.Rooms;
            ShowPage(_page); // 방이 줄어 마지막 쪽이 없어졌으면 ShowPage가 앞쪽으로 당김
        }

        /// <summary>page 쪽의 방을 카드에 채웁니다. 카드는 한 번 만들어 계속 다시 씁니다 (갱신 때 깜빡임·선택 풀림 방지).</summary>
        void ShowPage(int target)
        {
            var pages = Math.Max(1, (_rooms.Count + PageSize - 1) / PageSize);
            _page = Mathf.Clamp(target, 0, pages - 1);

            for (var i = 0; i < PageSize; i++)
            {
                var index = _page * PageSize + i;
                if (index >= _rooms.Count)
                {
                    _cardRoomIds[i] = null;
                    if (i < _cards.Count) _cards[i].gameObject.SetActive(false);
                    continue;
                }
                var room = _rooms[index];
                var card = Card(i);
                _cardRoomIds[i] = room.RoomId;
                SetText(card, "No", room.RoomNo.ToString());
                SetText(card, "Title", RoomText.Title(room.Title, room.HostId));
                SetText(card, "Host", RoomText.RoomHost(room.HostId));
                SetText(card, "Count", RoomText.RoomCount(room.Members.Count, RoomSize));
                SetText(card, "State", RoomText.RoomWaiting); // 목록에는 들어갈 수 있는 방(대기 중)만 옴
                card.gameObject.SetActive(true);
            }

            empty.gameObject.SetActive(_rooms.Count == 0);
            page.text = RoomText.Page(_page + 1, pages);
            prev.interactable = _page > 0;
            next.interactable = _page < pages - 1;
        }

        Button Card(int i)
        {
            while (_cards.Count <= i)
            {
                var slot = _cards.Count;
                var card = Instantiate(roomItem, roomList);
                card.onClick.AddListener(() =>
                {
                    var roomId = _cardRoomIds[slot];
                    if (roomId != null) Request(() => RoomApi.Join(roomId));
                });
                _cards.Add(card);
            }
            return _cards[i];
        }

        static void SetText(Component card, string child, string value)
        {
            var node = card.transform.Find(child);
            if (node != null && node.TryGetComponent<Text>(out var text)) text.text = value;
        }

        /// <summary>방에서 돌아왔을 때 사유 표시 (방이 사라짐 등)</summary>
        internal void Notify(string text) => message.text = text;

        async void Request(Func<Task<RoomResult<Room>>> send)
        {
            if (_busy) return; // 요청 중에는 다시 보내지 않음
            _busy = true;
            var result = await send();
            _busy = false;
            if (this == null) return;
            if (!result.Ok)
            {
                message.text = result.Error;
                return;
            }
            title.text = "";
            var panel = Show<RoomPanel>(this);
            if (panel != null) panel.Apply(result.Value);
        }
    }
}
