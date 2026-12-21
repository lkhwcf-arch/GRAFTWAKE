using System;
using System.IO;
using UnityEngine;
using UnityEngine.UI;
using static N3.Client.UI.Panels;

namespace N3.Client.Settings
{
    [Serializable]
    public sealed class SettingsData
    {
        public int version = 1;
        public DisplayData display = new();
        public AudioData audio = new();
    }

    [Serializable]
    public sealed class DisplayData 
    { 
        public int width, height; 
        public FullScreenMode screenMode = FullScreenMode.FullScreenWindow;
        public float brightness; 
    }

    [Serializable] 
    public sealed class AudioData 
    {
        public float master = 50, bgm = 50, sfx = 50;
        public bool masterMuted, bgmMuted, sfxMuted; 
    }

    [Serializable] 
    public sealed class SettingsTuning 
    {
        public float maxBoostDb = 6, brightnessMin = -0.5f, brightnessMax = 1f; 
    }

    [Serializable] 
    sealed class SettingsDefinition 
    {
        public SettingsData defaults = new();
        public SettingsTuning tuning = new(); 
    }

    public class GameSettings
    {
        static string FilePath =>
#if UNITY_EDITOR
    Path.GetFullPath(Path.Combine(Application.dataPath, "..", "UserSettings", "N3Settings", "gamesettings.json"));
#else
    Path.Combine(Application.persistentDataPath, "gamesettings.json");
#endif
        static SettingsData _current;
        static SettingsDefinition _definition;
        static string _editSnapshot;

        public static SettingsData Current { get { if (_current == null) Load(); return _current; } }
        public static SettingsTuning Tuning { get { if (_current == null) Load(); return _definition.tuning; } }
        public static event Action Changed;

        static void Load()
        {
            var asset = Resources.Load<TextAsset>("GameSettings/DefaultSettings");
            if (asset == null) throw new InvalidOperationException("기본 설정이 없습니다: Resources/GameSettings/DefaultSettings.json");
            _definition = JsonUtility.FromJson<SettingsDefinition>(asset.text);
            _current = JsonUtility.FromJson<SettingsDefinition>(asset.text).defaults;
            try { if (File.Exists(FilePath)) JsonUtility.FromJsonOverwrite(File.ReadAllText(FilePath), _current); }
            catch (Exception e) { Debug.LogWarning($"[Settings] 저장 파일을 읽지 못해 기본값을 씁니다: {e.Message}"); }
        }

        public static void Save()
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
            var tmp = FilePath + ".tmp";
            File.WriteAllText(tmp, JsonUtility.ToJson(Current, true));
            if (File.Exists(FilePath)) File.Replace(tmp, FilePath, null); else File.Move(tmp, FilePath);
        }

        public static string Snapshot() => JsonUtility.ToJson(Current);
        public static void Restore(string snapshot) { JsonUtility.FromJsonOverwrite(snapshot, Current); NotifyChanged(); }

        //인게임 설정처럽 탭이 여러개 일 때 탭이 전환되어도 스냅샷(조정중이지만 저장되지 않은 값)을 저장함
        public static void BeginEdit() { _editSnapshot ??= Snapshot(); }              // 이미 편집 중이면 그대로
        public static void ApplyEdit() { Save(); _editSnapshot = Snapshot(); }          // 저장, 새 기준
        public static void CancelEdit()
        {
            if (_editSnapshot != null) Restore(_editSnapshot);
            _editSnapshot = null;
        }

        public static void NotifyChanged() => Changed?.Invoke();
    }
}
