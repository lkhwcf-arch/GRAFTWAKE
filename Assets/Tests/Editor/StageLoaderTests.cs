using System.Collections.Generic;
using N3.Protocol.V1;
using N3.Server;
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine.SceneManagement;

namespace N3.Client.Tests
{
    /// <summary>전투 서버가 방마다 씬을 하나씩 불러와 그 방에만 주는지, 닫힌 방의 씬을 내리는지 확인합니다 (빈 미리보기 씬으로 흉내).</summary>
    public sealed class StageLoaderTests
    {
        const string Path = ""; // 미리보기 씬의 path
        readonly List<Scene> _scenes = new List<Scene>();
        readonly List<string> _started = new List<string>();
        readonly List<Scene> _unloaded = new List<Scene>();
        bool _canStart;
        StageLoader _loader;

        [SetUp]
        public void SetUp()
        {
            _canStart = true;
            _started.Clear();
            _unloaded.Clear();
            _loader = new StageLoader(path => { _started.Add(path); return _canStart; }, _unloaded.Add);
        }

        [TearDown]
        public void TearDown()
        {
            foreach (var scene in _scenes) EditorSceneManager.ClosePreviewScene(scene);
            _scenes.Clear();
        }

        Scene NewScene()
        {
            var scene = EditorSceneManager.NewPreviewScene();
            _scenes.Add(scene);
            return scene;
        }

        static BattleRoom Room(string id) => new BattleRoom(new BattleSetup { RoomId = id }, new MapDefinition());

        [Test]
        public void TwoRooms_LoadOneAtATimeAndEachGetsItsOwnScene()
        {
            var a = Room("a");
            var b = Room("b");
            _loader.Request(a, Path);
            _loader.Request(b, Path);
            _loader.Update(0f);
            Assert.AreEqual(1, _started.Count, "앞 방을 다 불러오기 전에는 다음 방을 시작하지 않음");

            var first = NewScene();
            _loader.Loaded(first);
            Assert.AreEqual(first, a.Scene);
            Assert.IsFalse(b.Scene.IsValid());

            _loader.Update(0.1f);
            Assert.AreEqual(2, _started.Count);
            var second = NewScene();
            _loader.Loaded(second);
            Assert.AreEqual(second, b.Scene);
            Assert.AreNotEqual(a.Scene.handle, b.Scene.handle);
        }

        [Test]
        public void ScenesOfOtherFiles_AreNotTaken()
        {
            var a = Room("a");
            _loader.Request(a, "Assets/1.Scene/Stage1_Casting_Cathedral.unity");
            _loader.Update(0f);
            _loader.Loaded(NewScene());
            Assert.IsFalse(a.Scene.IsValid());
        }

        [Test]
        public void ClosedWhileLoading_SceneIsUnloadedWhenItArrives()
        {
            var a = Room("a");
            var next = Room("next");
            _loader.Request(a, Path);
            _loader.Request(next, Path);
            _loader.Update(0f);
            _loader.Close(a);
            var scene = NewScene();
            _loader.Loaded(scene);
            Assert.IsFalse(a.Scene.IsValid());
            Assert.IsFalse(next.Scene.IsValid(), "닫힌 방의 씬을 다음 방에 주지 않음");
            _loader.Update(0.1f);
            CollectionAssert.AreEqual(new[] { scene }, _unloaded);
            Assert.AreEqual(2, _started.Count, "다음 방은 따로 불러옴");
        }

        [Test]
        public void ClosedBeforeItsTurn_IsSkipped_AndLoadedRoomsUnloadOnClose()
        {
            var a = Room("a");
            var b = Room("b");
            _loader.Request(a, Path);
            _loader.Request(b, Path);
            _loader.Update(0f);
            _loader.Close(b);
            var scene = NewScene();
            _loader.Loaded(scene);
            _loader.Update(0.1f);
            Assert.AreEqual(1, _started.Count);

            _loader.Close(a);
            Assert.IsFalse(a.Scene.IsValid());
            _loader.Update(0.2f);
            CollectionAssert.AreEqual(new[] { scene }, _unloaded);
        }

        [Test]
        public void MissingScene_FailsTheRoomAndTheNextStarts()
        {
            _canStart = false;
            var missing = Room("missing");
            _loader.Request(missing, Path);
            _loader.Update(0f);
            Assert.IsTrue(missing.StageFailed);
            Assert.IsFalse(missing.Scene.IsValid());

            _canStart = true;
            var next = Room("next");
            _loader.Request(next, Path);
            _loader.Update(0.1f);
            Assert.AreEqual(2, _started.Count);
        }

        [Test]
        public void TimedOutScene_IsUnloadedWhenItArrives_AndNeverGoesToTheNextRoom()
        {
            var a = Room("a");
            var b = Room("b");
            _loader.Request(a, Path);
            _loader.Request(b, Path);
            _loader.Update(1f);                                // A 시작, B 대기
            _loader.Update(1f + StageLoader.TimeoutSeconds);   // A 시간 초과
            Assert.IsTrue(a.StageFailed);
            Assert.IsFalse(b.StageFailed);
            Assert.AreEqual(1, _started.Count, "A 씬이 도착하기 전에는 B 를 시작하지 않음");

            var lateA = NewScene();
            _loader.Loaded(lateA);                              // 늦게 도착한 A
            Assert.IsFalse(a.Scene.IsValid());
            Assert.IsFalse(b.Scene.IsValid(), "A 씬을 B 에 주지 않음");
            _loader.Update(2f + StageLoader.TimeoutSeconds);   // A 내림, B 시작
            CollectionAssert.AreEqual(new[] { lateA }, _unloaded);
            Assert.AreEqual(2, _started.Count);

            var sceneB = NewScene();
            _loader.Loaded(sceneB);
            Assert.AreEqual(sceneB, b.Scene);
            Assert.IsFalse(b.StageFailed);
            _loader.Update(3f + StageLoader.TimeoutSeconds);
            CollectionAssert.AreEqual(new[] { lateA }, _unloaded, "B 씬은 내리지 않음");
        }
    }
}
