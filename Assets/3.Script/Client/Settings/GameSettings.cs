using System;
using System.IO;
using UnityEngine;
using UnityEngine.UI;
using static N3.Client.UI.Panels;

namespace N3.Client.Settings
{
    [System.Serializable]
    public sealed class SettingsData
    {
        public int version = 1;
        public AudioData audio = new();
    }

    [System.Serializable]
    public sealed class AudioData
    {
        public float master = 50, bgm = 50, sfx = 50; // 50 = 사운드 작업 기준
        public bool muted;
    }

    [System.Serializable]
    public sealed class SettingsTuning
    {
        public float maxBoostDb = 6;
    }

    [System.Serializable]
    sealed class SettingsDefinition   // 기본값 파일의 모양
    {
        public SettingsData defaults = new();
        public SettingsTuning tuning = new();
    }

    public class GameSettings : MonoBehaviour
    {
        static string FilePath =>
#if UNITY_EDITOR
    Path.GetFullPath(Path.Combine(Application.dataPath, "..", "UserSettings", "N3Settings", "gamesettings.json"));
#else
    Path.Combine(Application.persistentDataPath, "gamesettings.json");
#endif
        static SettingsData _current;
        static SettingsDefinition _definition;

        public static SettingsData Current { get { if (_current == null) Load(); return _current; } }
        public static SettingsTuning Tuning { get { if (_current == null) Load(); return _definition.tuning; } }
        public static event Action Changed;

        private Image screenTab, soundTab;

        private Slider masterVol, bgmVol, sfxVol;
        private Toggle masterMute, bgmMute, sfxMute;

        private void Awake()
        {
            screenTab = Child<Image>(this, "ScreenTab");
            soundTab = Child<Image>(this, "SoundTab");

            masterVol = Child<Slider>(this, "MasterSlider");
            bgmVol = Child<Slider>(this, "BGMSlider");
            sfxVol = Child<Slider>(this, "SFXSlider");

            masterMute = Child<Toggle>(this, "MasterMute");
            bgmMute = Child<Toggle>(this, "BGMMute");
            sfxMute = Child<Toggle>(this, "SFXMute");
        }

        public static void Load()
        {
            var asset = Resources.Load<TextAsset>("Settings/DefaultSettings");
            if (asset == null) throw new InvalidOperationException("기본 설정이 없습니다: Resources/Settings/DefaultSettings.json");

            _definition = JsonUtility.FromJson<SettingsDefinition>(asset.text);
            _current = JsonUtility.FromJson<SettingsDefinition>(asset.text).defaults; // 기본값과 다른 객체

            try
            {
                if (File.Exists(FilePath))
                    JsonUtility.FromJsonOverwrite(File.ReadAllText(FilePath), Current); // 저장된 필드만 덮어씀
            }
            catch (Exception e) { Debug.LogWarning($"[Settings] 저장 파일을 읽지 못해 기본값을 씁니다: {e.Message}"); }
        }
    }
}
