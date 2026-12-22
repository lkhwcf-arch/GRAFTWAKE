using System;
using N3.Client.Localization;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace N3.Client.UI
{
    /// <summary>
    /// 공용 안내 팝업 (Assets/Resources/UI/MessagePopup.prefab). 제목·문구와 버튼 하나. 켜져 있는 동안 뒤 화면의 클릭을 막습니다.
    /// 겉모습은 프리팹에서 바꿉니다. 코드는 이름으로만 찾습니다: Title(Text, 비우면 숨김), Message(Text), ConfirmButton(Button, 아래 Text가 버튼 글자).
    ///
    /// 쓰는 방법 두 가지
    /// - 한 번 알리고 끝: MessagePopup.Show("문구", 확인 뒤 할 일). 확인하면 팝업이 지워집니다. 지금 씬에 만들어 씬과 함께 사라집니다.
    /// - 계속 두고 내용을 바꿈 (예: 남은 시간을 계속 바꾸는 안내): MessagePopup.Create()로 만든 뒤 Set·Hide·Confirmed를 직접 씁니다. 다 쓰면 Destroy로 지웁니다.
    /// </summary>
    public sealed class MessagePopup : UiPanel
    {
        const string PrefabPath = "UI/MessagePopup";

        Text _title, _message;
        Button _confirm;
        GameObject _eventSystem; // EventSystem이 없는 씬에서만 만듦 (그 씬 소유: 씬과 함께 사라짐)
        InputAction _confirmKey;  // Enter·Esc. 팝업이 보이는 동안에만 켜 둡니다
        bool _keyboardConfirm = true;

        /// <summary>버튼을 누르거나 키보드로 확인했을 때</summary>
        public event Action Confirmed;
        /// <summary>확인하면 팝업을 지움 (Show는 true). false면 숨기지도 않고 Confirmed만 부릅니다 (닫을지는 쓰는 쪽이 정함).</summary>
        public bool DestroyOnConfirm { get; set; }
        /// <summary>Enter·Esc로도 확인 (기본 true). 전투처럼 키를 다른 데 쓰는 화면에서는 끕니다.</summary>
        public bool KeyboardConfirm
        {
            get => _keyboardConfirm;
            set
            {
                _keyboardConfirm = value;
                UpdateConfirmKey();
            }
        }
        public bool Visible => gameObject.activeSelf;

        /// <summary>한 번 알리는 팝업을 띄웁니다. 확인하면 지운 뒤 onConfirm을 부릅니다. 프리팹이 없으면 오류 로그를 남기고 onConfirm을 바로 부릅니다 (다음 화면으로는 넘어가게).</summary>
        public static MessagePopup Show(string message, Action onConfirm = null, string title = null, string confirmLabel = null)
        {
            var popup = Create();
            if (popup == null)
            {
                onConfirm?.Invoke();
                return null;
            }
            popup.DestroyOnConfirm = true;
            if (onConfirm != null) popup.Confirmed += onConfirm;
            popup.Set(message, title, confirmLabel);
            return popup;
        }

        /// <summary>꺼진 팝업을 만듭니다. Set으로 내용을 넣으면 켜집니다. 프리팹이 없으면 null.</summary>
        public static MessagePopup Create()
        {
            var prefab = Resources.Load<MessagePopup>(PrefabPath);
            if (prefab == null)
            {
                Debug.LogError($"[UI] 팝업 프리팹이 없습니다: Resources/{PrefabPath}");
                return null;
            }
            var popup = Instantiate(prefab);
            popup.name = prefab.name;
            popup.gameObject.SetActive(false);
            return popup;
        }

        void Awake()
        {
            _title = Find<Text>("Title");
            _message = Find<Text>("Message");
            _confirm = Find<Button>("ConfirmButton");
            if (_confirm != null) _confirm.onClick.AddListener(Confirm);
            _confirmKey = new InputAction("PopupConfirm", InputActionType.Button);
            _confirmKey.AddBinding("<Keyboard>/enter");
            _confirmKey.AddBinding("<Keyboard>/numpadEnter");
            _confirmKey.AddBinding("<Keyboard>/escape");
            _confirmKey.performed += OnConfirmKey;
        }

        // 키 동작은 팝업이 보이는 동안만 켭니다. 버튼형 동작은 켜진 뒤에 새로 누른 키에만 반응하므로,
        // 팝업을 띄운 Enter나 팝업을 닫으며 켜진 다음 화면의 Enter로 두 번 처리되지 않습니다.
        void OnEnable() => UpdateConfirmKey();
        void OnDisable() => UpdateConfirmKey();

        void UpdateConfirmKey()
        {
            if (_confirmKey == null) return;
            if (_keyboardConfirm && isActiveAndEnabled) _confirmKey.Enable();
            else _confirmKey.Disable();
        }

        void OnConfirmKey(InputAction.CallbackContext _) => Confirm();

        /// <summary>내용을 넣고 켭니다. 켜진 채로 다시 불러 문구만 바꿔도 됩니다 (매 프레임 불러도 됨). confirmLabel이 null이면 "확인".</summary>
        public void Set(string message, string title = null, string confirmLabel = null)
        {
            if (_message != null) _message.text = message ?? "";
            if (_title != null)
            {
                _title.text = title ?? "";
                var hasTitle = !string.IsNullOrEmpty(title);
                if (_title.gameObject.activeSelf != hasTitle) _title.gameObject.SetActive(hasTitle);
            }
            if (_confirm != null) Panels.SetLabel(_confirm, confirmLabel ?? Texts.Get("ui.confirm"));
            if (Visible) return;

            gameObject.SetActive(true);
            if (_eventSystem == null) _eventSystem = Panels.EnsureEventSystem();
            // 뒤 화면 입력칸에 글자가 들어가지 않게 선택을 팝업 버튼으로 옮깁니다
            if (EventSystem.current != null && _confirm != null) EventSystem.current.SetSelectedGameObject(_confirm.gameObject);
        }

        public void Hide()
        {
            if (!Visible) return;
            gameObject.SetActive(false);
            if (_eventSystem != null) Destroy(_eventSystem);
            _eventSystem = null;
        }

        void Confirm()
        {
            if (!Visible) return; // 버튼과 Enter가 같은 프레임에 들어와도 한 번만
            if (DestroyOnConfirm)
            {
                Hide();
                Destroy(gameObject);
            }
            Confirmed?.Invoke();
        }

        // 수명: Awake에서 맺은 버튼 리스너·키 동작, 밖에서 맺은 Confirmed 구독, 이 팝업이 만든 EventSystem을 모두 끊고 지웁니다.
        // 팝업은 띄운 씬에 속해(Show) 씬이 바뀌면 함께 지워지고, 그때도 여기를 지납니다.
        void OnDestroy()
        {
            if (_confirm != null) _confirm.onClick.RemoveListener(Confirm);
            if (_confirmKey != null)
            {
                _confirmKey.performed -= OnConfirmKey;
                _confirmKey.Dispose();
                _confirmKey = null;
            }
            Confirmed = null;
            if (_eventSystem != null) Destroy(_eventSystem);
            _eventSystem = null;
        }
    }
}
