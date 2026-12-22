using System;
using UnityEngine;
using UnityEngine.UI;
using N3.Client.UI;

namespace N3.Client.Settings
{
    public class ScreenSettingsPage : UiPanel, ISettingsPage
    {
        public SettingsPage Page => SettingsPage.Screen;

        Slider _brightness;

        void Awake()
        {
            _brightness = Panels.Child<Slider>(Find<RectTransform>("BrightnessSettings"), "Slider");
            _brightness.wholeNumbers = false; // SettingsSlide 기본은 정수 0~100
            _brightness.minValue = GameSettings.Tuning.brightnessMin;
            _brightness.maxValue = GameSettings.Tuning.brightnessMax;
            _brightness.onValueChanged.AddListener(OnBrightness);
        }

        void OnDestroy()
        {
            if (_brightness != null) _brightness.onValueChanged.RemoveListener(OnBrightness);
        }

        void OnEnable() => _brightness.SetValueWithoutNotify(GameSettings.Current.display.brightness);


        void OnBrightness(float value)
        {
            GameSettings.Current.display.brightness = value;
            GameSettings.NotifyChanged();
        }
    }
}
