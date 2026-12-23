using UnityEngine;
using UnityEngine.VFX;
using UnityEngine.SceneManagement;

namespace N3.Client.Testing
{
    public sealed class ImpactReview : MonoBehaviour
    {
        private VisualEffect[] effects;
        private float replayAt;

        private void Start()
        {
            effects = FindObjectsByType<VisualEffect>(FindObjectsSortMode.None);
            replayAt = Time.unscaledTime + 2f;
        }

        private void Update()
        {
            if (Time.unscaledTime >= replayAt) Replay();
        }

        private void Replay()
        {
            foreach (var effect in effects) effect.Reinit();
            replayAt = Time.unscaledTime + 2f;
        }

        private void OnGUI()
        {
            float width = Screen.width / 3f;
            for (int i = 0; i < 3; i++)
                GUI.Label(new Rect(width * i + width * .39f, Screen.height * .63f, width, 26),
                    i == 0 ? "Creature" : i == 1 ? "Stone" : "Metal");
            if (GUI.Button(new Rect(Screen.width * .5f - 60f, Screen.height * .8f, 120, 32), "Replay")) Replay();
        }
    }
}
