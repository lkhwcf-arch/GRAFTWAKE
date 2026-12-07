using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

public class MenuButtonHighlight : MonoBehaviour, IPointerEnterHandler, ISelectHandler, IDeselectHandler
{
    //버튼마다 붙이는 코드

    [Header("대상")]
    [SerializeField] private Graphic label;
    [SerializeField] private Graphic indicator;

    [Header("모양 (인스펙터에서 조정)")]
    [SerializeField] private Color normalColor = new Color(0.6f, 0.6f, 0.6f, 1f);
    [SerializeField] private Color highlightColor = Color.white;
    [SerializeField] private float highlightScale = 1.15f;
    [SerializeField] private float speed = 12f;

    private bool isHighlighted;
    private Vector3 baseScale;

    void Awake()
    {
        if (label == null) label = GetComponentInChildren<Text>();
        baseScale = label.rectTransform.localScale;
    }

    private void OnEnable()
    {
        isHighlighted = EventSystem.current != null
                        && EventSystem.current.currentSelectedGameObject == gameObject;
        ApplyInstant();
    }

    public void OnPointerEnter(PointerEventData eventData)
    {
        if (EventSystem.current != null)
            EventSystem.current.SetSelectedGameObject(gameObject);
    }

    public void OnSelect(BaseEventData eventData) => isHighlighted = true;
    public void OnDeselect(BaseEventData eventData) => isHighlighted = false;

    private void Update()
    {
        float t = 1f - Mathf.Exp(-speed * Time.unscaledDeltaTime);

        label.color = Color.Lerp(label.color, TargetColor, t);
        label.rectTransform.localScale = Vector3.Lerp(label.rectTransform.localScale, TargetScale, t);

        if (indicator != null)
        {
            Color c = indicator.color;
            c.a = Mathf.Lerp(c.a, isHighlighted ? 1f : 0f, t);
            indicator.color = c;
        }
    }

    private Color TargetColor => isHighlighted ? highlightColor : normalColor;
    private Vector3 TargetScale => baseScale * (isHighlighted ? highlightScale : 1f);

    private void ApplyInstant()
    {
        if (label == null) return;
        label.color = TargetColor;
        label.rectTransform.localScale = TargetScale;

        if (indicator != null)
        {
            Color c = indicator.color;
            c.a = isHighlighted ? 1f : 0f;
            indicator.color = c;
        }
    }
}
