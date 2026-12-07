using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

public class MenuButtonHighlight : MonoBehaviour, IPointerEnterHandler, ISelectHandler, 
    IDeselectHandler
{
    //버튼마다 붙이는 코드
    private Image indicator;

    void Awake()
    {
        Text label = GetComponentInChildren<Text>();
        indicator = label.GetComponentInChildren<Image>();
    }

    private void OnEnable()
    {
        bool selected = EventSystem.current != null
                        && EventSystem.current.currentSelectedGameObject == gameObject;
        indicator.enabled = selected;
    }

    public void OnPointerEnter(PointerEventData eventData)
    {
        if (EventSystem.current != null)
            EventSystem.current.SetSelectedGameObject(gameObject);
    }

    public void OnSelect(BaseEventData eventData) => indicator.enabled = true;
    public void OnDeselect(BaseEventData eventData) => indicator.enabled = false;
}
