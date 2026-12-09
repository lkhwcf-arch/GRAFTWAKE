using System;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace N3.Client.Auth
{
    /// <summary>
    /// 로그인·회원가입 프리팹 (Assets/2.Model/Prefabs/UI/AuthPanel.prefab).
    /// 한 폼을 같이 쓰고, 회원가입 모드에서만 비밀번호 확인 칸을 보여 줍니다.
    /// 화면 글자는 모두 실행 시 AuthText(문구표)에서 채웁니다.
    /// 로그인 성공 시 onLoggedIn(아이디)을 부르니 다음 화면 전환은 여기에 연결하세요.
    /// 키 입력은 Input System 액션의 performed 이벤트로 받습니다 (Enter: 제출, Tab: 다음 칸). 패널이 켜져 있을 때만 동작합니다.
    /// </summary>
    public sealed class AuthPanel : MonoBehaviour
    {
        [SerializeField] InputField id;
        [SerializeField] InputField password;
        [SerializeField] InputField passwordConfirm;
        [SerializeField] Button submit;
        [SerializeField] Button switchMode;
        [SerializeField] Text message;

        public UnityEvent<string> onLoggedIn = new UnityEvent<string>();

        InputAction _submitKey;
        InputAction _nextFieldKey;
        bool _registerMode;

        void Awake()
        {
            submit.onClick.AddListener(Submit);
            switchMode.onClick.AddListener(() => SetMode(!_registerMode));
            _submitKey = new InputAction("Submit", InputActionType.Button);
            _submitKey.AddBinding("<Keyboard>/enter");
            _submitKey.AddBinding("<Keyboard>/numpadEnter");
            _submitKey.performed += _ => Submit();
            _nextFieldKey = new InputAction("NextField", InputActionType.Button, "<Keyboard>/tab");
            _nextFieldKey.performed += _ => FocusNextField();
            SetPlaceholder(id, AuthText.Id);
            SetPlaceholder(password, AuthText.Password);
            SetPlaceholder(passwordConfirm, AuthText.PasswordConfirm);
            SetMode(false);
        }

        void OnEnable()
        {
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

        void SetMode(bool registerMode)
        {
            _registerMode = registerMode;
            passwordConfirm.gameObject.SetActive(registerMode);
            submit.GetComponentInChildren<Text>().text = registerMode ? AuthText.Register : AuthText.Login;
            switchMode.GetComponentInChildren<Text>().text = registerMode ? AuthText.ToLogin : AuthText.ToRegister;
            password.text = passwordConfirm.text = message.text = "";
        }

        async void Submit()
        {
            if (!submit.interactable) return; // 요청 중 (버튼·Enter 중복 제출 방지)
            submit.interactable = false;
            message.text = AuthText.Sending;

            var result = _registerMode
                ? await AuthApi.RegisterAsync(id.text, password.text, passwordConfirm.text)
                : await AuthApi.LoginAsync(id.text, password.text);
            if (this == null) return; // 기다리는 동안 패널이 사라짐

            submit.interactable = true;
            if (result.Ok && _registerMode) SetMode(false); // 가입 후 같은 아이디로 바로 로그인
            message.text = result.Message;
            if (result.Ok && !_registerMode) onLoggedIn.Invoke(PlayerSession.PlayerId);
        }

        static void SetPlaceholder(InputField field, string text)
        {
            if (field.placeholder is Text placeholder) placeholder.text = text;
        }

        void FocusNextField()
        {
            var fields = _registerMode ? new[] { id, password, passwordConfirm } : new[] { id, password };
            var next = fields[(Array.FindIndex(fields, f => f.isFocused) + 1) % fields.Length];
            if (EventSystem.current != null) EventSystem.current.SetSelectedGameObject(next.gameObject);
            next.ActivateInputField();
        }
    }
}
