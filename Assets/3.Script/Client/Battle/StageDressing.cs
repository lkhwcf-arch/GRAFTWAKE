using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace N3.Client.Battle
{
    /// <summary>
    /// Stage1 1-1 화면 꾸밈 (클라이언트만): 다음 방(1-2) 모습 숨김, 심연 안개 위 열기.
    /// 씬은 Walk 로 한 번만 훑고, 다음 방 뿌리(NextAreaRoots)는 기억해 두었다가 다시 숨길 때(F5 다시 시작) 재사용합니다.
    /// </summary>
    static class StageDressing
    {
        const string HazeName = "GW_Stage1_HeatHaze", MistName = "GW_Stage1_AbyssMist";
        const float HazeLift = 0.9f; // 심연 안개 평면 위. 바닥(덱)보다 낮아 바닥이 있는 곳에서는 가려짐
        static readonly string[] NextArea = { "GW_Stage1_1_2", "GW_Stage1_1_2_to_2_1_Lift", "GW_FX_1_2" };
        static readonly string[] PlayScenes = { "Stage1_Casting_Cathedral", "Stage2_Perfusion_Hall", "Stage3_Neural_Severance", "Stage4_Extraction_Field" };
        const string EnvironmentFolder = "GW_Environment/";
        static readonly List<Transform> Buffer = new List<Transform>();
        static readonly List<Renderer> Renderers = new List<Renderer>();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void HookEnvironment()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded; // 도메인 리로드 꺼짐에서도 한 번만
            SceneManager.sceneLoaded += OnSceneLoaded;
        }

        static void OnSceneLoaded(Scene scene, LoadSceneMode mode) => Environment(scene);

        /// <summary>플레이 씬에 Resources/GW_Environment/{씬 이름} 환경 효과를 원점에 하나만 둡니다. 이미 있거나 리소스가 없으면 그대로. 씬과 함께 사라짐.</summary>
        internal static GameObject Environment(Scene scene)
        {
            if (!scene.IsValid() || System.Array.IndexOf(PlayScenes, scene.name) < 0) return null;
            foreach (var root in scene.GetRootGameObjects())
                if (root.name == scene.name) return root;
            var prefab = Resources.Load<GameObject>(EnvironmentFolder + scene.name);
            if (!prefab) return null;
            var go = Object.Instantiate(prefab, Vector3.zero, Quaternion.identity);
            go.name = scene.name; // "(Clone)" 없이: 중복 검사 이름
            SceneManager.MoveGameObjectToScene(go, scene);
            return go;
        }

        /// <summary>씬의 모든 Transform (inactive: 꺼진 것 포함).</summary>
        internal static Transform[] Walk(Scene scene, bool inactive = true)
        {
            var all = new List<Transform>();
            foreach (var root in scene.GetRootGameObjects())
            {
                root.GetComponentsInChildren(inactive, Buffer);
                all.AddRange(Buffer);
            }
            Buffer.Clear();
            return all.ToArray();
        }

        /// <summary>켜져 있는 첫 물체 (Walk 의 결과에서). 없으면 null.</summary>
        internal static Transform FindActive(Transform[] all, string name) =>
            System.Array.Find(all, t => t && t.name == name && t.gameObject.activeInHierarchy);

        internal static Transform[] NextAreaRoots(Transform[] all) =>
            System.Array.FindAll(all, t => t && System.Array.IndexOf(NextArea, t.name) >= 0);

        /// <summary>다음 방의 모습만 숨겨 hidden 에 더합니다. 콜라이더·로직·enabled 는 그대로 (forceRenderingOff). 원래 숨겨 둔 것·이미 숨긴 것은 건드리지 않음.</summary>
        internal static List<Renderer> Hide(Transform[] roots, List<Renderer> hidden = null)
        {
            hidden ??= new List<Renderer>();
            foreach (var root in roots)
            {
                if (!root) continue; // 씬 정리로 사라짐
                root.GetComponentsInChildren(true, Renderers);
                foreach (var r in Renderers)
                {
                    if (r.forceRenderingOff) continue; // 겹친 뿌리(1-2 안의 리프트)도 여기서 한 번만
                    r.forceRenderingOff = true;
                    hidden.Add(r);
                }
            }
            Renderers.Clear();
            return hidden;
        }

        /// <summary>Hide 로 숨긴 것을 되돌립니다. 여러 번 불러도 됨.</summary>
        internal static void Show(List<Renderer> hidden)
        {
            if (hidden == null) return;
            foreach (var r in hidden)
                if (r) r.forceRenderingOff = false;
            hidden.Clear();
        }

        /// <summary>심연 안개 평면 위에 열기 평면 하나 (씬에 하나만, 다시 불러도 안전). 안개가 없는 씬이면 생략.</summary>
        internal static void Haze(Transform[] all)
        {
            var mist = FindActive(all, MistName);
            var shader = Shader.Find("GRAFTWAKE/Heat Haze");
            if (FindActive(all, HazeName) || !mist || !shader || !mist.TryGetComponent(out MeshFilter filter)) return;
            var go = new GameObject(HazeName, typeof(MeshFilter), typeof(MeshRenderer)) { layer = mist.gameObject.layer };
            SceneManager.MoveGameObjectToScene(go, mist.gameObject.scene); // 씬을 다시 열면 같이 사라짐
            go.transform.SetPositionAndRotation(mist.position + Vector3.up * HazeLift, mist.rotation);
            go.transform.localScale = mist.lossyScale;
            go.GetComponent<MeshFilter>().sharedMesh = filter.sharedMesh;
            var renderer = go.GetComponent<MeshRenderer>();
            renderer.sharedMaterial = new Material(shader);
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
        }
    }
}
