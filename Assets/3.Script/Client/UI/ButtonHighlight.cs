using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace N3.Client.UI
{
    /// <summary>
    /// 버튼에 마우스를 올리거나 키보드로 선택하면 강조 표시(버튼 글자 아래 첫 Image, 프리팹의 Indicator)를 켭니다.
    /// 타이틀 메뉴(TitlePanel)와 로그인 화면(LoginPanel)의 글자 버튼이 같이 씁니다.
    ///
    /// 기본(타이틀 메뉴): 마우스를 올리면 그 버튼을 선택합니다. 방향키와 마우스를 섞어 써도 표시가 하나만 켜집니다.
    /// 입력칸이 있는 화면(로그인)은 패널이 UseAsTextLink()를 부릅니다.
    /// - 마우스를 올려도 선택하지 않습니다. 선택하면 마우스만 지나가도 입력칸 선택이 풀려 글자가 안 들어갑니다.
    /// - 표시 너비를 버튼 글자 너비에 맞춥니다 (글자 밑줄). 문구가 바뀌어도 맞춰집니다.
    /// </summary>
    public sealed class ButtonHighlight : MonoBehaviour,
        IPointerEnterHandler, IPointerExitHandler, ISelectHandler, IDeselectHandler
    {
        bool selectOnHover = true;
        bool fitIndicatorToLabel;

        Text _label;
        Image _indicator;
        bool _found; // 글자·표시를 찾았는지 (처음 쓸 때 한 번)
        bool _hovered, _selected;

        /// <summary>입력칸이 있는 화면의 글자 버튼: 마우스를 올려도 선택하지 않고, 표시를 글자 밑줄로 맞춥니다.</summary>
        internal void UseAsTextLink()
        {
            selectOnHover = false;
            fitIndicatorToLabel = true;
            Refresh();
        }

        // 글자와 표시는 처음 쓸 때 찾습니다. 패널이 꺼진 채 준비되며 Awake보다 먼저 UseAsTextLink()를 부를 수 있어서입니다
        bool FindParts()
        {
            if (_found) return _indicator != null;
            _found = true;
            _label = GetComponentInChildren<Text>(true);
            _indicator = _label != null ? _label.GetComponentInChildren<Image>(true) : null;
            if (_indicator == null) Debug.LogError($"[UI] {name}: 버튼 글자 아래에 표시 Image(Indicator)가 없습니다.", this);
            return _indicator != null;
        }

        void OnEnable()
        {
            _hovered = false;
            _selected = EventSystem.current != null && EventSystem.current.currentSelectedGameObject == gameObject;
            Refresh();
        }

        // 꺼질 때 마우스가 올라가 있던 상태를 지워, 다시 켜졌을 때 표시가 남지 않게 합니다
        void OnDisable() => _hovered = false;

        public void OnPointerEnter(PointerEventData eventData)
        {
            _hovered = true;
            if (selectOnHover && EventSystem.current != null) EventSystem.current.SetSelectedGameObject(gameObject);
            Refresh();
        }

        public void OnPointerExit(PointerEventData eventData)
        {
            _hovered = false;
            Refresh();
        }

        public void OnSelect(BaseEventData eventData)
        {
            _selected = true;
            Refresh();
        }

        public void OnDeselect(BaseEventData eventData)
        {
            _selected = false;
            Refresh();
        }

        void Refresh()
        {
            if (!FindParts()) return;
            var shown = _hovered || _selected;
            if (shown && fitIndicatorToLabel)
            {
                var rect = _indicator.rectTransform;
                rect.sizeDelta = new Vector2(_label.preferredWidth, rect.sizeDelta.y);
            }
            _indicator.enabled = shown;
        }
    }
}
