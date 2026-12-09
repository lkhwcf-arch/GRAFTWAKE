using System;
using System.Threading.Tasks;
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
    /// </summary>
    public abstract class AuthPanelBase : MonoBehaviour
    {
        [SerializeField] protected Button submit;
        [SerializeField] protected Button switchPanel;
        [SerializeField] protected Text message;

        InputAction _submitKey;
        InputAction _nextFieldKey;

        /// <summary>Tab 순서대로의 입력칸</summary>
        protected abstract InputField[] Fields { get; }
        /// <summary>문구표의 글자를 화면에 넣습니다. 프리팹 생성기도 미리보기 글자로 한 번 부릅니다.</summary>
        protected internal abstract void ApplyTexts();
        protected abstract Task<AuthResult> Send();
        protected abstract void OnSuccess(AuthResult result);
        protected abstract void OnSwitch();

        protected virtual void Awake()
        {
            submit.onClick.AddListener(Submit);
            switchPanel.onClick.AddListener(OnSwitch);
            ArrangeActionButtons();
            ConfigureInputFields();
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
        protected T Open<T>() where T : AuthPanelBase
        {
            var panel = FindAnyObjectByType<T>(FindObjectsInactive.Include);
            if (panel == null)
            {
                Debug.LogWarning($"[Auth] 씬에 {typeof(T).Name} 프리팹이 없습니다.");
                return null;
            }
            panel.gameObject.SetActive(true);
            gameObject.SetActive(false);
            return panel;
        }

        protected static void SetLabel(Button button, string text) => button.GetComponentInChildren<Text>().text = text;

        protected static void SetPlaceholder(InputField field, string text)
        {
            if (field.placeholder is Text placeholder) placeholder.text = text;
        }

        void ConfigureInputFields()
        {
            var background = transform.Find("Background")?.GetComponent<Image>();
            if (background != null)
                background.raycastTarget = false;

            foreach (var field in Fields)
            {
                if (field == null)
                {
                    Debug.LogError($"[{GetType().Name}] 입력 필드 참조가 비어 있습니다.", this);
                    continue;
                }

                field.interactable = true;
                if (field.targetGraphic == null)
                    field.targetGraphic = field.GetComponent<Image>();

                var outline = field.GetComponent<Outline>() ?? field.gameObject.AddComponent<Outline>();
                outline.effectColor = new Color(0.12f, 0.12f, 0.12f, 0.9f);
                outline.effectDistance = new Vector2(2f, 2f);
                outline.useGraphicAlpha = false;
            }
        }

        /// <summary>확인·화면전환 버튼을 같은 행에 배치합니다. 프리팹의 이벤트 연결에 의존하지 않습니다.</summary>
        void ArrangeActionButtons()
        {
            if (submit == null || switchPanel == null || submit.transform.parent != switchPanel.transform.parent)
                return;

            var parent = submit.transform.parent;
            if (parent.name == "Actions" || parent.Find("Actions") != null)
                return;

            var firstIndex = Mathf.Min(submit.transform.GetSiblingIndex(), switchPanel.transform.GetSiblingIndex());
            var actions = new GameObject("Actions", typeof(RectTransform), typeof(HorizontalLayoutGroup), typeof(LayoutElement));
            var actionsRect = (RectTransform)actions.transform;
            actionsRect.SetParent(parent, false);
            actionsRect.SetSiblingIndex(firstIndex);

            var layout = actions.GetComponent<HorizontalLayoutGroup>();
            layout.spacing = 14;
            layout.childControlWidth = layout.childControlHeight = true;
            layout.childForceExpandWidth = true;
            layout.childForceExpandHeight = false;
            actions.GetComponent<LayoutElement>().preferredHeight = 50;

            submit.transform.SetParent(actionsRect, false);
            switchPanel.transform.SetParent(actionsRect, false);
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
