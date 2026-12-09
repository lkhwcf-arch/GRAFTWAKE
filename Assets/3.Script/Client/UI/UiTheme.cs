using UnityEngine;
using UnityEngine.UI;

namespace N3.Client.UI
{
    /// <summary>
    /// 코드로 생성된 기본 UGUI의 공통 가독성 테마입니다.
    /// 패널 스크립트가 색상 값을 직접 소유하지 않도록 시각 표현을 한 곳에서 관리합니다.
    /// </summary>
    public static class UiTheme
    {
        static readonly Color Background = new Color(0.035f, 0.055f, 0.10f, 0.96f);
        static readonly Color Window = new Color(0.075f, 0.12f, 0.21f, 0.98f);
        static readonly Color List = new Color(0.045f, 0.075f, 0.14f, 0.98f);
        static readonly Color Button = new Color(0.12f, 0.32f, 0.52f, 1f);
        static readonly Color ButtonHighlight = new Color(0.20f, 0.50f, 0.72f, 1f);
        static readonly Color ButtonPressed = new Color(0.07f, 0.20f, 0.34f, 1f);
        static readonly Color Input = new Color(0.90f, 0.94f, 0.98f, 1f);
        static readonly Color InputText = new Color(0.04f, 0.07f, 0.12f, 1f);
        static readonly Color PrimaryText = new Color(0.94f, 0.97f, 1f, 1f);
        static readonly Color SecondaryText = new Color(0.65f, 0.74f, 0.86f, 1f);
        static readonly Color OutlineColor = new Color(0.35f, 0.62f, 0.86f, 0.95f);

        public static void Apply(Transform root)
        {
            if (root == null) return;

            SetImage(root, "Background", Background, false);
            SetImage(root, "Window", Window, true);
            SetImage(root, "RoomList", List, true);

            foreach (var image in root.GetComponentsInChildren<Image>(true))
            {
                if (image.name == "Background" || image.name == "Window" || image.name == "RoomList") continue;
                if (image.GetComponent<Button>() != null) StyleButton(image.GetComponent<Button>());
            }

            foreach (var field in root.GetComponentsInChildren<InputField>(true))
                StyleInput(field);

            foreach (var text in root.GetComponentsInChildren<Text>(true))
                text.color = IsMessage(text) ? SecondaryText : PrimaryText;
        }

        static void SetImage(Transform root, string name, Color color, bool raycastTarget)
        {
            var target = root.Find(name);
            if (target == null) return;

            var image = target.GetComponent<Image>() ?? target.gameObject.AddComponent<Image>();
            image.color = color;
            image.raycastTarget = raycastTarget;
            AddOutline(image.gameObject, OutlineColor, 2f);
        }

        static void StyleButton(Button button)
        {
            button.interactable = true;
            if (button.targetGraphic is Graphic graphic)
            {
                graphic.color = Button;
                graphic.raycastTarget = true;
                AddOutline(graphic.gameObject, OutlineColor, 2f);
            }

            var colors = button.colors;
            colors.normalColor = Button;
            colors.highlightedColor = ButtonHighlight;
            colors.pressedColor = ButtonPressed;
            colors.selectedColor = ButtonHighlight;
            colors.disabledColor = new Color(Button.r, Button.g, Button.b, 0.45f);
            button.colors = colors;
        }

        static void StyleInput(InputField field)
        {
            field.interactable = true;
            if (field.targetGraphic is Graphic graphic)
            {
                graphic.color = Input;
                graphic.raycastTarget = true;
                AddOutline(graphic.gameObject, OutlineColor, 2f);
            }

            if (field.textComponent != null)
                field.textComponent.color = InputText;
            if (field.placeholder is Text placeholder)
                placeholder.color = new Color(0.30f, 0.38f, 0.48f, 1f);
        }

        static bool IsMessage(Text text) => text.name == "Message" || text.name == "Empty";

        static void AddOutline(GameObject target, Color color, float distance)
        {
            var outline = target.GetComponent<Outline>() ?? target.AddComponent<Outline>();
            outline.effectColor = color;
            outline.effectDistance = new Vector2(distance, distance);
            outline.useGraphicAlpha = false;
        }
    }
}
