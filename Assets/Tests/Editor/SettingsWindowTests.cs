using N3.Client.Settings;
using N3.Client.UI;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

namespace N3.Client.Tests
{
    /// <summary>설정 창: 탭을 누르면 그 탭의 내용 페이지만 켜짐. 지금은 사운드 탭만 보임.</summary>
    public sealed class SettingsWindowTests
    {
        static readonly string[] Pages = { "GameplayTab", "DisplayTab", "SoundTab", "ControlsTab" };

        [Test]
        public void OnlySoundTab_IsShown_ForNow()
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Resources/UI/SettingsWindow.prefab");
            Assert.IsNotNull(prefab, "SettingsWindow 프리팹을 가져오지 못함");
            var root = Object.Instantiate(prefab);
            try
            {
                var window = root.GetComponent<SettingsWindow>();
                Assert.IsNotNull(window, "프리팹 루트에 SettingsWindow가 붙어 있어야 함");
                window.Prepare();
                string Shown()
                {
                    string shown = null;
                    foreach (var page in Pages)
                        if (Panels.Child<RectTransform>(window, page).gameObject.activeSelf)
                        {
                            Assert.IsNull(shown, "페이지는 하나만 켜짐");
                            shown = page;
                        }
                    return shown;
                }

                Assert.AreEqual("SoundTab", Shown(), "지금은 사운드 탭만 씀");
                foreach (var tab in new[] { "GameplayButton", "DisplayButton", "ControlsButton" })
                    Assert.IsFalse(Panels.Child<Toggle>(window, tab).gameObject.activeSelf, tab + ": 꺼 둠");
                Assert.IsTrue(Panels.Child<Toggle>(window, "SoundButton").isOn);

                window.Select(SettingsWindow.Page.Controls); // 꺼 둔 탭도 코드로는 전환됨 (나중에 다시 켤 때 그대로 씀)
                Assert.AreEqual("ControlsTab", Shown());
            }
            finally { Object.DestroyImmediate(root); }
        }

        // PlayerPrefs의 실제 음량 설정을 건드리므로 테스트 전 값을 저장해 두고 끝나면 되돌립니다
        static readonly string[] SoundKeys = { "n3.sound.master", "n3.sound.music", "n3.sound.effects", "n3.sound.ui" };

        static void KeepSoundPrefs(System.Action test)
        {
            var had = new bool[SoundKeys.Length];
            var old = new int[SoundKeys.Length];
            for (var i = 0; i < SoundKeys.Length; i++)
            {
                had[i] = PlayerPrefs.HasKey(SoundKeys[i]);
                old[i] = PlayerPrefs.GetInt(SoundKeys[i]);
            }
            try { test(); }
            finally
            {
                for (var i = 0; i < SoundKeys.Length; i++)
                    if (had[i]) PlayerPrefs.SetInt(SoundKeys[i], old[i]);
                    else PlayerPrefs.DeleteKey(SoundKeys[i]);
                SoundSettings.Revert();
            }
        }

        [Test]
        public void SoundSettings_SetAppliesAtOnce_RevertRestoresSaved_SaveKeeps() => KeepSoundPrefs(() =>
        {
            foreach (var key in SoundKeys) PlayerPrefs.DeleteKey(key);
            SoundSettings.Revert();
            Assert.AreEqual(1f, SoundSettings.MusicScale, 0.0001f, "처음 값 100: 지금 소리 크기 그대로");

            var changed = 0;
            void Count() => changed++;
            SoundSettings.Changed += Count;
            try
            {
                SoundSettings.Set(SoundSettings.Channel.Music, 50);
                SoundSettings.Set(SoundSettings.Channel.Master, 80);
                Assert.AreEqual(2, changed, "바꿀 때마다 알림");
                Assert.AreEqual(0.4f, SoundSettings.MusicScale, 0.0001f, "전체 × 배경 음악");

                SoundSettings.Revert();
                Assert.AreEqual(100, SoundSettings.Get(SoundSettings.Channel.Music), "저장 안 한 변경은 되돌림");

                SoundSettings.Set(SoundSettings.Channel.Effects, 30);
                SoundSettings.Save();
                SoundSettings.Revert();
                Assert.AreEqual(30, SoundSettings.Get(SoundSettings.Channel.Effects), "저장한 값은 남음");

                SoundSettings.Set(SoundSettings.Channel.Ui, 150);
                Assert.AreEqual(100, SoundSettings.Get(SoundSettings.Channel.Ui), "0~100으로 자름");
            }
            finally { SoundSettings.Changed -= Count; }
        });

        [Test]
        public void SoundSlider_ShowsSavedValue_AndAppliesWhenMoved() => KeepSoundPrefs(() =>
        {
            foreach (var key in SoundKeys) PlayerPrefs.DeleteKey(key);
            PlayerPrefs.SetInt("n3.sound.music", 40);
            SoundSettings.Revert();

            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Resources/UI/SettingsWindow.prefab");
            var root = Object.Instantiate(prefab);
            try
            {
                var window = root.GetComponent<SettingsWindow>();
                window.Prepare();
                var music = Panels.Child<RectTransform>(window, "Music");
                var slider = Panels.Child<Slider>(music, "Slider");
                var value = Panels.Child<Text>(music, "Value");
                Assert.AreEqual(40f, slider.value, "저장된 값으로 시작 (프리팹 자리값 아님)");
                Assert.AreEqual("40", value.text);

                slider.value = 75f; // 슬라이더를 움직인 것과 같음
                Assert.AreEqual(75, SoundSettings.Get(SoundSettings.Channel.Music), "바로 반영");
                Assert.AreEqual("75", value.text);
            }
            finally { Object.DestroyImmediate(root); }
        });
    }
}
