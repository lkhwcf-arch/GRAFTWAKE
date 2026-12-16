using System.Linq;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Graftwake.Art
{
    public sealed class LiftSkyBlend : MonoBehaviour
    {
        private static readonly int Descend = Animator.StringToHash("Descend");
        private Animator lift;
        private Material source;
        private Material blend;
        private Material destination;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void Register()
        {
            SceneManager.sceneLoaded -= Connect;
            SceneManager.sceneLoaded += Connect;
        }

        private static void Connect(Scene scene, LoadSceneMode mode)
        {
            if (scene.name != "Stage1_Casting_Cathedral" || scene != SceneManager.GetActiveScene()) return;
            var animator = scene.GetRootGameObjects()
                .SelectMany(root => root.GetComponentsInChildren<Animator>(true))
                .FirstOrDefault(candidate => candidate.runtimeAnimatorController &&
                    candidate.runtimeAnimatorController.name == "Stage12_Lift");
            if (!animator || animator.GetComponent<LiftSkyBlend>()) return;
            var effect = animator.gameObject.AddComponent<LiftSkyBlend>();
            effect.lift = animator;
        }

        private void LateUpdate()
        {
            if (!lift || !lift.isInitialized) return;
            var state = lift.GetCurrentAnimatorStateInfo(0);
            if (state.shortNameHash != Descend) return;
            if (!blend && !Prepare()) return;
            var t = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(state.normalizedTime));
            blend.SetFloat("_Travel", t);
        }

        private bool Prepare()
        {
            source = RenderSettings.skybox;
            destination = Resources.Load<Material>("GW_Stage2_ArrivalSky");
            if (!source || !destination || !source.HasProperty("_Travel")) return false;
            blend = new Material(source);
            blend.SetTexture("_NextA", destination.GetTexture("_SkyA"));
            blend.SetTexture("_NextB", destination.GetTexture("_SkyB"));
            blend.SetFloat("_NextMix", destination.GetFloat("_Mix"));
            blend.SetColor("_NextTint", destination.GetColor("_Tint"));
            blend.SetFloat("_NextExposure", destination.GetFloat("_Exposure"));
            RenderSettings.skybox = blend;
            return true;
        }

        private void OnDestroy()
        {
            if (!blend) return;
            if (RenderSettings.skybox == blend) RenderSettings.skybox = source;
            Destroy(blend);
        }
    }
}
