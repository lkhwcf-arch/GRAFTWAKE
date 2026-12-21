using System;
using UnityEngine;

namespace N3.Client.Settings
{
    /// <summary>여러 설정 탭을 묶어 전환합니다. 탭이 하나뿐인 곳(인게임)에는 필요 없습니다.</summary>
    public sealed class SettingsPages : MonoBehaviour
    {
        public event Action Closed;
        SettingsFrame[] _frames;

        void Awake()
        {
            _frames = GetComponentsInChildren<SettingsFrame>(true);
            foreach (var f in _frames)
            {
                f.HasSiblings = _frames.Length > 1;
                f.PageRequested += Show;
                f.Closed += () => Closed?.Invoke();
            }
        }

        public void Open(SettingsPage first = SettingsPage.Screen) => Show(first);

        void Show(SettingsPage page)
        {
            foreach (var f in _frames) f.gameObject.SetActive(f.GetComponent<ISettingsPage>().Page == page);
        }
    }
}
