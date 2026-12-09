using UnityEngine;
using UnityEngine.UI;

namespace N3.Client.UI
{
    /// <summary>패널 공통 동작: 같은 씬의 다른 패널로 전환, 버튼 글자·입력칸 안내 문구 넣기.</summary>
    public static class Panels
    {
        /// <summary>씬에 있는 T 패널(꺼져 있어도 찾음)을 켜고 from 패널을 끕니다.</summary>
        public static T Show<T>(Component from) where T : Component
        {
            var panel = Object.FindAnyObjectByType<T>(FindObjectsInactive.Include);
            if (panel == null)
            {
                Debug.LogWarning($"[UI] 씬에 {typeof(T).Name} 프리팹이 없습니다.");
                return null;
            }
            panel.gameObject.SetActive(true);
            from.gameObject.SetActive(false);
            return panel;
        }

        public static void SetLabel(Button button, string text) => button.GetComponentInChildren<Text>(true).text = text;

        public static void SetPlaceholder(InputField field, string text)
        {
            if (field.placeholder is Text placeholder) placeholder.text = text;
        }
    }
}
