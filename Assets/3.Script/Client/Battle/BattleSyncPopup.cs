using N3.Client.Localization;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.UI;
using UnityEngine.UI;

namespace N3.Client.Battle
{
    /// <summary>
    /// 전투 동기화 실패 팝업. 씬이 바뀌어도 남고, 뒤 화면의 클릭을 막습니다.
    /// - 동기화를 다시 시도하는 중(접속·재접속·스냅샷 끊김 공통, SyncRetrySeconds부터): 남은 시간과 "나가기"(→ 로비). 복구되면 저절로 닫힙니다.
    /// - 전투가 실패로 끝남: SceneFlow가 사유와 함께 ShowFailure를 부르고, "확인"을 누를 때까지 로비 위에 남습니다.
    /// UI 프리팹이 오면 Build만 교체합니다.
    /// </summary>
    public sealed class BattleSyncPopup : MonoBehaviour
    {
        static BattleSyncPopup _instance;

        GameObject _window;
        Text _title, _message, _buttonLabel;
        GameObject _eventSystem; // 전투 씬처럼 EventSystem이 없는 씬에서만 만듦
        string _failure;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Create()
        {
            var gameObject = new GameObject("N3 BattleSyncPopup");
            DontDestroyOnLoad(gameObject);
            _instance = gameObject.AddComponent<BattleSyncPopup>();
        }

        /// <summary>전투가 동기화 실패로 끝났음을 알립니다.</summary>
        public static void ShowFailure(string reason)
        {
            if (_instance != null) _instance._failure = reason ?? "";
        }

        static bool Retrying => BattleClient.SyncLostSeconds >= BattleClient.SyncRetrySeconds;

        void Awake() => Build();

        void Update()
        {
            if (Retrying)
                Show(Texts.Get("battle.sync_retrying", Mathf.CeilToInt(BattleClient.SyncExpireSeconds - BattleClient.SyncLostSeconds)), "battle.sync_leave");
            else if (_failure != null) Show(Texts.Get("battle.sync_failed", _failure), "battle.sync_confirm");
            else Hide();
        }

        void OnClick()
        {
            if (Retrying) BattleClient.Disconnect();
            else _failure = null;
        }

        void Show(string message, string buttonKey)
        {
            if (EventSystem.current == null && _eventSystem == null)
                _eventSystem = new GameObject("N3 Popup EventSystem", typeof(EventSystem), typeof(InputSystemUIInputModule)); // 현재 씬 소유: 씬과 함께 사라짐
            _title.text = Texts.Get("battle.sync_title");
            _message.text = message;
            _buttonLabel.text = Texts.Get(buttonKey);
            if (!_window.activeSelf) _window.SetActive(true);
        }

        void Hide()
        {
            if (!_window.activeSelf) return;
            _window.SetActive(false);
            if (_eventSystem != null) Destroy(_eventSystem);
            _eventSystem = null;
        }

        void Build()
        {
            var canvas = gameObject.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 1000;
            var scaler = gameObject.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;
            gameObject.AddComponent<GraphicRaycaster>();

            var dim = AddImage(transform, "Dim", new Color(0f, 0f, 0f, 0.6f));
            dim.anchorMin = Vector2.zero;
            dim.anchorMax = Vector2.one;
            dim.sizeDelta = Vector2.zero;
            _window = dim.gameObject;

            var box = AddImage(dim, "Window", new Color(0.09f, 0.1f, 0.12f, 0.98f));
            box.sizeDelta = new Vector2(760f, 360f);
            _title = AddText(box, "Title", 40, new Vector2(0f, 120f), new Vector2(700f, 60f));
            _title.color = new Color(1f, 0.45f, 0.3f);
            _message = AddText(box, "Message", 28, new Vector2(0f, 20f), new Vector2(700f, 130f));
            var button = AddImage(box, "Button", new Color(0.25f, 0.28f, 0.33f));
            button.anchoredPosition = new Vector2(0f, -120f);
            button.sizeDelta = new Vector2(260f, 70f);
            button.gameObject.AddComponent<Button>().onClick.AddListener(OnClick);
            _buttonLabel = AddText(button, "Label", 30, Vector2.zero, button.sizeDelta);
            _window.SetActive(false);
        }

        static RectTransform AddImage(Transform parent, string name, Color color)
        {
            var image = new GameObject(name, typeof(RectTransform)).AddComponent<Image>();
            image.transform.SetParent(parent, false);
            image.color = color;
            return image.rectTransform;
        }

        static Text AddText(Transform parent, string name, int size, Vector2 position, Vector2 area)
        {
            var text = new GameObject(name, typeof(RectTransform)).AddComponent<Text>();
            text.transform.SetParent(parent, false);
            text.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf"); // 방 화면과 같은 기본 글꼴
            text.fontSize = size;
            text.alignment = TextAnchor.MiddleCenter;
            text.raycastTarget = false;
            text.rectTransform.anchoredPosition = position;
            text.rectTransform.sizeDelta = area;
            return text;
        }
    }
}
