using System.Linq;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.InputSystem;

namespace N3.Client.Stage
{
    public sealed class StageLiftRoute : MonoBehaviour
    {
        private string destination;
        private Transform platform;
        private Renderer[] platformMeshes; // 처음 한 번만 찾음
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

        private const string DepartureLift = "2-2 to 3-1 | Departure"; // 2-3 이 생겨 2-3 뒤로 옮김. 물체 이름은 그대로
        private const string PlatformName = "Moving Elevator Platform";

        private static void Install(Scene scene, LoadSceneMode mode)
        {
            bool fromTwo = scene.name == "Stage2_Perfusion_Hall";
            if (!fromTwo && scene.name != "Stage3_Neural_Severance") return;
            var roots = scene.GetRootGameObjects();
            // 2→3은 씬에 배치된 2-3 뒤 출발 리프트를 그대로 사용 (새로 만들지 않음, 도착 리프트는 건드리지 않음)
            var platform = fromTwo ? FindDeparturePlatform(roots) : SpawnFreightLift(scene, roots);
            if (!platform)
            {
                if (fromTwo) Debug.LogWarning($"[StageLiftRoute] '{DepartureLift}/{PlatformName}'을 찾지 못했습니다: {scene.path}");
                return;
            }
            var route = platform.parent.gameObject.AddComponent<StageLiftRoute>();
            route.destination = fromTwo ? "Stage3_Neural_Severance" : "Stage4_Extraction_Field";
            route.platform = platform;
            route.view = roots.SelectMany(r => r.GetComponentsInChildren<Camera>()).FirstOrDefault(c => c.enabled);
            if (platform.GetComponentInChildren<Collider>()) return;
            var bounds = route.PlatformBounds();
            var floor = platform.gameObject.AddComponent<BoxCollider>();
            var size = platform.InverseTransformVector(bounds.size);
            floor.size = new Vector3(Mathf.Abs(size.x), .16f, Mathf.Abs(size.z));
            floor.center = platform.InverseTransformPoint(bounds.center);
        }

        private static Transform FindDeparturePlatform(GameObject[] roots) =>
            roots.SelectMany(r => r.GetComponentsInChildren<Transform>())
                .FirstOrDefault(t => t.name == DepartureLift)?.Find(PlatformName);

        private static Transform SpawnFreightLift(Scene scene, GameObject[] roots)
        {
            const string marker = "Freight elevator | Wear deck";
            var decks = roots.SelectMany(r => r.GetComponentsInChildren<MeshRenderer>())
                .Where(r => r.name.Contains(marker)).ToArray();
            var prefab = Resources.Load<GameObject>("GW_RouteLift");
            if (!prefab || decks.Length == 0) return null;
            Bounds deck = decks[0].bounds;
            foreach (var mesh in decks.Skip(1)) deck.Encapsulate(mesh.bounds);
            var lift = Instantiate(prefab);
            SceneManager.MoveGameObjectToScene(lift, scene);
            lift.name = "Lift to Extraction Field";
            var platform = lift.transform.Find(PlatformName);
            if (!platform) { Destroy(lift); return null; }
            foreach (Transform child in lift.transform)
                if (child != platform) child.gameObject.SetActive(false);
            var liftBounds = Encapsulate(platform.GetComponentsInChildren<Renderer>());
            bool alongZ = deck.size.z >= deck.size.x;
            Vector3 direction = alongZ ? Vector3.forward : Vector3.right;
            if (Vector3.Dot(deck.center, direction) < 0) direction = -direction;
            float halfDeck = alongZ ? deck.extents.z : deck.extents.x;
            float halfLift = alongZ ? liftBounds.extents.z : liftBounds.extents.x;
            Vector3 center = deck.center + direction * (halfDeck + halfLift - .08f);
            center.y = deck.max.y;
            lift.transform.position += center - new Vector3(liftBounds.center.x, liftBounds.max.y, liftBounds.center.z);
            return platform;
        }

        private Bounds PlatformBounds()
        {
            if (platformMeshes == null) platformMeshes = platform.GetComponentsInChildren<Renderer>();
            return Encapsulate(platformMeshes);
        }

        private static Bounds Encapsulate(Renderer[] meshes)
        {
            Bounds bounds = meshes[0].bounds;
            for (int i = 1; i < meshes.Length; i++) bounds.Encapsulate(meshes[i].bounds);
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
                travelSky = SkyTravel.Blend(departureSky, arrival);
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
                if (travelSky) travelSky.SetFloat(SkyTravel.Travel, descent);
                return;
            }

            travelling = false;
            if (travelSky) travelSky.SetFloat(SkyTravel.Travel, 1f);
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
