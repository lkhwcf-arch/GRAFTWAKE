using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

public class TitleMenu : MonoBehaviour
{
    [Header("버튼")]
    [SerializeField] private Button startButton;
    [SerializeField] private Button tutorialButton;
    [SerializeField] private Button settingsButton;
    [SerializeField] private Button quitButton;

    private void Awake()
    {
        quitButton.onClick.AddListener(OnQuit);
    }

    private void OnDestroy()
    {
        quitButton.onClick.RemoveListener(OnQuit);
    }

    private void OnStart()
    {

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
