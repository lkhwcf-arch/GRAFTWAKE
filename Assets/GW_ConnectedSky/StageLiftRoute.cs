using System.Linq;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.InputSystem;

namespace Graftwake.Art
{
    public sealed class StageLiftRoute : MonoBehaviour
    {
        private string destination;
        private Transform platform;
        private Camera view;
        private Material departureSky, travelSky;
        private Transform rider;
        private bool travelling;
        private double started;
        private Vector3 start, subject, cameraStart, cameraOffset, riderStart;
        private Quaternion cameraRotation;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void Register()
        {
            SceneManager.sceneLoaded -= Install;
            SceneManager.sceneLoaded += Install;
        }

        private static void Install(Scene scene, LoadSceneMode mode)
        {
            bool fromTwo = scene.name == "Stage2_Perfusion_Hall";
            if (!fromTwo && scene.name != "Stage3_Neural_Severance") return;
            string marker = fromTwo ? "Ribbed departure bridge" : "Freight elevator | Wear deck";
            var decks = scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<MeshRenderer>())
                .Where(r => r.name.Contains(marker)).ToArray();
            var prefab = Resources.Load<GameObject>("GW_RouteLift");
            if (!prefab || decks.Length == 0) return;
            Bounds deck = decks[0].bounds;
            foreach (var mesh in decks.Skip(1)) deck.Encapsulate(mesh.bounds);
            var lift = Instantiate(prefab);
            SceneManager.MoveGameObjectToScene(lift, scene);
            lift.name = fromTwo ? "Lift to Neural Severance" : "Lift to Extraction Field";
            var route = lift.AddComponent<StageLiftRoute>();
            route.destination = fromTwo ? "Stage3_Neural_Severance" : "Stage4_Extraction_Field";
            route.platform = lift.transform.Find("Moving Elevator Platform");
            if (!route.platform) { Destroy(lift); return; }
            foreach (Transform child in lift.transform)
                if (child != route.platform) child.gameObject.SetActive(false);
            route.view = scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<Camera>())
                .FirstOrDefault(c => c.enabled);
            var liftBounds = route.PlatformBounds();
            bool alongZ = deck.size.z >= deck.size.x;
            Vector3 direction = alongZ ? Vector3.forward : Vector3.right;
            if (Vector3.Dot(deck.center, direction) < 0) direction = -direction;
            float halfDeck = alongZ ? deck.extents.z : deck.extents.x;
            float halfLift = alongZ ? liftBounds.extents.z : liftBounds.extents.x;
            Vector3 center = deck.center + direction * (halfDeck + halfLift - .08f);
            center.y = deck.max.y;
            lift.transform.position += center - new Vector3(liftBounds.center.x, liftBounds.max.y, liftBounds.center.z);
            if (!route.platform.GetComponentInChildren<Collider>())
            {
                var floor = route.platform.gameObject.AddComponent<BoxCollider>();
                var size = route.platform.InverseTransformVector(liftBounds.size);
                floor.size = new Vector3(Mathf.Abs(size.x), .16f, Mathf.Abs(size.z));
                floor.center = route.platform.InverseTransformPoint(route.PlatformBounds().center);
            }
        }

        private Bounds PlatformBounds()
        {
            var meshes = platform.GetComponentsInChildren<Renderer>();
            Bounds bounds = meshes[0].bounds;
            foreach (var mesh in meshes.Skip(1)) bounds.Encapsulate(mesh.bounds);
            return bounds;
        }

        private void Update()
        {
            if (travelling || Keyboard.current == null || !Keyboard.current.eKey.wasPressedThisFrame) return;
            var player = GameObject.FindWithTag("Player");
            if (player && (player.transform.position - PlatformBounds().center).sqrMagnitude > 16f) return;
            rider = player ? player.transform : null;
            BeginTrip();
        }

        public void BeginTrip()
        {
            if (travelling) return;
            if (!view) view = Camera.main;
            if (!view) { Debug.LogError("Lift scene has no active camera.", this); return; }
#if !UNITY_EDITOR
            if (!Application.CanStreamedLevelBeLoaded(destination))
            {
                Debug.LogWarning("Lift destination is missing from the build: " + destination, this);
                return;
            }
#endif
            PrepareTravel();
        }

        private void PrepareTravel()
        {
            travelling = true;
            departureSky = RenderSettings.skybox;
            string materialName = destination == "Stage3_Neural_Severance" ? "GW_Stage3_ArrivalSky" : "GW_Stage4_ArrivalSky";
            var arrival = Resources.Load<Material>(materialName);
            if (departureSky && arrival)
            {
                travelSky = new Material(departureSky);
                travelSky.SetTexture("_NextA", arrival.GetTexture("_SkyA"));
                travelSky.SetTexture("_NextB", arrival.GetTexture("_SkyB"));
                travelSky.SetColor("_NextTint", arrival.GetColor("_Tint"));
                travelSky.SetFloat("_NextMix", arrival.GetFloat("_Mix"));
                travelSky.SetFloat("_NextExposure", arrival.GetFloat("_Exposure"));
                RenderSettings.skybox = travelSky;
            }

            start = platform.position;
            subject = PlatformBounds().center;
            cameraStart = view.transform.position;
            cameraRotation = view.transform.rotation;
            cameraOffset = -view.transform.forward * 58f;
            riderStart = rider ? rider.position : Vector3.zero;
            started = Time.realtimeSinceStartupAsDouble;
            Debug.Log("Lift started: " + destination, this);
        }

        private void LateUpdate()
        {
            if (!travelling) return;
            float elapsed = (float)(Time.realtimeSinceStartupAsDouble - started);
            if (elapsed < 4.5f)
            {
                float approach = Mathf.SmoothStep(0, 1, Mathf.Clamp01(elapsed / .65f));
                float descent = Mathf.SmoothStep(0, 1, Mathf.InverseLerp(.65f, 4f, elapsed));
                var delta = Vector3.down * (6f * descent);
                platform.position = start + delta;
                if (rider) rider.position = riderStart + delta;
                view.transform.SetPositionAndRotation(Vector3.Lerp(cameraStart, subject + cameraOffset, approach) + delta, cameraRotation);
                if (travelSky) travelSky.SetFloat("_Travel", descent);
                return;
            }

            travelling = false;
            if (travelSky) travelSky.SetFloat("_Travel", 1f);
#if UNITY_EDITOR
            UnityEditor.SceneManagement.EditorSceneManager.LoadSceneInPlayMode(
                "Assets/1.Scene/" + destination + ".unity",
                new LoadSceneParameters(LoadSceneMode.Single));
#else
            SceneManager.LoadScene(destination);
#endif
        }

        private void OnDestroy()
        {
            if (!travelSky) return;
            if (RenderSettings.skybox == travelSky) RenderSettings.skybox = departureSky;
            Destroy(travelSky);
        }
    }
}
