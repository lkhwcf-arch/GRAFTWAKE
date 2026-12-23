using System;
using N3.Client.UI;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace N3.Client.Settings
{
    /// <summary>
    /// 설정 창 (Assets/Resources/UI/SettingsWindow.prefab, 부품 프리팹은 Assets/2.Model/Prefabs/UI/Settings).
    /// 여는 쪽이 Open(부모)으로 만들고, [ESC] 돌아가기(Back) 버튼이나 Esc 키로 닫으면 스스로 지워지며 Closed를 알립니다.
    /// 값은 슬라이더를 움직이는 즉시 반영됩니다. [적용](Apply)은 저장하고, [ESC] 돌아가기는 저장하지 않은 변경을 되돌린 뒤 닫습니다.
    /// 지금은 사운드 탭만 켜 두었습니다 (SoundPage). 다른 탭 버튼은 프리팹에서 꺼 둠.
    /// 위 탭을 누르면 그 탭의 내용 페이지만 켭니다.
    /// - 탭 버튼(GameplayButton·DisplayButton·SoundButton·ControlsButton)은 Toggle이고, TabBar의 ToggleGroup이 하나만 켜 둡니다.
    /// - 내용 페이지는 Content 아래 GameplayTab·DisplayTab·SoundTab·ControlsTab입니다. 같은 순서로 짝지어집니다.
    /// - 처음에는 프리팹에서 켜 둔 탭(게임플레이)의 페이지를 보여 줍니다.
    /// 수명: 탭·돌아가기·적용 리스너, Esc 키 동작, SoundPage는 Prepare(Awake)에서 맺고 OnDestroy에서 끊습니다. Esc는 창이 켜져 있는 동안만 켭니다.
    /// </summary>
    public sealed class SettingsWindow : UiPanel
    {
        internal enum Page { Gameplay, Display, Sound, Controls }

        const string PrefabPath = "UI/SettingsWindow";
        static readonly string[] Names = Enum.GetNames(typeof(Page));

        /// <summary>창이 닫혀 지워질 때 한 번 알립니다.</summary>
        public event Action Closed;

        readonly Toggle[] _tabs = new Toggle[Names.Length];
        readonly GameObject[] _pages = new GameObject[Names.Length];
        readonly UnityAction<bool>[] _changed = new UnityAction<bool>[Names.Length]; // 탭 i에 맺은 리스너 (OnDestroy에서 끊음)
        Button _back, _apply;
        SoundPage _sound;
        InputAction _cancelKey;
        bool _prepared, _closed;

        /// <summary>parent(보통 화면의 Canvas) 맨 위에 창을 만듭니다. 프리팹이 없으면 null.</summary>
        public static SettingsWindow Open(Transform parent)
        {
            var prefab = Resources.Load<SettingsWindow>(PrefabPath);
            if (prefab == null)
            {
                Debug.LogError($"[UI] 설정 창 프리팹이 없습니다: Resources/{PrefabPath}");
                return null;
            }
            var window = Instantiate(prefab, parent, false);
            window.name = prefab.name;
            return window;
        }

        void Awake() => Prepare();

        /// <summary>탭·페이지·돌아가기를 찾아 잇습니다. Awake가 부르고, 에디터 테스트는 직접 부릅니다 (한 번만 실행).</summary>
        internal void Prepare()
        {
            if (_prepared) return;
            _prepared = true;
            var shown = 0;
            for (var i = 0; i < Names.Length; i++)
            {
                _tabs[i] = Find<Toggle>(Names[i] + "Button");
                _pages[i] = Find<RectTransform>(Names[i] + "Tab").gameObject;
                var page = i;
                _changed[i] = on => { if (on) ShowPage(page); };
                _tabs[i].onValueChanged.AddListener(_changed[i]);
                if (_tabs[i].isOn) shown = i;
            }
            ShowPage(shown);

            _sound = new SoundPage(_pages[(int)Page.Sound].transform);
            _back = Find<Button>("Back");
            if (_back != null) _back.onClick.AddListener(Cancel);
            _apply = Find<Button>("Apply");
            if (_apply != null) _apply.onClick.AddListener(Apply);
            _cancelKey = new InputAction("SettingsCancel", InputActionType.Button, "<Keyboard>/escape");
            _cancelKey.performed += OnCancelKey;
        }

        // Esc는 창이 보이는 동안만: 버튼형 동작은 켜진 뒤 새로 누른 키에만 반응해, 창을 연 키 입력으로 바로 닫히지 않습니다
        void OnEnable() => _cancelKey?.Enable();
        void OnDisable() => _cancelKey?.Disable();

        void OnDestroy()
        {
            for (var i = 0; i < _tabs.Length; i++)
                if (_tabs[i] != null) _tabs[i].onValueChanged.RemoveListener(_changed[i]);
            if (_back != null) _back.onClick.RemoveListener(Cancel);
            if (_apply != null) _apply.onClick.RemoveListener(Apply);
            _sound?.Dispose();
            if (_cancelKey != null)
            {
                _cancelKey.performed -= OnCancelKey;
                _cancelKey.Dispose();
            }
            Closed = null;
        }

        void OnCancelKey(InputAction.CallbackContext _) => Cancel();

        // [적용]: 지금 값(이미 반영 중)을 저장합니다. 창은 열어 둡니다
        void Apply() => SoundSettings.Save();

        // [ESC] 돌아가기: 저장하지 않은 변경을 되돌린 뒤 닫습니다
        void Cancel()
        {
            if (_closed) return;
            SoundSettings.Revert();
            Close();
        }

        /// <summary>창을 닫아 지우고 Closed를 알립니다. 버튼과 Esc가 같은 프레임에 들어와도 한 번만.</summary>
        public void Close()
        {
            if (_closed) return;
            _closed = true;
            var closed = Closed;
            Closed = null;
            Destroy(gameObject);
            closed?.Invoke();
        }

        /// <summary>page 탭을 켭니다. 다른 탭은 ToggleGroup이 끄고, 켜진 탭의 리스너가 페이지를 바꿉니다.</summary>
        internal void Select(Page page) => _tabs[(int)page].isOn = true;

        void ShowPage(int page)
        {
            for (var i = 0; i < _pages.Length; i++) _pages[i].SetActive(i == page);
        }
    }
}
