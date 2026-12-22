using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using N3.Client.Flow;
using N3.Client.Lan;
using N3.Protocol.V1;
using UnityEngine;
using N3.Client.UI;
using UnityEngine.UI;
using static N3.Client.UI.Panels;

namespace N3.Client.Lobby
{
    /// <summary>
    /// 로비 프리팹 (Assets/2.Model/Prefabs/UI/LobbyPanel.prefab). 들어갈 수 있는 방을 카드 격자로 보여 주고(2초마다 갱신, 한 쪽에 cardsPerPage개),
    /// [이전]/[다음]으로 쪽을 넘깁니다. 제목을 적고 [방 만들기]를 누르면 방을 만듭니다.
    /// 방을 고르거나 만들면 이 패널을 끄고 RoomPanel을 켭니다.
    /// </summary>
    public sealed class LobbyPanel : UiPanel
    {
        const int MaxTitleLength = 20; // 서버 MAX_TITLE_LENGTH와 같게
        const int RoomSize = 2; // 서버 ROOM_SIZE (2인 전용)
        const float RefreshSeconds = 2f;

        [Tooltip("한 쪽에 보이는 카드 수. RoomList 격자의 열 × 행과 맞추세요")]
        [SerializeField, Min(1)] int cardsPerPage = 8;

        // 프리팹 안 오브젝트는 이름으로 찾습니다 (Awake). 이름 규칙: Docs/README.md
        RectTransform roomList;
        Button roomItem; // 카드 원본 (꺼 둠). 자식 글자: No, Title, Host, Count, State
        Text empty, page, message;
        Button prev, next, create;
        InputField title;

        readonly List<Button> _cards = new List<Button>();
        readonly List<UnityEngine.Events.UnityAction> _cardClicks = new List<UnityEngine.Events.UnityAction>(); // 카드 i에 맺은 클릭 (OnDestroy에서 끊음)
        readonly List<string> _cardRoomIds = new List<string>(); // 카드 i에 지금 보이는 방
        IList<Room> _rooms = Array.Empty<Room>();
        int _page; // 0부터
        bool _refreshing;
        bool _busy;

        void Awake()
        {
            roomList = Find<RectTransform>("RoomList");
            roomItem = Find<Button>("RoomItem");
            empty = Find<Text>("Empty");
            prev = Find<Button>("PrevButton");
            page = Find<Text>("Page");
            next = Find<Button>("NextButton");
            title = Find<InputField>("TitleInput");
            create = Find<Button>("CreateButton");
            message = Find<Text>("Message");

            create.onClick.AddListener(OnCreate);
            prev.onClick.AddListener(OnPrev);
            next.onClick.AddListener(OnNext);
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

        // 수명: Awake·Card에서 맺은 버튼 리스너를 모두 끊습니다. 카드 오브젝트는 이 패널의 자식이라 패널과 함께 지워집니다
        void OnDestroy()
        {
            if (create != null) create.onClick.RemoveListener(OnCreate);
            if (prev != null) prev.onClick.RemoveListener(OnPrev);
            if (next != null) next.onClick.RemoveListener(OnNext);
            for (var i = 0; i < _cards.Count; i++)
                if (_cards[i] != null) _cards[i].onClick.RemoveListener(_cardClicks[i]);
            _cards.Clear();
            _cardClicks.Clear();
        }

        void OnCreate() => Request(() => LanRooms.Enabled ? LanRooms.Create(title.text) : RoomApi.Create(title.text));
        void OnPrev() => ShowPage(_page - 1);
        void OnNext() => ShowPage(_page + 1);

        void OnCardClicked(int slot)
        {
            var roomId = _cardRoomIds[slot];
            if (roomId != null) Request(() => LanRooms.Enabled ? LanRooms.Join(roomId) : RoomApi.Join(roomId));
        }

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
            var result = await (LanRooms.Enabled ? LanRooms.List() : RoomApi.List());
            _refreshing = false;
            if (this == null || !isActiveAndEnabled) return;
            if (!result.Ok)
            {
                message.text = RoomText.Error(result.Error);
                return;
            }
            _rooms = result.Value.Rooms;
            ShowPage(_page); // 방이 줄어 마지막 쪽이 없어졌으면 ShowPage가 앞쪽으로 당김
        }

        /// <summary>page 쪽의 방을 카드에 채웁니다. 카드는 한 번 만들어 계속 다시 씁니다 (갱신 때 깜빡임·선택 풀림 방지).</summary>
        void ShowPage(int target)
        {
            var pages = Math.Max(1, (_rooms.Count + cardsPerPage - 1) / cardsPerPage);
            _page = Mathf.Clamp(target, 0, pages - 1);

            for (var i = 0; i < cardsPerPage; i++)
            {
                var index = _page * cardsPerPage + i;
                if (index >= _rooms.Count)
                {
                    if (i >= _cards.Count) continue; // 아직 만든 적 없는 카드
                    _cardRoomIds[i] = null;
                    _cards[i].gameObject.SetActive(false);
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
                UnityEngine.Events.UnityAction click = () => OnCardClicked(slot);
                card.onClick.AddListener(click);
                _cards.Add(card);
                _cardClicks.Add(click);
                _cardRoomIds.Add(null);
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
                message.text = RoomText.Error(result.Error);
                return;
            }
            title.text = "";
            var panel = Open<RoomPanel>();
            if (panel != null) panel.Apply(result.Value);
        }
    }
}
