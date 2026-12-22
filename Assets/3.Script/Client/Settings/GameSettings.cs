using System;
using System.IO;
using UnityEngine;

namespace N3.Client.Settings
{
    [Serializable]
    public sealed class SettingsData
    {
        public DisplayData display = new();
        public AudioData audio = new();
    }

    [Serializable]
    public sealed class DisplayData 
    { 
        public float brightness; // Post Exposure 보정값 (아트 값에 더함)
    }

    [Serializable]
    public sealed class AudioData
    {
        public ChannelData master = new(), bgm = new(), sfx = new();
    }

    [Serializable]
    public sealed class ChannelData
    {
        public float volume = 50;
        public bool muted;
    }

    [Serializable] 
    public sealed class SettingsTuning 
    {
        public float maxBoostDecibel = 6, brightnessMin = -0.5f, brightnessMax = 1.5f; 
    }

    [Serializable] 
    sealed class SettingsDefinition 
    {
        public SettingsData defaults = new();
        public SettingsTuning tuning = new(); 
    }

    /// <summary>
    /// 게임 전체에 하나뿐인 설정값과 저장. 어느 씬에서든, 씬에 오브젝트가 없어도 같은 값을 읽어야 해서 static입니다.
    /// 설정창의 편집(되돌리기 기준)은 여기 두지 않고 SettingsEditSession이 맡습니다.
    /// </summary>
    public static class GameSettings
    {
        const string DefaultsPath = "GameSettings/DefaultSettings";
        static string FilePath =>
#if UNITY_EDITOR
    Path.GetFullPath(Path.Combine(Application.dataPath, "..", "UserSettings", "N3Settings", "gamesettings.json"));
#else
    Path.Combine(Application.persistentDataPath, "gamesettings.json");
#endif
        static SettingsData _current; //불러온 값
        static SettingsTuning _tuning;

        public static SettingsData Current { get { Load(); return _current; } }
        public static SettingsTuning Tuning { get { Load(); return _tuning; } }

        public static event Action Changed;

        public static void NotifyChanged() => Changed?.Invoke();

        static void Load()
        {
            if (_current != null) return;

            var asset = Resources.Load<TextAsset>(DefaultsPath);
            if (asset == null) throw new InvalidOperationException($"기본 설정이 없습니다: Resources/{DefaultsPath}");

            var definition = JsonUtility.FromJson<SettingsDefinition>(asset.text);
            _tuning = definition.tuning;
            _current = definition.defaults; // 기본값 되돌리기를 만들 때는 기본값과 다른 객체(복사본)로 바꿔야 함

            try
            {
                if (File.Exists(FilePath)) JsonUtility.FromJsonOverwrite(File.ReadAllText(FilePath), _current);
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[Settings] 저장 파일을 읽지 못해 기본값을 씁니다: {e.Message}");
            }

            ClampVol(_current.audio.master);
            ClampVol(_current.audio.bgm);
            ClampVol(_current.audio.sfx);
        }

        static void ClampVol(ChannelData channel) => channel.volume = Mathf.Clamp(channel.volume, 0f, 100f);

        public static void Save()
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
            var tmp = FilePath + ".tmp";
            File.WriteAllText(tmp, JsonUtility.ToJson(Current, true));
            if (File.Exists(FilePath)) File.Replace(tmp, FilePath, null);
            else File.Move(tmp, FilePath);
        }
    }
}
