using System;
using N3.Client.UI;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

namespace N3.Client.Settings
{
    /// <summary>
    /// 설정 창 사운드 탭 (SoundTab 프리팹). 행 Master·Music·Effects·UIVolume(RangeRow)의 Slider를 SoundSettings에 잇습니다.
    /// 만들 때 저장된 값을 슬라이더와 숫자(Value)에 넣고, 슬라이더를 움직이면 바로 SoundSettings.Set으로 반영합니다 (저장은 [적용]에서).
    /// 수명: 생성자에서 슬라이더 리스너를 맺고 Dispose에서 끊습니다. SettingsWindow가 만들고 지웁니다.
    /// </summary>
    sealed class SoundPage : IDisposable
    {
        static readonly (string row, SoundSettings.Channel channel)[] Rows =
        {
            ("Master", SoundSettings.Channel.Master),
            ("Music", SoundSettings.Channel.Music),
            ("Effects", SoundSettings.Channel.Effects),
            ("UIVolume", SoundSettings.Channel.Ui),
        };

        readonly Slider[] _sliders = new Slider[Rows.Length];
        readonly Text[] _values = new Text[Rows.Length];
        readonly UnityAction<float>[] _moved = new UnityAction<float>[Rows.Length];

        public SoundPage(Component page)
        {
            for (var i = 0; i < Rows.Length; i++)
            {
                var row = Panels.Child<RectTransform>(page, Rows[i].row);
                if (row == null) continue;
                _sliders[i] = Panels.Child<Slider>(row, "Slider");
                _values[i] = Panels.Child<Text>(row, "Value");
                if (_sliders[i] == null) continue;
                _sliders[i].minValue = 0f;
                _sliders[i].maxValue = SoundSettings.Max;
                _sliders[i].wholeNumbers = true;
                var index = i;
                _moved[i] = value => OnMoved(index, value);
                _sliders[i].onValueChanged.AddListener(_moved[i]);
            }
            Refresh();
        }

        /// <summary>저장된(또는 되돌린) 값을 슬라이더·숫자에 다시 넣습니다. 슬라이더 리스너는 부르지 않습니다.</summary>
        public void Refresh()
        {
            for (var i = 0; i < Rows.Length; i++)
            {
                if (_sliders[i] == null) continue;
                var value = SoundSettings.Get(Rows[i].channel);
                _sliders[i].SetValueWithoutNotify(value);
                ShowValue(i, value);
            }
        }

        void OnMoved(int index, float value)
        {
            var volume = Mathf.RoundToInt(value);
            SoundSettings.Set(Rows[index].channel, volume);
            ShowValue(index, volume);
        }

        void ShowValue(int index, int value)
        {
            if (_values[index] != null) _values[index].text = value.ToString();
        }

        public void Dispose()
        {
            for (var i = 0; i < Rows.Length; i++)
                if (_sliders[i] != null) _sliders[i].onValueChanged.RemoveListener(_moved[i]);
        }
    }
}
