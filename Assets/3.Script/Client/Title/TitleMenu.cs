using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using static N3.Client.UI.Panels;

namespace N3.Client.Title
{
    public class TitleMenu : MonoBehaviour
    {
        [Header("버튼")]
        Button startButton, tutorialButton, settingsButton, quitButton;

        private void Awake()
        {
            startButton = Child<Button>(this, "StartButton");
            tutorialButton = Child<Button>(this, "TutorialButton");
            settingsButton = Child<Button>(this, "SettingButton");
            quitButton = Child<Button>(this, "CloseButton");

            startButton.onClick.AddListener(OnStart);
            quitButton.onClick.AddListener(OnQuit);
        }

        private void OnDestroy()
        {
            startButton.onClick.RemoveListener(OnStart);
            quitButton.onClick.RemoveListener(OnQuit);
        }

        private void OnStart()
        {
            Show<Auth.LoginPanel>(this);
            gameObject.SetActive(false);
        }

        private void OnTutorial()
        {

        }

        private void OnSettings()
        {

        }

        private void OnQuit()
        {
#if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false;
#else
        Application.Quit();
#endif
        }
    }

}