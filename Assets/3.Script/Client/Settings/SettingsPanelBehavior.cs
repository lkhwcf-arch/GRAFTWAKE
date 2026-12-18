using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using static N3.Client.UI.Panels;

namespace N3.Client.Settings
{
    public class SettingsPanelBehavior : MonoBehaviour
    {
        private Image screenTab;
        private Image soundTab;

        private List<Image> tabs;
        private List<Button> closeSetting;
        private List<Button> toScreenTab;
        private List<Button> toSoundTab;
        private void Awake()
        {
            screenTab = Child<Image>(this, "ScreenTab");
            soundTab = Child<Image>(this, "SoundTab");

            closeSetting = new List<Button>();
            toScreenTab = new List<Button>();
            toSoundTab = new List<Button>();

            tabs.Add(screenTab);
            tabs.Add(soundTab);

            foreach (Image t in tabs)
            {
                Button closeButton = Child<Button>(t, "ClosePanel");
                closeButton.onClick.AddListener(CloseTabs);

                Button changeButton = Child<Button>(t, "ScreenSLabel");
                toScreenTab.Add(changeButton);
                changeButton.onClick.AddListener(() => OpenTab(screenTab));

                Button soundButton = Child<Button>(t, "SoundSLabel");
                toSoundTab.Add(soundButton);
                changeButton.onClick.AddListener(() => OpenTab(soundTab));
            }                
        }

        private void OnEnable()
        {
            //값 불러오기
            //ApplyText();
            OpenTab(screenTab);
        }

        private void ApplyText()
        {
            //텍스트 값 연결
        }

        private void CloseTabs() => gameObject.SetActive(false);

        private void OpenTab(Image tab)
        {
            foreach (Image t in tabs)
            {
                t.gameObject.SetActive(false);
            }

            tab.gameObject.SetActive(true);
        }

    }
}
