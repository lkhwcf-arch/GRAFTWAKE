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
        // 이미지 패널을 추가해도 색이 충돌하지 않도록 표면은 무채색으로 유지합니다.
        // 청록 포인트는 실제 조작 요소에만 사용합니다.
        static readonly Color Background = new Color(0.025f, 0.030f, 0.040f, 0.94f);
        static readonly Color Window = new Color(0.075f, 0.085f, 0.105f, 0.98f);
        static readonly Color List = new Color(0.050f, 0.058f, 0.072f, 0.98f);
        static readonly Color Card = new Color(0.105f, 0.115f, 0.135f, 1f);
        static readonly Color CardHighlight = new Color(0.145f, 0.175f, 0.180f, 1f);
        static readonly Color CardPressed = new Color(0.075f, 0.100f, 0.105f, 1f);
        static readonly Color Button = new Color(0.10f, 0.39f, 0.40f, 1f);
        static readonly Color ButtonHighlight = new Color(0.14f, 0.52f, 0.52f, 1f);
        static readonly Color ButtonPressed = new Color(0.07f, 0.27f, 0.28f, 1f);
        static readonly Color Input = new Color(0.88f, 0.89f, 0.88f, 1f);
        static readonly Color InputText = new Color(0.055f, 0.065f, 0.070f, 1f);
        static readonly Color PrimaryText = new Color(0.94f, 0.94f, 0.91f, 1f);
        static readonly Color SecondaryText = new Color(0.68f, 0.70f, 0.69f, 1f);
        static readonly Color OutlineColor = new Color(0.30f, 0.36f, 0.36f, 0.90f);

        public static void Apply(Transform root)
        {
            if (root == null) return;

            SetImage(root, "Background", Background, false);
            SetImage(root, "Window", Window, true);
            SetImage(root, "RoomList", List, true);

            foreach (var image in root.GetComponentsInChildren<Image>(true))
            {
                if (image.name == "Background" || image.name == "Window" || image.name == "RoomList") continue;
                if (image.GetComponent<Button>() is Button button) StyleButton(button);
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
            var isRoomCard = button.name == "RoomItem" || button.name.StartsWith("RoomItem(");
            var normal = isRoomCard ? Card : Button;
            var highlighted = isRoomCard ? CardHighlight : ButtonHighlight;
            var pressed = isRoomCard ? CardPressed : ButtonPressed;

            button.interactable = true;
            if (button.targetGraphic is Graphic graphic)
            {
                graphic.color = normal;
                graphic.raycastTarget = true;
                AddOutline(graphic.gameObject, isRoomCard ? OutlineColor : ButtonHighlight, 1.5f);
            }

            var colors = button.colors;
            colors.normalColor = normal;
            colors.highlightedColor = highlighted;
            colors.pressedColor = pressed;
            colors.selectedColor = highlighted;
            colors.disabledColor = new Color(normal.r, normal.g, normal.b, 0.45f);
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
