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
    /// 로비 프리팹 (Assets/2.Model/Prefabs/UI/LobbyPanel.prefab). 열린 방 목록(2초마다 갱신)과 [방 만들기].
    /// 방을 고르거나 만들면 이 패널을 끄고 RoomPanel을 켭니다.
    /// </summary>
    public sealed class LobbyPanel : MonoBehaviour
    {
        const float RefreshSeconds = 2f;

        [SerializeField] RectTransform roomList;
        [SerializeField] Button roomItem; // 목록 한 줄의 원본 (꺼 둠)
        [SerializeField] Text empty;
        [SerializeField] Button create;
        [SerializeField] Text message;

        readonly List<Button> _items = new List<Button>();
        bool _refreshing;
        bool _busy;

        void Awake()
        {
            UiTheme.Apply(transform);
            create.onClick.AddListener(() => Request(RoomApi.Create));
            ApplyTexts();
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

            foreach (var item in _items) Destroy(item.gameObject);
            _items.Clear();
            foreach (var room in result.Value.Rooms)
            {
                var item = Instantiate(roomItem, roomList);
                item.gameObject.SetActive(true);
                SetLabel(item, RoomText.Item(room.HostId, room.Members.Count));
                var roomId = room.RoomId;
                item.onClick.AddListener(() => Request(() => RoomApi.Join(roomId)));
                _items.Add(item);
            }
            empty.gameObject.SetActive(_items.Count == 0);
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
            var panel = Show<RoomPanel>(this);
            if (panel != null) panel.Apply(result.Value);
        }
    }
}
