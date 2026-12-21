using System;
using UnityEngine;
using UnityEngine.UI;
using static N3.Client.UI.Panels;

namespace N3.Client.Settings
{
    public sealed class SoundSettingsPage : MonoBehaviour, ISettingsPage
    {
        public SettingsPage Page => SettingsPage.Sound;
        Action _refresh;

        void Awake()
        {
            BindVolume("MasterVol", a => a.master, (a, v) => a.master = v, a => a.masterMuted, (a, v) => a.masterMuted = v);
            BindVolume("BGMVol", a => a.bgm, (a, v) => a.bgm = v, a => a.bgmMuted, (a, v) => a.bgmMuted = v);
            BindVolume("SFXVol", a => a.sfx, (a, v) => a.sfx = v, a => a.sfxMuted, (a, v) => a.sfxMuted = v);
        }

        void OnEnable() => _refresh?.Invoke();

        void BindVolume(string rowName, Func<AudioData, float> get, Action<AudioData, float> set,
                    Func<AudioData, bool> getMute, Action<AudioData, bool> setMute)
        {
            var row = Child<RectTransform>(this, rowName);
            var slider = Child<Slider>(row, "Slider");
            var mute = Child<Toggle>(row, "Mute");
            slider.onValueChanged.AddListener(v => { set(GameSettings.Current.audio, v); GameSettings.NotifyChanged(); });
            mute.onValueChanged.AddListener(on => { setMute(GameSettings.Current.audio, on); GameSettings.NotifyChanged(); });
            _refresh += () =>
            {
                slider.SetValueWithoutNotify(get(GameSettings.Current.audio));
                mute.SetIsOnWithoutNotify(getMute(GameSettings.Current.audio));
            };
        }
    }
}
