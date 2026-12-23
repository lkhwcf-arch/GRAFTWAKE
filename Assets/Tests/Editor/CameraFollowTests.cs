using N3.Client.Lan;
using N3.Client.View;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Animations;
using Object = UnityEngine.Object;

namespace N3.Client.Tests
{
    /// <summary>
    /// 카메라 추적 완화: Stage1 과 같은 PositionConstraint(소스 = 플레이어, 오프셋 고정, 가중치 1)를 넘겨받아 한 곳에서만 위치를 씁니다.
    /// 에디트 모드라 OnEnable·Step·OnDisable 을 직접 부르고 60fps 로 진행합니다.
    /// </summary>
    public sealed class CameraFollowTests
    {
        const float Dt = 1f / 60f;
        static readonly Vector3 Offset = new Vector3(10.82841f, 20.316277f, 10.828411f);
        static readonly Quaternion Angle = Quaternion.Euler(50f, 225f, 0f);

        GameObject _player, _camera;
        PositionConstraint _constraint;
        CameraFollow _follow;

        Vector3 Rest => _player.transform.position + Offset;
        float Lag => (_camera.transform.position - Rest).magnitude;

        [SetUp]
        public void SetUp()
        {
            _player = new GameObject("CameraFollowTests Player");
            _player.transform.position = new Vector3(3f, 0f, -2f);
            _camera = new GameObject("CameraFollowTests Camera");
            _camera.AddComponent<Camera>();
            _camera.transform.SetPositionAndRotation(Vector3.zero, Angle);
            _constraint = _camera.AddComponent<PositionConstraint>();
            _constraint.AddSource(new ConstraintSource { sourceTransform = _player.transform, weight = 1f });
            _constraint.translationOffset = Offset;
            _constraint.weight = 1f;
            _constraint.locked = true;
            _constraint.constraintActive = true;
            _follow = _camera.AddComponent<CameraFollow>();
            _follow.OnEnable();
        }

        [TearDown]
        public void TearDown()
        {
            Object.DestroyImmediate(_camera);
            Object.DestroyImmediate(_player);
        }

        void Walk(Vector3 velocity, float seconds)
        {
            for (var t = 0f; t < seconds; t += Dt)
            {
                _player.transform.position += velocity * Dt;
                _follow.Step(Dt);
            }
        }

        [Test]
        public void Spawn_SnapsToExactRest_TakesOverConstraint_RestoresOnDisable()
        {
            Assert.IsFalse(_constraint.constraintActive, "켜진 동안 제약은 꺼짐 (위치를 쓰는 곳은 하나)");
            var angle = _camera.transform.rotation; // Unity 가 정규화한 실제 값 (Euler 직접 값과 마지막 비트가 다를 수 있음)
            _follow.Step(Dt);
            Assert.AreEqual(0f, Lag, 1e-5f, "첫 프레임 바로 붙음");
            Assert.AreEqual(angle, _camera.transform.rotation, "각도 그대로");

            Walk(new Vector3(8f, 0f, 0f), 0.3f);
            _follow.OnDisable();
            Assert.IsTrue(_constraint.constraintActive, "꺼지면 제약 복귀");
            Assert.AreEqual(Offset, _constraint.translationOffset, "오프셋 그대로");
            Assert.IsTrue(_constraint.locked);
        }

        [Test]
        public void Walking_MildBoundedLag_SmoothStopAtExactRest()
        {
            var angle = _camera.transform.rotation;
            _follow.Step(Dt);
            Walk(new Vector3(7f, 0f, 0f), 1f);
            Assert.That(Lag, Is.GreaterThan(0.3f).And.LessThanOrEqualTo(CameraFollow.MaxLag + 1e-4f), "걸을 때 살짝 늦게 따라옴");
            Assert.Less(_camera.transform.position.x, Rest.x, "뒤에서 따라옴 (앞질러 가지 않음)");

            var last = Lag;
            for (var i = 0; i < 60; i++)
            {
                _follow.Step(Dt);
                Assert.LessOrEqual(Lag, last + 1e-5f, "멈춘 뒤 줄어들기만 함 (튕김 없음)");
                last = Lag;
            }
            Assert.AreEqual(0f, Lag, 1e-3f, "1초 안에 원래 오프셋");
            Assert.AreEqual(angle, _camera.transform.rotation);
        }

        [Test]
        public void Dash_LagClamped_Teleport_Snaps()
        {
            _follow.Step(Dt);
            Walk(new Vector3(0f, 0f, 30f), 0.25f);
            Assert.LessOrEqual(Lag, CameraFollow.MaxLag + 1e-4f, "대시에서도 MaxLag 이내");

            _player.transform.position += new Vector3(-20f, 0f, 15f); // 재접속·낙사 복귀·스폰
            _follow.Step(Dt);
            Assert.AreEqual(0f, Lag, 1e-5f, "순간 이동은 바로 붙음");
        }

        [Test]
        public void UnsupportedConstraint_LeftAlone()
        {
            _follow.OnDisable();
            _constraint.weight = 0.5f;
            _follow.OnEnable();
            Assert.IsTrue(_constraint.constraintActive, "가중치 1 이 아니면 넘겨받지 않음");
            var before = _camera.transform.position;
            _follow.Step(Dt);
            Assert.AreEqual(before, _camera.transform.position, "제약만 씀");
        }

        [Test]
        public void WithCombatCamera_ProjectionEffectsUnchanged_DeathFocusCentersAfterFollow()
        {
            var combat = _camera.AddComponent<CombatCamera>();
            var cam = _camera.GetComponent<Camera>();
            var target = new RenderTexture(1920, 1080, 0);
            try
            {
                cam.targetTexture = target;
                var resting = cam.projectionMatrix;
                _follow.Step(Dt);
                Walk(new Vector3(7f, 0f, 0f), 0.5f); // 늦게 따라오는 중
                var at = _player.transform.position;
                combat.Read(Snapshot(1, LanPhase.Waves, 100f, at), 1, 1f);
                combat.Read(Snapshot(2, LanPhase.Failed, 0f, at), 1, 2f);
                combat.Apply(2f); // 같은 프레임: CameraFollow(-1) 다음 CombatCamera(0)
                var screen = (Vector2)cam.WorldToScreenPoint(at);
                Assert.Less((screen - new Vector2(960f, 540f)).magnitude, 0.5f, "카메라가 늦어도 사망 초점은 화면 가운데");
                combat.OnDisable();
                Assert.AreEqual(resting, cam.projectionMatrix, "추적은 투영을 건드리지 않음");
            }
            finally
            {
                cam.targetTexture = null; // 카메라에 걸린 채 해제하면 Unity 가 에러 로그
                Object.DestroyImmediate(target);
            }
        }

        static LanSnapshot Snapshot(uint tick, LanPhase phase, float hp, Vector3 at) => new LanSnapshot
        {
            Tick = tick, Phase = phase, Room = 1, Monsters = new LanMonsterState[0],
            Players = new[] { new LanPlayerState { Id = 1, Hp = hp, Position = at } },
        };
    }
}
