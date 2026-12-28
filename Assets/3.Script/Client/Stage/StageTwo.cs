using System;
using N3.Client.Battle;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.SceneManagement;

namespace N3.Client.Stage
{
    /// <summary>
    /// 1-2 에서 승강기로 내려온 2스테이지 도착 준비 (1인 테스트·LAN). 씬에는 플레이어·전투 카메라·다리 충돌이 없어 여기서 한 번 놓습니다:
    /// 전투 조작 묶음(BattleAssets.battleRig: Stage1 의 플레이어와 카메라), 도착 승강기·다리 바닥, 2-1 둘레 투명 벽.
    /// 2-1 은 +Z 로 나아가 카메라를 1-2(-Z)와 앞뒤로 뒤집어 놓습니다. 승강기를 타는 동안 같은 만큼 돌려(LiftRide) 씬이 바뀌어도 구도가 이어집니다.
    /// shortcut: 2-1 웨이브·스폰 데이터가 없어 도착해 움직이고 쏘는 데까지, 데이터가 오면 전투를 이어 붙임. 구조물 충돌도 그때.
    /// </summary>
    static class StageTwo
    {
        internal const string ScenePath = "Assets/1.Scene/Stage2_Perfusion_Hall.unity", SceneName = "Stage2_Perfusion_Hall";
        internal const float CameraTurn = 90f; // 1-2 카메라(225도)에서 2-1 카메라(315도)까지
        const string GroundName = "Stage2 Arrival Collision";

        /// <summary>2-1 바닥. center.y 가 바닥 높이입니다.</summary>
        internal static readonly Bounds Arena = new Bounds(Vector3.zero, new Vector3(34f, 2f, 30f));

        /// <summary>플레이어 번호(1, 2)별로 도착 승강기에 서는 바닥 위치.</summary>
        internal static Vector3 PlayerStart(int playerId) => new Vector3(playerId == 1 ? -0.8f : 0.8f, 0f, -26.35f);

        internal static bool Is(Scene scene) => scene.name == SceneName;

        /// <summary>도착 준비. 이미 했으면 그 플레이어를 돌려줍니다. 묶음이 없으면 예외.</summary>
        internal static Transform Install(Scene scene, int playerId = 1)
        {
            var roots = scene.GetRootGameObjects();
            for (int i = 0; i < roots.Length; i++)
                if (roots[i].name == GroundName) return FindPlayer(roots);
            var rigPrefab = BattleAssets.Get.battleRig;
            if (!rigPrefab) throw new InvalidOperationException("BattleAssets.battleRig 이 비어 있습니다.");

            for (int i = 0; i < roots.Length; i++)
            {
                var cameras = roots[i].GetComponentsInChildren<Camera>(true);
                for (int c = 0; c < cameras.Length; c++) cameras[c].gameObject.SetActive(false); // 검수용 고정 카메라
                var parts = roots[i].GetComponentsInChildren<Transform>(true);
                for (int p = 0; p < parts.Length; p++)
                {
                    // 검수용 반복 재생(바닥·문·안내 글). 플레이 어셈블리 밖이라 이름으로 찾음
                    if (parts[p].GetComponent("PerfusionHallPreview") is MonoBehaviour preview) preview.enabled = false;
                    // 도착 쪽 입구 문은 열어 둠 (문짝 폭만큼 벽 속으로)
                    if (parts[p].name.StartsWith("S2 Entry | ", StringComparison.Ordinal) && parts[p].name.Contains("sliding leaf") && parts[p].position.z < 0f)
                        parts[p].position += Vector3.right * (parts[p].name.Contains("Left") ? -2.3f : 2.3f);
                }
            }
            Ground(scene);

            var rig = UnityEngine.Object.Instantiate(rigPrefab);
            rig.name = rigPrefab.name;
            SceneManager.MoveGameObjectToScene(rig, scene);
            var body = rig.GetComponentInChildren<CharacterController>();
            body.tag = "Player"; // StageLiftRoute(2-2 → 3-1)가 승강기 가까이에 있을 때만 E 를 받게
            var enabled = body.enabled;
            body.enabled = false; // 켜진 채로 옮기면 다음 Move 가 예전 자리에서 시작함
            body.transform.position = PlayerStart(playerId) + Vector3.up * (Lan.LanPlayer.Height * 0.5f + 0.03f);
            body.enabled = enabled;
            Turn(rig.GetComponentInChildren<PositionConstraint>(), CameraTurn);
            return body.transform;
        }

        static Transform FindPlayer(GameObject[] roots)
        {
            for (int i = 0; i < roots.Length; i++)
                if (roots[i].name == BattleAssets.Get.battleRig.name) return roots[i].GetComponentInChildren<CharacterController>().transform;
            return null;
        }

        /// <summary>따라가는 카메라를 플레이어 둘레로 degrees 만큼 돌립니다.</summary>
        internal static void Turn(PositionConstraint camera, float degrees)
        {
            if (!camera) return;
            var turn = Quaternion.Euler(0f, degrees, 0f);
            camera.translationOffset = turn * camera.translationOffset;
            camera.transform.rotation = turn * camera.transform.rotation;
        }

