using UnityEngine;
using UnityEngine.UI;

namespace N3.Client.UI
{
    /// <summary>패널 공통 동작: 이름으로 자식 찾기, 같은 씬의 다른 패널로 전환, 버튼 글자·입력칸 안내 문구 넣기.</summary>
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

        /// <summary>
        /// panel 아래(꺼진 것 포함)에서 이름이 name이고 T 컴포넌트가 있는 오브젝트. 인스펙터 연결 대신 이름으로 찾습니다.
        /// 없으면 오류 로그에 프리팹 이름과 찾던 이름을 남깁니다 (프리팹에서 이름을 바꿨을 때).
        /// </summary>
        public static T Child<T>(Component panel, string name) where T : Component
        {
            foreach (var found in panel.GetComponentsInChildren<T>(true))
                if (found.name == name) return found;
            Debug.LogError($"[UI] {panel.name}에 '{name}' ({typeof(T).Name})가 없습니다. 이름 규칙: Assets/2.Model/Prefabs/UI/README.md", panel);
            return null;
        }

        public static void SetLabel(Button button, string text) => button.GetComponentInChildren<Text>(true).text = text;

        public static void SetPlaceholder(InputField field, string text)
        {
            if (field.placeholder is Text placeholder) placeholder.text = text;
        }
    }
}
