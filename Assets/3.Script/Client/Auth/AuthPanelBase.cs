using System;
using System.Threading.Tasks;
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
    /// 프리팹 안 오브젝트는 이름으로 찾습니다 (Id, Password, Submit, Message, SwitchButtonName). 이름 규칙: Assets/2.Model/Prefabs/UI/README.md
    /// </summary>
    public abstract class AuthPanelBase : MonoBehaviour
    {
        protected InputField id, password;
        protected Button submit, switchPanel;
        protected Text message;

        InputAction _submitKey;
        InputAction _nextFieldKey;

        /// <summary>다른 패널로 넘어가는 버튼의 오브젝트 이름</summary>
        protected abstract string SwitchButtonName { get; }
        /// <summary>문구표의 글자를 화면에 넣습니다.</summary>
        protected abstract void ApplyTexts();
        protected abstract Task<AuthResult> Send();
        protected abstract void OnSuccess(AuthResult result);
        protected abstract void OnSwitch();

        /// <summary>Tab 순서대로의 입력칸</summary>
        InputField[] Fields => new[] { id, password };

        void Awake()
        {
            id = Panels.Child<InputField>(this, "Id");
            password = Panels.Child<InputField>(this, "Password");
            submit = Panels.Child<Button>(this, "Submit");
            switchPanel = Panels.Child<Button>(this, SwitchButtonName);
            message = Panels.Child<Text>(this, "Message");

            submit.onClick.AddListener(Submit);
            switchPanel.onClick.AddListener(OnSwitch);
            _submitKey = new InputAction("Submit", InputActionType.Button);
            _submitKey.AddBinding("<Keyboard>/enter");
            _submitKey.AddBinding("<Keyboard>/numpadEnter");
            _submitKey.performed += _ => Submit();
            _nextFieldKey = new InputAction("NextField", InputActionType.Button, "<Keyboard>/tab");
            _nextFieldKey.performed += _ => FocusNextField();
            ApplyTexts();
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

            _submitKey.Enable();
            _nextFieldKey.Enable();
        }

        void OnDisable()
        {
            _submitKey.Disable();
            _nextFieldKey.Disable();
        }

        void OnDestroy()
        {
            _submitKey.Dispose();
            _nextFieldKey.Dispose();
        }

        async void Submit()
        {
            if (!submit.interactable) return; // 요청 중 (버튼·Enter 중복 제출 방지)
            submit.interactable = false;
            message.text = AuthText.Sending;

            var result = await Send();
            if (this == null) return; // 기다리는 동안 패널이 사라짐

            submit.interactable = true;
            message.text = result.Message;
            if (result.Ok) OnSuccess(result);
        }

        /// <summary>씬에 있는 다른 패널(꺼져 있어도 찾음)을 켜고 이 패널을 끕니다.</summary>
        protected T Open<T>() where T : AuthPanelBase => Panels.Show<T>(this);

        void FocusNextField()
        {
            var fields = Fields;
            var next = fields[(Array.FindIndex(fields, f => f.isFocused) + 1) % fields.Length];
            if (EventSystem.current != null) EventSystem.current.SetSelectedGameObject(next.gameObject);
            next.ActivateInputField();
        }
    }
}