        static void Ground(Scene scene)
        {
            var ground = new GameObject(GroundName);
            SceneManager.MoveGameObjectToScene(ground, scene);
            void Box(string name, float x, float y, float z, float width, float height, float depth)
            {
                var box = new GameObject(name).AddComponent<BoxCollider>();
                box.transform.SetParent(ground.transform, false);
                box.transform.position = new Vector3(x, y, z);
                box.size = new Vector3(width, height, depth);
            }
            // 도착 승강기 → 다리 → 2-1 입구 (안쪽 폭 3.4, 1-2 승강기와 같음)
            Box("Floor_Arrival", 0f, -0.5f, -21.7f, 6f, 1f, 13.6f);
            Box("Wall_Arrival_W", -2.2f, 3f, -21.7f, 1f, 7f, 13.4f);
            Box("Wall_Arrival_E", 2.2f, 3f, -21.7f, 1f, 7f, 13.4f);
            Box("Wall_Arrival_S", 0f, 3f, -28.95f, 5.4f, 7f, 1f);
            // 2-1 둘레. 남쪽은 입구만 틈, 북쪽 출구는 닫힘
            Box("Wall_Hall_W", -17.5f, 3f, 0f, 1f, 7f, 32f);
            Box("Wall_Hall_E", 17.5f, 3f, 0f, 1f, 7f, 32f);
            Box("Wall_Hall_N", 0f, 3f, 15.5f, 36f, 7f, 1f);
            Box("Wall_Hall_S_Left", -10.2f, 3f, -15.5f, 15.6f, 7f, 1f);
            Box("Wall_Hall_S_Right", 10.2f, 3f, -15.5f, 15.6f, 7f, 1f);
            Box("Wall_Entry_Left", -3.75f, 1.7f, -13.8f, 2.9f, 3.4f, 1.3f);
            Box("Wall_Entry_Right", 3.75f, 1.7f, -13.8f, 2.9f, 3.4f, 1.3f);
            Physics.SyncTransforms(); // 바로 서야 해서 다음 물리 갱신을 기다리지 않음
        }
    }

    /// <summary>
    /// 1-2 → 2스테이지 승강기 (Stage1 의 GW_Stage1_1_2_to_2_1_Lift). 타고 있는 사람을 발판과 같이 내리고 카메라를 2-1 구도로 돌립니다.
    /// 하늘 전환은 LiftSkyBlend 가 같은 애니메이션을 보고 합니다. 한 번만 출발하고, 끝난 뒤 씬을 바꾸는 것은 부른 쪽(1인 테스트·LAN 방장)이 합니다.
    /// </summary>
    [DefaultExecutionOrder(-10)] // CameraFollow 보다 먼저: 카메라가 이번 프레임 위치를 따라감
    sealed class LiftRide : MonoBehaviour
    {
        /// <summary>출발부터 바닥에 닿을 때까지 (Descend 클립 5.35초).</summary>
        internal const float Seconds = 5.4f;
        const float MoveFrom = 2f, MoveTo = 5f; // 클립에서 실제로 내려가는 구간
        const string LiftName = "GW_Stage1_1_2_to_2_1_Lift", PlatformName = "Moving Elevator Platform";

        Transform _platform;
        Transform[] _riders;
        Vector3[] _from;
        PositionConstraint _camera;
        Vector3 _start;
        float _age, _turned;

        internal bool Done => _age >= Seconds;

        /// <summary>승강기를 출발시킵니다. 이미 출발했으면 그것을, 씬에 승강기가 없으면 null 을 돌려줍니다.</summary>
        internal static LiftRide Begin(Scene scene, PositionConstraint camera, params Transform[] riders)
        {
            Transform lift = null;
            var roots = scene.GetRootGameObjects();
            for (int i = 0; i < roots.Length && !lift; i++)
                lift = Array.Find(roots[i].GetComponentsInChildren<Transform>(), t => t.name == LiftName);
            if (!lift || !lift.TryGetComponent(out Animator animator) || !(lift.Find(PlatformName) is { } platform)) return null;
            if (lift.TryGetComponent(out LiftRide going)) return going;
            var ride = lift.gameObject.AddComponent<LiftRide>();
            ride._platform = platform;
            ride._start = platform.position;
            ride._camera = camera;
            ride._riders = riders;
            ride._from = Array.ConvertAll(riders, r => r.position);
            animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            animator.SetTrigger("Descend");
            Debug.Log("[승강기] 1-2 → 2스테이지 출발");
            return ride;
        }

        void LateUpdate()
        {
            _age += Time.deltaTime;
            var delta = _platform.position - _start;
            for (int i = 0; i < _riders.Length; i++)
                if (_riders[i]) _riders[i].position = _from[i] + delta;
            var turn = Mathf.SmoothStep(0f, StageTwo.CameraTurn, Mathf.InverseLerp(MoveFrom, MoveTo, _age));
            StageTwo.Turn(_camera, turn - _turned);
            _turned = turn;
        }
    }
}
