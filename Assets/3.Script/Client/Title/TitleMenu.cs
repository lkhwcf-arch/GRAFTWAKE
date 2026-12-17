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

        // 로비 패널은 Lobby 씬에 있으므로 패널 전환이 아니라 씬을 옮깁니다.
        private void OnStart() => Flow.SceneFlow.ToLobby();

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