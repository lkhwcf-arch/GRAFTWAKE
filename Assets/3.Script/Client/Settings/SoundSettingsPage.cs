using System;
using UnityEngine;
using UnityEngine.UI;
using N3.Client.UI;

namespace N3.Client.Settings
{
    public sealed class SoundSettingsPage : UiPanel, ISettingsPage
    {
        public SettingsPage Page => SettingsPage.Sound;
        VolumeRow[] _rows;

        void Awake()
        {
            _rows = new[]
            {
                new VolumeRow(this, "MasterVol", a => a.master),
                new VolumeRow(this, "BGMVol", a => a.bgm),
                new VolumeRow(this, "SFXVol", a => a.sfx),
            };
        }

        void OnDestroy()
        {
            foreach (var row in _rows) row.Dispose();
        }

        void OnEnable()
        {
            foreach (var row in _rows) row.Refresh();
        }

        sealed class VolumeRow : IDisposable
        {
            readonly Func<AudioData, ChannelData> _channel;
            readonly Slider _slider;
            readonly Toggle _mute;

            ChannelData Channel => _channel(GameSettings.Current.audio);

            public VolumeRow(Component page, string rowName, Func<AudioData, ChannelData> channel)
            {
                _channel = channel;
                var row = Panels.Child<RectTransform>(page, rowName);
                _slider = Panels.Child<Slider>(row, "Slider");
                _mute = Panels.Child<Toggle>(row, "Mute");
                _slider.onValueChanged.AddListener(OnVolume);
                _mute.onValueChanged.AddListener(OnMute);
            }

            public void Dispose()
            {
                if (_slider != null) _slider.onValueChanged.RemoveListener(OnVolume);
                if (_mute != null) _mute.onValueChanged.RemoveListener(OnMute);
            }

            /// <summary>설정값 → UI. WithoutNotify: 채우는 동안 다시 값을 쓰지 않게</summary>
            public void Refresh()
            {
                _slider.SetValueWithoutNotify(Channel.volume);
                _mute.SetIsOnWithoutNotify(Channel.muted);
            }

            void OnVolume(float value) { Channel.volume = value; GameSettings.NotifyChanged(); }
            void OnMute(bool on) { Channel.muted = on; GameSettings.NotifyChanged(); }
        }
    }
}
