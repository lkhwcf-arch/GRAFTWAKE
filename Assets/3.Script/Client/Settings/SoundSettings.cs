using System;
using UnityEngine;

namespace N3.Client.Settings
{
    /// <summary>
    /// 음량 설정 (0~100, 처음 값 100). 설정 창 사운드 탭이 바꾸고, 소리를 내는 쪽(BgmPlaylist 등)이 읽습니다.
    /// - Set: 바로 반영(Changed 알림)하지만 저장하지 않습니다. 슬라이더를 움직이는 동안 쓰는 값입니다.
    /// - Save: 지금 값을 PlayerPrefs에 저장합니다 ([적용]).
    /// - Revert: 저장된 값으로 되돌립니다 ([ESC] 돌아가기).
    /// 전역(static)인 이유: 앱 전체가 같이 읽는 설정 데이터라 씬·화면과 수명이 같지 않습니다 (Docs/UI_STRUCTURE.md 9장 기준).
    /// 실제 음량 = 각 소리의 기본 음량 × Master × 채널. 효과음·UI 소리는 아직 없어 값만 저장합니다.
    /// </summary>
    public static class SoundSettings
    {
        public enum Channel { Master, Music, Effects, Ui }

        public const int Max = 100;
        static readonly string[] Keys = { "n3.sound.master", "n3.sound.music", "n3.sound.effects", "n3.sound.ui" };
        static readonly int[] Values = new int[Keys.Length];
        static bool _loaded;

        /// <summary>음량이 바뀌었을 때 (Set·Revert). 구독한 쪽은 자기 수명이 끝날 때 해제합니다.</summary>
        public static event Action Changed;

        public static int Get(Channel channel)
        {
            Load();
            return Values[(int)channel];
        }

        public static void Set(Channel channel, int value)
        {
            Load();
            value = Mathf.Clamp(value, 0, Max);
            if (Values[(int)channel] == value) return;
            Values[(int)channel] = value;
            Changed?.Invoke();
        }

        public static void Save()
        {
            Load();
            for (var i = 0; i < Keys.Length; i++) PlayerPrefs.SetInt(Keys[i], Values[i]);
            PlayerPrefs.Save();
        }

        public static void Revert()
        {
            _loaded = false;
            Load();
            Changed?.Invoke();
        }

        /// <summary>배경 음악에 곱할 배율 (0~1) = Master × Music.</summary>
        public static float MusicScale => Scale(Channel.Music);
        /// <summary>효과음에 곱할 배율 (0~1) = Master × Effects.</summary>
        public static float EffectsScale => Scale(Channel.Effects);
        /// <summary>UI 소리에 곱할 배율 (0~1) = Master × Ui.</summary>
        public static float UiScale => Scale(Channel.Ui);

        static float Scale(Channel channel) => Get(Channel.Master) / (float)Max * (Get(channel) / (float)Max);

        static void Load()
        {
            if (_loaded) return;
            _loaded = true;
            for (var i = 0; i < Keys.Length; i++) Values[i] = Mathf.Clamp(PlayerPrefs.GetInt(Keys[i], Max), 0, Max);
        }
    }
}
