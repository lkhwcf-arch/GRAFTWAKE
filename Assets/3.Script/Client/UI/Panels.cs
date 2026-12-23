using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Events;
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
        /// <summary>코드가 실행 중에 만드는 화면 프리팹이 있는 곳 (Assets/Resources/UI). 씬에 놓는 화면과 부품은 Assets/2.Model/Prefabs/UI.</summary>
        const string PrefabFolder = "UI/";

        /// <summary>Resources/UI/{name} 프리팹을 불러옵니다. 없으면 오류 로그를 남기고 null.</summary>
        public static T LoadPrefab<T>(string name) where T : Object
        {
            var prefab = Resources.Load<T>(PrefabFolder + name);
            if (prefab == null) Debug.LogError($"[UI] 프리팹이 없습니다: Assets/Resources/{PrefabFolder}{name}.prefab");
            return prefab;
        }

        /// <summary>씬에 있는 T 패널(꺼져 있어도 찾음)을 준비시킨 뒤 켜고 from 패널을 끕니다.</summary>
        public static T Show<T>(Component from) where T : Component
        {
            var panel = Object.FindAnyObjectByType<T>(FindObjectsInactive.Include);
            if (panel == null)
            {
                Debug.LogWarning($"[UI] 씬에 {typeof(T).Name} 프리팹이 없습니다.");
                return null;
            }
            if (panel is UiPanel ui) ui.Prepare(); // 켜기 전에 준비 (켜짐 처리 OnShown이 준비된 값을 씀)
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
    ///
    /// 준비는 명시적으로: 화면 코드는 Awake·OnEnable·OnDisable·OnDestroy를 직접 쓰지 않고 아래 단계만 덮어씁니다.
    /// - OnPrepare: 한 번만. 자기 자식 찾기, 버튼 연결(Bind), 자기 키 동작 만들기. 다른 화면·오브젝트 상태는 읽지 않습니다.
    /// - OnShown / OnHidden: 켜질 때마다 / 꺼질 때마다.
    /// - OnRelease: 지워질 때. Bind로 연결한 버튼은 여기 오기 전에 부모가 끊습니다. 그 밖에 맺은 것만 끊습니다.
    /// 누가 Prepare를 부르나: 화면을 여는 쪽이 켜기 전에 부릅니다 (Panels.Show, SettingsWindow.Open 등).
    /// 씬에 처음부터 켜져 있는 화면(LoginPanel·LobbyPanel)이나 만들자마자 켜지는 화면은 여는 쪽이 부를 틈이 없어,
    /// 켜질 때(OnEnable) 아직 준비 전이면 부모가 부릅니다. 어느 쪽이든 OnShown 전에 꼭 한 번 준비됩니다.
    /// </summary>
    public abstract class UiPanel : MonoBehaviour
    {
        readonly List<(Button button, UnityAction action)> _bound = new List<(Button, UnityAction)>();
        bool _prepared;

        protected T Find<T>(string name) where T : Component => Panels.Child<T>(this, name);

        /// <summary>같은 씬의 T 패널을 켜고 이 패널을 끕니다. 없으면 null.</summary>
        protected T Open<T>() where T : Component => Panels.Show<T>(this);

        /// <summary>화면을 준비합니다 (자식 찾기·버튼 연결). 켜기 전에 여는 쪽이 부릅니다. 두 번째부터는 아무것도 안 함.</summary>
        public void Prepare()
        {
            if (_prepared) return;
            _prepared = true;
            OnPrepare();
        }

        protected virtual void OnPrepare() { }
        protected virtual void OnShown() { }
        protected virtual void OnHidden() { }
        protected virtual void OnRelease() { }

        /// <summary>이름이 name인 버튼을 찾아 onClick을 연결합니다. 해제는 지워질 때 부모가 합니다. 없으면 null (오류 로그).</summary>
        protected Button Bind(string name, UnityAction onClick)
        {
            var button = Find<Button>(name);
            Bind(button, onClick);
            return button;
        }

        /// <summary>button에 onClick을 연결합니다 (실행 중에 만든 버튼도). 해제는 지워질 때 부모가 합니다.</summary>
        protected void Bind(Button button, UnityAction onClick)
        {
            if (button == null) return;
            button.onClick.AddListener(onClick);
            _bound.Add((button, onClick));
        }

        // 아래 셋은 화면 코드가 같은 이름으로 다시 쓰면 컴파일 경고(숨김)가 나도록 protected로 둡니다. 덮어쓰지 말고 On… 단계를 쓰세요.
        protected void OnEnable()
        {
            Prepare(); // 여는 쪽이 이미 불렀으면 아무것도 안 함
            OnShown();
        }

        protected void OnDisable() => OnHidden();

        protected void OnDestroy()
        {
            foreach (var (button, action) in _bound)
                if (button != null) button.onClick.RemoveListener(action);
            _bound.Clear();
            if (_prepared) OnRelease();
        }
    }
}
