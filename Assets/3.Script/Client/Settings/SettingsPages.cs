using System;
using UnityEngine;

namespace N3.Client.Settings
{
    /// <summary>여러 설정 탭을 묶어 전환합니다. 탭이 하나뿐인 곳(인게임)에는 필요 없습니다.</summary>
    public sealed class SettingsPages : MonoBehaviour
    {
        public event Action Closed;

        readonly SettingsEditSession _session = new(); // 탭들이 함께 씀: 탭을 전환해도 처음 연 시점이 기준
        SettingsFrame[] _frames;

        void Awake()
        {
            _frames = GetComponentsInChildren<SettingsFrame>(true);
            foreach (var frame in _frames)
            {
                frame.JoinPages(_session);
                frame.PageRequested += Show;
                frame.Closed += OnFrameClosed;
            }
        }

        // 열린 채로 씬이 바뀌면 적용하지 않은 값을 되돌림
        void OnDestroy()
        {
            foreach (var frame in _frames)
            {
                if (frame == null) continue;
                frame.PageRequested -= Show;
                frame.Closed -= OnFrameClosed;
            }
            _session.Cancel();
        }

        public void Open(SettingsPage first = SettingsPage.Screen)
        {
            gameObject.SetActive(true); // 꺼져 있었다면 여기서 Awake가 먼저 돌아 탭 목록이 채워짐
            Show(first);
        }

        void Show(SettingsPage page)
        {
            // 전부 끈 다음 켬: 이미 켜져 있던 탭도 OnEnable이 다시 돌아 탭 버튼 상태가 맞춰짐
            foreach (var f in _frames) f.gameObject.SetActive(false);
            foreach (var f in _frames)
                if (f.GetComponent<ISettingsPage>().Page == page) f.gameObject.SetActive(true);
        }

        void OnFrameClosed() => Closed?.Invoke();
    }
}
