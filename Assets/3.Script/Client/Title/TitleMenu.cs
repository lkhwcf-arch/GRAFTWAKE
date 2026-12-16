using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using static N3.Client.UI.Panels;

namespace N3.Client.Title
{
    public class TitleMenu : MonoBehaviour
    {
        [Header("버튼")]
        Button startButton, tutorialButton, settingsButton, logOutButton;

        private void Awake()
        {
            startButton = Child<Button>(this, "StartButton");
            tutorialButton = Child<Button>(this, "TutorialButton");
            settingsButton = Child<Button>(this, "SettingButton");
            logOutButton = Child<Button>(this, "LogoutButton");

            startButton.onClick.AddListener(OnStart);
            logOutButton.onClick.AddListener(OnLogout);
        }

        private void OnDestroy()
        {
            startButton.onClick.RemoveListener(OnStart);
            logOutButton.onClick.RemoveListener(OnLogout);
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

        private void OnLogout()
        {
            Show<Auth.LoginPanel>(this);
            gameObject.SetActive(false);
        }
    }

}