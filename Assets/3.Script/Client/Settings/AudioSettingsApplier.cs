using UnityEngine;

namespace N3.Client.Settings
{
    /// <summary>설정의 볼륨 값을 AudioMixer에 적용합니다. 게임 시작 시 한 번, 이후 설정이 바뀔 때마다.</summary>
    static class AudioSettingsApplier
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Init()
        {
            GameSettings.Changed += Apply;
            Apply(); // 설정창을 열지 않아도 저장된 값 적용
        }

        static void Apply()
        {
            var a = GameSettings.Current.audio;
            var boost = GameSettings.Tuning.maxBoostDb;
            GameAudio.SetVolume("MasterVolume", a.masterMuted ? -80f : ToDb(a.master, boost));
            GameAudio.SetVolume("BgmVolume", a.bgmMuted ? -80f : ToDb(a.bgm, boost));
            GameAudio.SetVolume("SfxVolume", a.sfxMuted ? -80f : ToDb(a.sfx, boost));
        }

        /// <summary>슬라이더 0~100 → dB. 50이 사운드 작업 기준(0dB)</summary>
        static float ToDb(float slider, float maxBoostDb)
        {
            if (slider <= 0.01f) return -80f;
            if (slider <= 50f) return Mathf.Log10(slider / 50f) * 20f;
            return Mathf.Lerp(0f, maxBoostDb, (slider - 50f) / 50f);
        }
    }
}
