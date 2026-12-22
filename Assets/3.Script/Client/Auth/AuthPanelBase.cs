using System;
using System.Threading.Tasks;
using N3.Client.Network;
using N3.Client.UI;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace N3.Client.Auth
{
    /// <summary>
    /// LoginPanel·RegisterPanel 공통 동작: 제출(버튼·Enter), 다음 칸(Tab), 다른 패널로 전환, 결과 문구 표시.
    /// 키 입력은 Input System 액션의 performed 이벤트로 받고, 패널이 켜져 있을 때만 동작합니다.
    /// 화면 글자는 모두 실행 시 AuthText(문구표)에서 채웁니다.
    /// 프리팹 안 오브젝트는 이름으로 찾습니다 (Id, Password, Submit, Message, SwitchButtonName). 이름 규칙: Docs/README.md
    /// </summary>
    public abstract class AuthPanelBase : UiPanel
    {
        protected InputField id, password;
        protected Button submit, switchPanel;
        protected Text message;

        InputAction _submitKey;
        InputAction _nextFieldKey;
        // 이 패널이 띄운 결과 팝업. 떠 있는 동안 제출을 막고, 패널이 사라지면 같이 지웁니다 (팝업 콜백이 사라진 패널을 부르지 않게)
        MessagePopup _popup;

        /// <summary>다른 패널로 넘어가는 버튼의 오브젝트 이름</summary>
        protected abstract string SwitchButtonName { get; }
        /// <summary>문구표의 글자를 화면에 넣습니다.</summary>
        protected abstract void ApplyTexts();
        protected abstract Task<AuthResult> Send();
        protected abstract void OnSuccess(AuthResult result);
        /// <summary>요청이 실패했을 때. 기본은 아래 Message 칸에 문구만 보여 줍니다.</summary>
        protected virtual void OnFailure(AuthResult result) { }
        /// <summary>공통 준비(이름으로 찾기·리스너)가 끝난 뒤 화면마다 더 맺을 것. 맺은 것은 OnDestroy를 덮어써서 끊습니다.</summary>
        protected virtual void OnAwake() { }
        protected abstract void OnSwitch();

        /// <summary>Tab 순서대로의 입력칸</summary>
        InputField[] Fields => new[] { id, password };

        void Awake()
        {
            id = Find<InputField>("Id");
            password = Find<InputField>("Password");
            submit = Find<Button>("Submit");
            switchPanel = Find<Button>(SwitchButtonName);
            message = Find<Text>("Message");

            submit.onClick.AddListener(Submit);
            switchPanel.onClick.AddListener(OnSwitch);
            _submitKey = new InputAction("Submit", InputActionType.Button);
            _submitKey.AddBinding("<Keyboard>/enter");
            _submitKey.AddBinding("<Keyboard>/numpadEnter");
            _submitKey.performed += OnSubmitKey;
            _nextFieldKey = new InputAction("NextField", InputActionType.Button, "<Keyboard>/tab");
            _nextFieldKey.performed += OnNextFieldKey;
            ApplyTexts();
            OnAwake();
        }

        void OnEnable()
        {
            message.text = "";
            foreach (var field in Fields)
                if (field.contentType == InputField.ContentType.Password) field.text = "";

            var firstField = Fields.Length > 0 ? Fields[0] : null;
            if (firstField != null && EventSystem.current != null)
            {
                EventSystem.current.SetSelectedGameObject(firstField.gameObject);
                firstField.ActivateInputField();
            }

            if (_popup == null) _submitKey.Enable();
            _nextFieldKey.Enable();
        }

        void OnDisable()
        {
            _submitKey.Disable();
            _nextFieldKey.Disable();
        }

        // 수명: Awake에서 맺은 것을 여기서 모두 끊습니다 (버튼 리스너, 키 동작 구독, 키 동작 자체)
        protected virtual void OnDestroy()
        {
            if (_popup != null) Destroy(_popup.gameObject);
            _popup = null;
            if (submit != null) submit.onClick.RemoveListener(Submit);
            if (switchPanel != null) switchPanel.onClick.RemoveListener(OnSwitch);
            if (_submitKey != null)
            {
                _submitKey.performed -= OnSubmitKey;
                _submitKey.Dispose();
            }
            if (_nextFieldKey != null)
            {
                _nextFieldKey.performed -= OnNextFieldKey;
                _nextFieldKey.Dispose();
            }
        }

        void OnSubmitKey(InputAction.CallbackContext _) => Submit();
        void OnNextFieldKey(InputAction.CallbackContext _) => FocusNextField();

        async void Submit()
        {
            if (!submit.interactable) return; // 요청 중 (버튼·Enter 중복 제출 방지)
            submit.interactable = false;
            message.text = AuthText.Sending;

            AuthResult result;
            try
            {
                result = await Send();
            }
            catch (Exception e)
            {
                // AuthApi는 실패를 결과로 돌려주지만, 여기서 예외가 새면 버튼이 잠긴 채 멈추므로 한 번 더 막습니다.
                Debug.LogException(e);
                result = new AuthResult(false, NetworkText.Unexpected);
            }
            if (this == null) return; // 기다리는 동안 패널이 사라짐

            submit.interactable = true;
            message.text = result.Message;
            if (result.Ok) OnSuccess(result);
            else OnFailure(result);
        }

        /// <summary>
        /// 결과를 공용 팝업으로 보여 줍니다. 떠 있는 동안 제출 버튼과 Enter 동작을 끄고, 확인하면 다시 켠 뒤 onConfirm을 부릅니다.
        /// Enter 동작은 버튼형이라, 팝업을 닫은 그 Enter로 다시 제출되지 않습니다 (켜진 뒤 새로 누른 키에만 반응).
        /// </summary>
        protected void ShowPopup(string text, Action onConfirm = null)
        {
            if (_popup != null) Destroy(_popup.gameObject);
            message.text = ""; // 안내는 팝업이 대신함
            SetSubmitEnabled(false);
            _popup = MessagePopup.Show(text, () =>
            {
                _popup = null; // 팝업은 확인하면서 스스로 지워짐
                SetSubmitEnabled(true);
                onConfirm?.Invoke();
            });
        }

        // 제출 버튼과 Enter 동작을 같이 막거나 풉니다. 패널이 꺼져 있으면 동작은 OnEnable이 켭니다.
        void SetSubmitEnabled(bool enabled)
        {
            submit.interactable = enabled;
            if (!enabled) _submitKey.Disable();
            else if (isActiveAndEnabled) _submitKey.Enable();
        }

        void FocusNextField()
        {
            var fields = Fields;
            var next = fields[(Array.FindIndex(fields, f => f.isFocused) + 1) % fields.Length];
            if (EventSystem.current != null) EventSystem.current.SetSelectedGameObject(next.gameObject);
            next.ActivateInputField();
        }
    }
}
