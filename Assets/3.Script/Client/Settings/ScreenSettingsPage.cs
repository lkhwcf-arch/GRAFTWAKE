using System;
using UnityEngine;
using UnityEngine.UI;
using static N3.Client.UI.Panels;

namespace N3.Client.Settings
{
    public class ScreenSettingsPage : MonoBehaviour, ISettingsPage
    {
        public SettingsPage Page => SettingsPage.Screen;
        Action _refresh;

        void Awake()
        {
            BindBrightness(Child<RectTransform>(this, "BrightnessSettings"));
        }

        void OnEnable() => _refresh?.Invoke();

        void BindBrightness(Component row)
        {
            var slider = Child<Slider>(row, "Slider");
            slider.wholeNumbers = false; // SettingsSlide 기본은 정수 0~100
            slider.minValue = GameSettings.Tuning.brightnessMin;
            slider.maxValue = GameSettings.Tuning.brightnessMax;
            slider.onValueChanged.AddListener(v => { GameSettings.Current.display.brightness = v; GameSettings.NotifyChanged(); });
            _refresh += () => slider.SetValueWithoutNotify(GameSettings.Current.display.brightness);
        }
    }
}
