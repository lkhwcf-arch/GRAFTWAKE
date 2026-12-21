using UnityEngine;
using UnityEngine.Audio;

namespace N3.Client.Settings
{
    /// <summary>AudioMixer를 찾아 그룹과 볼륨을 다룹니다. Mixer 위치: Assets/8.Audio/Resources/GraftwakeMixer.mixer</summary>
    public static class GameAudio
    {
        const string MixerPath = "GraftwakeMixer"; // Resources 기준, 확장자 없이

        static AudioMixer _mixer;

        public static AudioMixer Mixer
        {
            get
            {
                if (_mixer != null) return _mixer;
                _mixer = Resources.Load<AudioMixer>(MixerPath);
                if (_mixer == null) Debug.LogError($"[Audio] Mixer가 없습니다: Resources/{MixerPath}");
                return _mixer;
            }
        }

        /// <summary>Exposed Parameter에 dB 값을 넣습니다.</summary>
        public static void SetVolume(string param, float db)
        {
            if (Mixer != null && !Mixer.SetFloat(param, db))
                Debug.LogWarning($"[Audio] Exposed Parameter '{param}'가 없습니다.");
        }

        /// <summary>Mixer 그룹을 찾습니다. 예: "Master/BGM"</summary>
        public static AudioMixerGroup Group(string path)
        {
            if (Mixer == null) return null;
            var found = Mixer.FindMatchingGroups(path);
            if (found.Length == 0) Debug.LogError($"[Audio] Mixer에 '{path}' 그룹이 없습니다.");
            return found.Length > 0 ? found[0] : null;
        }
    }
}