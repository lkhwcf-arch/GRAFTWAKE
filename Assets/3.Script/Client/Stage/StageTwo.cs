using System;
using N3.Client.Battle;
using N3.Shared.Maps;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.SceneManagement;

namespace N3.Client.Stage
{
    /// <summary>
    /// 1-2 에서 승강기로 내려온 2스테이지 도착 준비 (1인 테스트·LAN·전용 서버 접속). 씬에는 플레이어·전투 카메라·다리 충돌이 없어 여기서 한 번 놓습니다:
    /// 전투 조작 묶음(BattleAssets.battleRig: Stage1 의 플레이어와 카메라), 도착 승강기·다리 바닥, 방 둘레 투명 벽.
    /// 2-1 은 +Z 로 나아가 카메라를 1-2(-Z)와 앞뒤로 뒤집어 놓습니다. 승강기를 타는 동안 같은 만큼 돌려(LiftRide) 씬이 바뀌어도 구도가 이어집니다.
    /// shortcut: 방 안 구조물(탱크·밸브)에는 충돌이 없음, 구조물 충돌이 정해지면 StageTwoLayout.Ground 에 더함
    /// </summary>
    static class StageTwo
    {
        internal const string ScenePath = BattleScene.StageTwo, SceneName = "Stage2_Perfusion_Hall";
        internal const float CameraTurn = 90f; // 1-2 카메라(225도)에서 2-1 카메라(315도)까지

        /// <summary>2-1 바닥. center.y 가 바닥 높이입니다.</summary>
        internal static Bounds Arena => StageTwoLayout.Arena;

        /// <summary>플레이어 번호(1, 2)별로 도착 승강기에 서는 바닥 위치.</summary>
        internal static Vector3 PlayerStart(int playerId) => StageTwoLayout.PlayerStart(playerId);

        internal static bool Is(Scene scene) => scene.name == SceneName;

        /// <summary>도착 준비. 이미 했으면 그 플레이어를 돌려줍니다. 묶음이 없으면 예외.</summary>
        internal static Transform Install(Scene scene, int playerId = 1)
        {
            var roots = scene.GetRootGameObjects();
            for (int i = 0; i < roots.Length; i++)
                if (roots[i].name == StageTwoLayout.GroundName) return FindPlayer(roots);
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
            StageTwoLayout.Ground(scene);

            var rig = UnityEngine.Object.Instantiate(rigPrefab);
            rig.name = rigPrefab.name;
            SceneManager.MoveGameObjectToScene(rig, scene);
            var body = rig.GetComponentInChildren<CharacterController>();
            body.tag = "Player"; // StageLiftRoute(2-3 → 3-1)가 승강기 가까이에 있을 때만 E 를 받게
            var enabled = body.enabled;
            body.enabled = false; // 켜진 채로 옮기면 다음 Move 가 예전 자리에서 시작함
            body.transform.position = PlayerStart(playerId) + Vector3.up * (Lan.LanPlayer.Height * 0.5f + 0.03f);
            body.enabled = enabled;
            Turn(rig.GetComponentInChildren<PositionConstraint>(), CameraTurn);
            return body.transform;
        }

        /// <summary>room 을 깸: 다음 방으로 가는 문을 엽니다 (그 방 출구와 다음 방 입구 문짝을 숨기고 충돌을 끔). 여러 번 불러도 됩니다.</summary>
        internal static void OpenExit(Scene scene, int room)
        {
            float from = StageTwoLayout.RoomArena(room).center.z, to = StageTwoLayout.RoomArena(room + 1).center.z;
            foreach (var root in scene.GetRootGameObjects())
                foreach (var part in root.GetComponentsInChildren<Transform>())
                    if (part.name == "GW_S2_Exit_Doors" && Mathf.Abs(part.position.z - from) < 1f || part.name == "GW_S2_Entry_Doors" && Mathf.Abs(part.position.z - to) < 1f) part.gameObject.SetActive(false);
            StageTwoLayout.OpenExit(scene, room);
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
    }

    /// <summary>
    /// 1-2 → 2스테이지 승강기 (Stage1 의 GW_Stage1_1_2_to_2_1_Lift). 타고 있는 사람을 발판과 같이 내리고 카메라를 2-1 구도로 돌립니다.
    /// 하늘 전환은 LiftSkyBlend 가 같은 애니메이션을 보고 합니다. 한 번만 출발하고, 끝난 뒤 씬을 바꾸는 것은 부른 쪽(1인 테스트·LAN 방장·전투 서버)이 합니다.
    /// </summary>
    [DefaultExecutionOrder(-10)] // CameraFollow 보다 먼저: 카메라가 이번 프레임 위치를 따라감
    sealed class LiftRide : MonoBehaviour
    {
        /// <summary>출발부터 바닥에 닿을 때까지 (Descend 클립 5.35초).</summary>
        internal const float Seconds = StageTwoLayout.RideSeconds;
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
