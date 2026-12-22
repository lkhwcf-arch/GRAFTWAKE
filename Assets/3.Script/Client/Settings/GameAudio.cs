using UnityEngine;
using UnityEngine.Audio;

namespace N3.Client.Settings
{
    /// <summary>
    /// AudioMixer와 그룹을 찾아 줍니다. Mixer 위치: Assets/8.Audio/Resources/GraftwakeMixer.mixer
    /// 게임 전체에 Mixer 에셋이 하나뿐이고, BGM·효과음 코드가 씬 연결 없이 그룹을 얻어오게 하기 위해서 static입니다.
    /// </summary>
    public static class GameAudio
    {
        const string MixerPath = "GraftwakeMixer"; // Resources 기준, 확장자 없이

        public static AudioMixer Mixer
        {
            get
            {
                AudioMixer mixer = Resources.Load<AudioMixer>(MixerPath);
                if (mixer == null) Debug.LogError($"[Audio] Mixer가 없습니다: Resources/{MixerPath}");
                return mixer;
            }
        }

        /// <summary>
        /// Mixer 안의 그룹 경로("Master/BGM")로 그룹을 찾습니다. 하위 그룹도 함께 나오므로 경로 자체인 맨 앞을 씁니다.
        /// 없으면 null: AudioSource는 Mixer를 거치지 않고 소리를 내므로 소리가 끊기지는 않습니다.
        /// </summary>
        public static AudioMixerGroup Group(string path)
        {
            var mixer = Mixer;
            if (mixer == null) return null;
            var found = mixer.FindMatchingGroups(path);
            if (found.Length == 0)
            {
                Debug.LogError($"[Audio] Mixer에 '{path}' 그룹이 없습니다.");
                return null;
            }
            return found[0];
        }
    }
}