using UnityEngine;
using UnityEngine.Audio;

namespace N3.Client.Settings
{
    /// <summary>
    /// 설정의 볼륨 값을 AudioMixer에 적용합니다. 게임 시작 시 한 번, 이후 설정이 바뀔 때마다.
    /// Login 씬의 오브젝트에 붙이고, 씬이 바뀌어도 남도록 DontDestroyOnLoad로 둡니다.
    /// 다른 컴포넌트의 Start보다 먼저 돌아서, BgmPlaylist가 첫 곡을 틀기 전에 볼륨이 들어갑니다.
    /// </summary>

    //볼륨 조절의 경우 (AudioMixer.SetFloat) float값만 받으므로 모든 값을 float로 쓸 수 밖에 없음
    [DefaultExecutionOrder(-1000)]
    public sealed class AudioSettingsApplier : MonoBehaviour
    {
        static readonly private float minSound = -80f;

        static AudioSettingsApplier Applier;

        void Awake()
        {
            if (Applier != null && Applier != this)
            {
                Destroy(gameObject);
                return;
            }
            Applier = this;
            DontDestroyOnLoad(gameObject);
        }
        void OnDestroy()
        {
            if (Applier == this) Applier = null;
        }

        // Awake에서는 AudioMixer.SetFloat가 적용되지 않는 경우가 있어 Start에서 처음 적용
        void Start() => Apply();

        void OnEnable() => GameSettings.Changed += Apply;
        void OnDisable() => GameSettings.Changed -= Apply;

        void Apply()
        {
            var mixer = GameAudio.Mixer;
            if (mixer == null) return;

            var a = GameSettings.Current.audio;
            var boost = GameSettings.Tuning.maxBoostDecibel;
            Set(mixer, "MasterVolume", a.master, boost);
            Set(mixer, "BgmVolume", a.bgm, boost);
            Set(mixer, "SfxVolume", a.sfx, boost);
        }

        void Set(AudioMixer mixer, string param, ChannelData channel, float maxBoostDecibel)
        {
            var db = channel.muted ? minSound : ToDecibel(channel.volume, maxBoostDecibel);
            if (!mixer.SetFloat(param, db)) Debug.LogWarning($"[Audio] Exposed Parameter '{param}'가 없습니다.", this);
        }

        /// <summary>
        /// 슬라이더 0~100 → dB. 0~50은 원래 소리 대비 비율을 dB로(50 = 0dB, 25 ≈ -6dB), 50~100은 0~maxBoostDecibel를 고르게.
        /// 상태 없는 계산이라 static.
        /// </summary>
        static float ToDecibel(float slider, float maxBoostDecibel)
        {
            if (slider < 1f) return minSound; // Mixer 최저값 = 무음. Log10(0)은 음의 무한대라 여기서 끊음
            if (slider <= 50f) return Mathf.Log10(slider / 50f) * 20f;
            return maxBoostDecibel * (slider - 50f) / 50f;
        }
    }
}