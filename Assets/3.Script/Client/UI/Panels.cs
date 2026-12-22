using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.UI;
using UnityEngine.UI;

namespace N3.Client.UI
{
    /// <summary>
    /// UI 공통 동작: 이름으로 자식 찾기, 같은 씬의 다른 패널로 전환, 버튼 글자·입력칸 안내 문구 넣기, EventSystem 준비.
    /// 화면(패널)은 UiPanel을 상속해 이 기능을 씁니다. 이름 규칙: Docs/README.md
    /// </summary>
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
            Debug.LogError($"[UI] {panel.name}에 '{name}' ({typeof(T).Name})가 없습니다. 이름 규칙: Docs/README.md", panel);
            return null;
        }

        /// <summary>버튼 아래 첫 Text에 글자를 넣습니다 (버튼 글자 오브젝트 이름은 상관없음).</summary>
        public static void SetLabel(Button button, string text)
        {
            if (button == null) return;
            var label = button.GetComponentInChildren<Text>(true);
            if (label != null) label.text = text;
        }

        public static void SetPlaceholder(InputField field, string text)
        {
            if (field != null && field.placeholder is Text placeholder) placeholder.text = text;
        }

        /// <summary>
        /// 지금 씬에 EventSystem이 없으면 만들어 돌려줍니다 (있으면 null). 전투 씬처럼 EventSystem이 없는 씬에 팝업·결과 화면을 띄울 때 씁니다.
        /// 만든 것은 지금 씬 소유라 씬과 함께 사라집니다. 더 필요 없으면 쓰는 쪽이 지웁니다.
        /// </summary>
        public static GameObject EnsureEventSystem() =>
            EventSystem.current != null ? null : new GameObject("N3 UI EventSystem", typeof(EventSystem), typeof(InputSystemUIInputModule));
    }

    /// <summary>
    /// 화면(패널) 공통 부모. 프리팹 안 오브젝트는 Find(이름)로 찾고, 같은 씬의 다른 패널로는 Open&lt;T&gt;()로 넘어갑니다.
    /// 겉모습(색·글꼴·크기·배치)은 프리팹이 정하고 코드는 값과 동작만 다룹니다. 화면 글자는 문구표(Content/n3.v1.TextTable)에서 넣습니다.
    /// </summary>
    public abstract class UiPanel : MonoBehaviour
    {
        protected T Find<T>(string name) where T : Component => Panels.Child<T>(this, name);

        /// <summary>같은 씬의 T 패널을 켜고 이 패널을 끕니다. 없으면 null.</summary>
        protected T Open<T>() where T : Component => Panels.Show<T>(this);
    }
}
