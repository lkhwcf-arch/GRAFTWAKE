using System;
using N3.Client.Battle;
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace N3.Client.Tests
{
    /// <summary>플레이 씬 환경 효과(증기·글로우): Resources 프리팹이 씬마다 하나만 생기고, 1-2 증기는 1-1 동안 숨겨짐.</summary>
    public sealed class EnvironmentFxTests
    {
        static readonly string[] PlayScenes = { "Stage1_Casting_Cathedral", "Stage2_Perfusion_Hall", "Stage3_Neural_Severance", "Stage4_Extraction_Field" };

        static void InPreview(string name, Action<Scene> body)
        {
            var scene = EditorSceneManager.NewPreviewScene();
            try
            {
                scene.name = name;
                body(scene);
            }
            finally { EditorSceneManager.ClosePreviewScene(scene); }
        }

        [Test]
        public void EnvironmentPrefabs_ExistForEveryPlayScene_WithEffects()
        {
            foreach (var name in PlayScenes)
            {
                var prefab = Resources.Load<GameObject>("GW_Environment/" + name);
                Assert.IsNotNull(prefab, name);
                Assert.IsNotEmpty(prefab.GetComponentsInChildren<Renderer>(true), name + " 효과 없음");
            }
            Assert.IsNotNull(Resources.Load<GameObject>("GW_Environment/" + PlayScenes[0]).transform.Find("GW_FX_1_2"), "Stage1 1-2 증기 그룹");
        }

        [Test]
        public void Environment_SpawnsOncePerPlayScene_AtOrigin()
        {
            InPreview(PlayScenes[1], scene =>
            {
                var first = StageDressing.Environment(scene);
                Assert.IsNotNull(first);
                Assert.AreSame(first, StageDressing.Environment(scene), "다시 불러도 하나");
                Assert.AreEqual(1, scene.rootCount);
                Assert.AreEqual(PlayScenes[1], first.name);
                Assert.AreEqual(Vector3.zero, first.transform.position);
            });
        }

        [Test]
        public void Environment_SkipsOtherScenes()
        {
            InPreview("Lobby", scene =>
            {
                Assert.IsNull(StageDressing.Environment(scene));
                Assert.AreEqual(0, scene.rootCount);
            });
            Assert.IsNull(StageDressing.Environment(default));
        }

        [Test]
        public void Fx12_HiddenDuringFirstArea_AndRestored()
        {
            InPreview(PlayScenes[0], scene =>
            {
                var group = new GameObject("GW_FX_1_2");
                SceneManager.MoveGameObjectToScene(group, scene);
                var steam = new GameObject("05_VentSteam", typeof(ParticleSystem)).GetComponent<Renderer>();
                steam.transform.SetParent(group.transform);
                var hidden = StageDressing.Hide(StageDressing.NextAreaRoots(StageDressing.Walk(scene)));
                Assert.IsTrue(steam.forceRenderingOff);
                StageDressing.Show(hidden);
                Assert.IsFalse(steam.forceRenderingOff);
            });
        }
    }
}
