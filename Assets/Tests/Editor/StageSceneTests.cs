using System;
using System.IO;
using System.Linq;
using N3.Client.Testing;
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace N3.Client.Tests
{
    /// <summary>스테이지별 플레이 씬 1개 정리 회귀: client.json 목록, Stage1 테스트 잔여물·카메라, Stage2/3 고유 구간과 리프트.</summary>
    public sealed class StageSceneTests
    {
        const string Scenes = "Assets/1.Scene/";
        static readonly string[] Expected =
        {
            Scenes + "Login.unity",
            Scenes + "Lobby.unity",
            Scenes + "Stage1_Casting_Cathedral.unity",
            Scenes + "Stage2_Perfusion_Hall.unity",
            Scenes + "Stage3_Neural_Severance.unity",
            Scenes + "Stage4_Extraction_Field.unity",
        };

        [Serializable] class SceneList { public string[] scenes; }

        [Test]
        public void ClientJson_ListsOnlyTheSixPlayScenes()
        {
            var json = File.ReadAllText(Path.Combine(Application.dataPath, "../Content/n3.v1.BuildScenes/client.json"));
            var scenes = JsonUtility.FromJson<SceneList>(json).scenes;
            CollectionAssert.AreEqual(Expected, scenes, "Login·Lobby·Stage1~4 접미사 없는 씬만 (리프트 목적지 Stage3/4 포함)");
            foreach (var path in scenes) Assert.IsTrue(File.Exists(path), "씬 파일 없음: " + path);
        }

        [Test]
        public void ReviewScenes_ExistOutsidePlayPaths()
        {
            // 빌드 스크립트가 플레이 씬을 덮어쓰지 않도록 검수 씬은 Review/에 보관
            foreach (var name in new[] { "Stage2_Perfusion_Hall_Preview", "Stage3_Neural_Severance_Preview", "Stage2_Perfusion_Docking_Preview" })
                Assert.IsTrue(File.Exists(Scenes + "Review/" + name + ".unity"), name);
        }

        // 11: 2스테이지 도착 준비 - 조작 묶음 하나, 카메라는 그것 하나, 카메라가 플레이어를 따라가고 다시 불러도 늘지 않음
        [Test]
        public void StageTwo_InstallPutsOnePlayerAndItsCamera()
        {
            InScene("Stage2_Perfusion_Hall", scene =>
            {
                var cube = N3.Client.Stage.StageTwo.Install(scene, 2);
                Assert.AreSame(cube, N3.Client.Stage.StageTwo.Install(scene, 2), "두 번 불러도 하나");
                var roots = scene.GetRootGameObjects();
                var movers = roots.SelectMany(r => r.GetComponentsInChildren<TestCubeWasdMover>()).ToArray();
                Assert.AreEqual(1, movers.Length);
                var cameras = roots.SelectMany(r => r.GetComponentsInChildren<Camera>()).Where(c => c.isActiveAndEnabled).ToArray();
                Assert.AreEqual(1, cameras.Length, "켜진 카메라: " + string.Join(", ", cameras.Select(c => c.name)));
                Assert.AreSame(cameras[0], movers[0].ViewCamera);
                var follow = cameras[0].GetComponentInParent<UnityEngine.Animations.PositionConstraint>();
                Assert.AreSame(cube, follow.GetSource(0).sourceTransform, "본인을 따라감");
                Assert.AreEqual("Player", cube.tag);
                // 놓인 자리와 카메라가 향하는 바닥이 맞음
                follow.transform.position = cube.position + follow.translationOffset;
                var ray = new Ray(follow.transform.position, follow.transform.forward);
                var hit = ray.GetPoint(-(ray.origin.y - cube.position.y) / ray.direction.y);
                Assert.That((hit - cube.position).magnitude, Is.LessThan(1.5f), "화면 가운데에 플레이어 " + (hit - cube.position));
                Assert.AreEqual(0, Mathf.RoundToInt(N3.Client.Stage.StageTwo.PlayerStart(2).y));
            });
        }

        [Test]
        public void Stage1_HasNoTestLeftovers_AndMoverUsesSceneCamera()
        {
            InScene("Stage1_Casting_Cathedral", scene =>
            {
                var names = Names(scene);
                foreach (var gone in new[] { "GW_PlayerSize_M_", "GW_PlayerSize_L_", "GW_PlayerSize_XL_", "GW_QuarterView_01", "GW_QuarterView_02", "GW_QuarterView_03" })
                    Assert.IsFalse(names.Any(n => n.StartsWith(gone, StringComparison.Ordinal)), "테스트 잔여물: " + gone);

                var movers = scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<TestCubeWasdMover>(true)).ToArray();
                Assert.IsNotEmpty(movers);
                foreach (var mover in movers)
                {
                    var cam = mover.ViewCamera;
                    Assert.IsTrue(cam, mover.name + " viewCamera 없음");
                    Assert.AreEqual(scene, cam.gameObject.scene);
                    Assert.IsTrue(cam.enabled && cam.gameObject.activeInHierarchy, cam.name + " 비활성 카메라");
                }
            });
        }

        [Test]
        public void Stage2_KeepsUniqueRooms_AndOneDepartureLift()
        {
            InScene("Stage2_Perfusion_Hall", scene =>
            {
                var all = Transforms(scene);
                foreach (var room in new[] { "2-1 Perfusion Hall", "2-2 Return Gallery", "2-3 Return Gallery" })
                    Assert.AreEqual(1, all.Count(t => t.name == room), room);
                Assert.AreEqual(1, all.Count(t => t.name == "1-2 to 2-1 | Arrival"), "도착 리프트");

                var departures = all.Where(t => t.name == "2-2 to 3-1 | Departure").ToArray();
                Assert.AreEqual(1, departures.Length, "StageLiftRoute 가 쓰는 출발 리프트는 하나");
                Assert.IsTrue(departures[0].gameObject.activeInHierarchy);
                Assert.Greater(departures[0].position.z, all.First(t => t.name == "2-3 Return Gallery").position.z, "마지막 방 뒤");
                var platform = departures[0].Find("Moving Elevator Platform");
                Assert.IsTrue(platform && platform.gameObject.activeInHierarchy, "출발 리프트 플랫폼");
                Assert.IsNotEmpty(platform.GetComponentsInChildren<Renderer>());
                Assert.IsFalse(all.Any(t => t.name == "Lift to Neural Severance"), "런타임 생성 리프트가 씬에 저장됨");
                Assert.IsTrue(Cameras(scene).Any(), "활성 카메라");
            });
        }

        [Test]
        public void Stage3_KeepsUniqueRooms_AndFreightDeck()
        {
            InScene("Stage3_Neural_Severance", scene =>
            {
                var names = Names(scene);
                foreach (var room in new[] { "3-1 Relay Intake", "3-2 Crossfeed Gallery", "3-3 Neural Severance", "2-2 to 3-1 | Arrival" })
                    Assert.AreEqual(1, names.Count(n => n == room), room);
                Assert.IsTrue(scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<MeshRenderer>())
                    .Any(r => r.name.Contains("Freight elevator | Wear deck")), "3→4 리프트 기준 데크");
                Assert.IsFalse(names.Contains("Lift to Extraction Field"), "런타임 생성 리프트가 씬에 저장됨");
                Assert.IsTrue(Cameras(scene).Any(), "활성 카메라");
            });
        }

        // 이미 열린 씬은 그대로 쓰고, 테스트가 연 씬만 저장 없이 닫음
        static void InScene(string name, Action<Scene> check)
        {
            string path = Scenes + name + ".unity";
            var scene = SceneManager.GetSceneByPath(path);
            bool opened = !scene.isLoaded;
            if (opened) scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Additive);
            try { check(scene); }
            finally { if (opened) EditorSceneManager.CloseScene(scene, true); }
        }

        static Transform[] Transforms(Scene scene) =>
            scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<Transform>(true)).ToArray();

        static string[] Names(Scene scene) => Transforms(scene).Select(t => t.name).ToArray();

        static Camera[] Cameras(Scene scene) =>
            scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<Camera>()).Where(c => c.enabled).ToArray();
    }
}
