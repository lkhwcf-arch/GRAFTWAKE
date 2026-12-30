using System.Collections.Generic;
using N3.Client.Lan;
using N3.Client.View;
using NUnit.Framework;
using UnityEngine;
using Object = UnityEngine.Object;

namespace N3.Client.Tests
{
    /// <summary>
    /// 전투 카메라 연출 v01: 확정 값(내 HP·내 Kills·TeamKills·Phase)에만 반응하고, 실제 Camera 투영이 바뀌는지 픽셀로 확인합니다.
    /// 렌더 텍스처 1920 x 1080. 에디트 모드라 LateUpdate·OnDisable 대신 Apply·OnDisable 을 직접 부르고, 시간은 테스트가 정합니다.
    /// </summary>
    public sealed class CombatCameraTests
    {
        const float Px = 1080f;
        static readonly Vector2 Center = new Vector2(960f, 540f);

        sealed class Client
        {
            public GameObject Go;
            public Camera Camera;
            public CombatCamera Combat;
            public RenderTexture Target;
            public Matrix4x4 Default;
            public int Me;

            public void Feed(LanSnapshot s, float now) => Combat.Read(s, Me, now);
            public Vector2 OnScreen(Vector3 world) => Camera.WorldToScreenPoint(world);
        }

        readonly List<Client> _clients = new List<Client>();
        Client _a;

        Client Make(int me)
        {
            var go = new GameObject("CombatCameraTests P" + me);
            var client = new Client { Go = go, Camera = go.AddComponent<Camera>(), Target = new RenderTexture(1920, 1080, 0), Me = me };
            client.Camera.targetTexture = client.Target;
            client.Camera.fieldOfView = 45f;
            go.transform.SetPositionAndRotation(new Vector3(0f, 10f, -6f), Quaternion.Euler(60f, 0f, 0f)); // 화면 위 = 월드 +z, 오른쪽 = +x
            client.Default = client.Camera.projectionMatrix;
            client.Combat = go.AddComponent<CombatCamera>();
            _clients.Add(client);
            return client;
        }

        [SetUp]
        public void SetUp() => _a = Make(1);

        [TearDown]
        public void TearDown()
        {
            foreach (var c in _clients)
            {
                Object.DestroyImmediate(c.Go);
                Object.DestroyImmediate(c.Target);
            }
            _clients.Clear();
        }

        [Test]
        public void Preview_PlaysHitHurtAndMilestoneWithoutSnapshots()
        {
            _a.Combat.Preview(0, 1f);
            Assert.Greater(_a.Combat.ShakeAmount(1.02f), 0f, "처치 미리보기 = 타격 흔들림");
            _a.Combat.Preview(1, 2f);
            Assert.Greater(_a.Combat.ShakeAmount(2.03f), 0.004f, "피격 미리보기 = 피격 흔들림");
            _a.Combat.Preview(2, 3f);
            Assert.Less(_a.Combat.Zoom(3.15f), 1f, "50킬 미리보기 = 시야 확대");
            Assert.AreEqual(1f, _a.Combat.FlashShare(3f), 1e-4f);
            Assert.AreEqual(0f, _a.Combat.FlashShare(3.5f));
            _a.Combat.Restart();
            Assert.AreEqual(1f, _a.Combat.Zoom(3.15f), "복귀 = 줌 해제");
        }

        static LanPlayerState P(byte id, float hp = 100f, uint kills = 0, uint attacks = 0, float yaw = 0f, Vector3 at = default) =>
            new LanPlayerState { Id = id, Position = at, Hp = hp, Kills = kills, AttackCount = attacks, Yaw = yaw };

        static LanSnapshot S(uint tick, uint teamKills = 0, LanPhase phase = LanPhase.Waves, float ultimate = 0f, byte room = 1, params LanPlayerState[] players) =>
            new LanSnapshot { Tick = tick, Players = players, TeamKills = teamKills, Phase = phase, UltimateSecondsLeft = ultimate, Room = room, Monsters = new LanMonsterState[0] };

        static LanSnapshot S(uint tick, params LanPlayerState[] players) => S(tick, 0, LanPhase.Waves, 0f, 1, players);
        static LanSnapshot K(uint tick, uint teamKills, params LanPlayerState[] players) => S(tick, teamKills, LanPhase.Waves, 0f, 1, players);

        static void Near(Vector2 expected, Vector2 actual, float pixels, string message) =>
            Assert.Less((expected - actual).magnitude, pixels, $"{message}: {expected} vs {actual}");

        // ── 피격 ──

        [Test]
        public void Hurt_OnlyMyHpDrop_NeutralDownward_DesignedShape()
        {
            _a.Feed(S(1, P(1), P(2)), 1f);
            _a.Feed(S(2, P(1), P(2, 40f)), 2f);
            Assert.AreEqual(0f, _a.Combat.ShakeAmount(2.03f), "동료 피격·피해 0 은 생략");
            _a.Feed(S(2, P(1, 50f), P(2, 40f)), 2f);
            Assert.AreEqual(0f, _a.Combat.ShakeAmount(2.03f), "같은 스텝은 다시 보지 않음");

            _a.Feed(S(3, P(1, 90f), P(2, 40f)), 3f);
            Assert.AreEqual(0.0045f, _a.Combat.ShakeAmount(3.03f), 1e-4f, "0.03초에 최대 0.45%");
            var lowest = 0f;
            for (var t = 3.03f; t < 3.16f; t += 0.005f) lowest = Mathf.Min(lowest, _a.Combat.ShakeAmount(t));
            Assert.That(lowest, Is.LessThan(0f).And.GreaterThan(-0.0045f * 0.5f), "반대로 한 번 작게 튕김");
            Assert.AreEqual(0f, _a.Combat.ShakeAmount(3.17f), "0.16초 뒤 원위치");

            var center = _a.OnScreen(Vector3.zero);
            _a.Combat.Apply(3.03f);
            Near(new Vector2(0f, -0.0045f * Px), _a.OnScreen(Vector3.zero) - center, 0.05f, "방향을 모르면 화면 아래로 약 4.9px");
            Assert.AreEqual(new Vector3(0f, 10f, -6f), _a.Go.transform.position, "카메라 위치 그대로");
            Assert.AreEqual(Quaternion.Euler(60f, 0f, 0f), _a.Go.transform.rotation, "회전 없음");
        }

        // ── 타격 ──

        [Test]
        public void Hit_OnlyMyKills_OncePerAttack_OppositeOfMyYaw_IgnoredDuringHurt()
        {
            _a.Feed(S(1, P(1, attacks: 4, yaw: 90f), P(2)), 1f);
            _a.Feed(S(2, P(1, attacks: 4, yaw: 90f), P(2, kills: 3)), 2f);
            Assert.AreEqual(0f, _a.Combat.ShakeAmount(2.02f), "동료 처치는 내 화면에 없음");

            _a.Feed(S(3, P(1, kills: 3, attacks: 5, yaw: 90f), P(2, kills: 3)), 3f); // 샷건 여러 펠릿 처치
            Assert.AreEqual(0.0015f, _a.Combat.ShakeAmount(3.02f), 1e-4f, "0.15%");
            Assert.AreEqual(0f, _a.Combat.ShakeAmount(3.09f), "0.08초");
            var center = _a.OnScreen(Vector3.zero);
            _a.Combat.Apply(3.02f);
            Near(new Vector2(-0.0015f * Px, 0f), _a.OnScreen(Vector3.zero) - center, 0.05f, "+x 를 보고 공격: 반대(-x, 화면 왼쪽)로 약 1.6px");

            _a.Feed(S(4, P(1, kills: 5, attacks: 5, yaw: 90f), P(2, kills: 3)), 3.5f);
            Assert.AreEqual(0f, _a.Combat.ShakeAmount(3.52f), "같은 공격의 늦은 처치는 한 번만");
            _a.Feed(S(5, P(1, kills: 6, attacks: 6), P(2)), 4f);
            _a.Feed(S(6, P(1, kills: 7, attacks: 7), P(2)), 4.05f);
            Assert.AreEqual(0.0015f, _a.Combat.ShakeAmount(4.02f), 1e-4f, "연사 최소 간격 0.10초: 4.05 는 무시");

            _a.Feed(S(7, P(1, 90f, 7, 7), P(2)), 5f);
            _a.Feed(S(8, P(1, 90f, 8, 8), P(2)), 5.1f);
            Assert.AreEqual(0.0045f, _a.Combat.ShakeAmount(5.03f), 1e-4f, "피격 중 타격 무시");
            _a.Feed(S(9, P(1, 90f, 9, 9), P(2)), 5.3f);
            _a.Feed(S(10, P(1, 80f, 9, 9), P(2)), 5.32f);
            _a.Feed(S(11, P(1, 70f, 9, 9), P(2)), 5.36f);
            Assert.AreEqual(0.0045f, _a.Combat.ShakeAmount(5.39f), 1e-4f, "피격이 타격을 교체, 연속 피격은 진폭을 더하지 않음");
        }

        // ── 50킬 ──

        [Test]
        public void Milestone_OncePerFifty_ZoomCurveAndWidth_NoRetriggerOnComboOrRoom()
        {
            _a.Feed(K(1, 0, P(1), P(2)), 1f);
            _a.Feed(K(2, 49, P(1), P(2)), 2f);
            _a.Feed(K(3, 50, P(1), P(2)), 3f);
            _a.Feed(K(4, 51, P(1), P(2)), 4f);
            Assert.AreEqual(3f, _a.Combat.MilestoneAt, "49→50→51 은 1회");
            _a.Feed(K(5, 99, P(1), P(2)), 5f);
            _a.Feed(K(6, 152, P(1), P(2)), 6f);
            Assert.AreEqual(6f, _a.Combat.MilestoneAt, "99→152 도 1회");

            Assert.AreEqual(1f / 1.08f, _a.Combat.Zoom(6.22f), 1e-4f, "0.18~0.26초 시야 108%");
            Assert.AreEqual(1f / 1.08f, _a.Combat.Zoom(6.25f), 1e-4f, "0.25초 아직 유지");
            Assert.That(_a.Combat.Zoom(6.14f), Is.LessThan(1f).And.GreaterThan(1f / 1.08f + 1e-3f), "0.14초 아직 넓어지는 중");
            Assert.AreEqual((1f + 1f / 1.08f) / 2f, _a.Combat.Zoom(6.335f), 1e-3f, "0.335초 = 복귀 절반 (0.15초 복귀)");
            Assert.AreEqual(1f, _a.Combat.Zoom(6.42f), "0.41초에 복귀");
            _a.Combat.Apply(6.22f);
            var wide = _a.OnScreen(new Vector3(3f, 0f, 3f)) - _a.OnScreen(Vector3.zero);
            _a.Combat.Apply(7f);
            Assert.AreEqual(_a.Default, _a.Camera.projectionMatrix, "끝나면 기본 투영");
            var normal = _a.OnScreen(new Vector3(3f, 0f, 3f)) - _a.OnScreen(Vector3.zero);
            Assert.AreEqual(normal.magnitude / 1.08f, wide.magnitude, 0.1f, "화면에 담기는 폭 108%");

            _a.Feed(K(8, 152, P(1), P(2)), 20f);                          // 콤보가 끊길 만큼 지남
            _a.Feed(S(9, 155, LanPhase.Waiting, 0f, 2, P(1), P(2)), 21f); // 1-2 방으로
            Assert.AreEqual(6f, _a.Combat.MilestoneAt, "콤보 끊김·방 전환으로 다시 열지 않음");
            _a.Feed(K(10, 200, P(1), P(2)), 22f);
            Assert.AreEqual(22f, _a.Combat.MilestoneAt, "200 에서 반복");
            _a.Feed(K(11, 250, P(1), P(2)), 23f);
            Assert.AreEqual(23f, _a.Combat.MilestoneAt, "250 에서 반복");
        }

        [Test]
        public void Milestone_WhenTeamKillsGoBack_CountsFromThere()
        {
            _a.Feed(K(1, 160, P(1), P(2)), 1f);
            _a.Feed(K(2, 10, P(1), P(2)), 2f);
            Assert.AreEqual(float.NegativeInfinity, _a.Combat.MilestoneAt, "줄어든 것은 달성이 아님");
            _a.Feed(K(3, 50, P(1), P(2)), 3f);
            Assert.AreEqual(3f, _a.Combat.MilestoneAt, "옛 단계(150)에 막히지 않음");
        }

        [Test]
        public void Milestone_SuppressedByDownedOrUltimate_HudOnly_NotReplayed_Cancelled()
        {
            _a.Feed(K(1, 99, P(1), P(2)), 1f);
            _a.Feed(K(2, 100, P(1), P(2, 0f)), 2f);
            Assert.AreEqual(2f, _a.Combat.MilestoneAt, "HUD 색 전환은 함");
            Assert.AreEqual(1f, _a.Combat.Zoom(2.14f), "99→100 과 쓰러짐이 겹치면 줌 0회");
            _a.Feed(K(3, 101, P(1), P(2)), 3f);
            Assert.AreEqual(1f, _a.Combat.Zoom(3.14f), "생략된 50킬은 나중에 재생하지 않음");
            _a.Feed(S(4, 150, LanPhase.Waves, 3f, 1, P(1), P(2)), 4f);
            Assert.AreEqual((4f, 1f), (_a.Combat.MilestoneAt, _a.Combat.Zoom(4.14f)), "필살기 중 HUD 만");

            _a.Feed(K(5, 200, P(1), P(2)), 5f);
            Assert.Less(_a.Combat.Zoom(5.05f), 1f);
            _a.Feed(K(6, 201, P(1), P(2, 0f)), 5.05f);
            Assert.AreEqual(1f, _a.Combat.Zoom(5.1f), "쓰러지면 50킬 줌 해제, 기본 시야");
        }

        // ── 사망 확정 ──

        [Test]
        public void Death_CentersDownedMidpoint_HoldsWhenWorldStops_ImmediateEvenWhileWidening_NoShake_RestartResets()
        {
            _a.Feed(K(1, 49, P(1, at: new Vector3(4f, 0f, 0f)), P(2, at: new Vector3(0f, 0f, 4f))), 1f);
            _a.Feed(K(2, 50, P(1, at: new Vector3(4f, 0f, 0f)), P(2, 0f, at: new Vector3(0f, 0f, 4f))), 2f);
            Assert.AreEqual(1f, _a.Combat.Zoom(2.05f), "구조 가능(쓰러짐)은 기본 시야");
            _a.Feed(K(3, 99, P(1), P(2)), 3f);
            _a.Feed(K(4, 100, P(1), P(2)), 4f);
            var current = _a.Combat.Zoom(4.05f);
            Assert.Less(current, 1f);
            var downed = new[] { P(1, 0f, at: new Vector3(4f, 0f, 0f)), P(2, 0f, at: new Vector3(0f, 0f, 4f)) };
            _a.Feed(S(5, 100, LanPhase.Failed, 0f, 1, downed), 4.05f);
            _a.Combat.Apply(4.05f); // 50킬 넓힘 중 + 같은 스텝의 HP 감소(피격 흔들림) 도 있음
            Assert.AreEqual(1.6f, _a.Combat.Zoom(4.05f), 1e-4f, "보간 없이 첫 프레임부터 1.6배");
            Near(Center, _a.OnScreen(new Vector3(2f, 0f, 2f)), 0.5f, "같은 프레임에 두 사람의 중점이 화면 가운데");
            Assert.AreEqual(Vector2.zero, _a.Combat.ShakePixels, "실패 중 흔들림 없음");

            _a.Combat.Preview(1, 4.1f); // 1인 테스트 미리보기도 같은 경로
            _a.Combat.Apply(4.13f);
            Assert.AreEqual(1.6f, _a.Combat.Zoom(4.13f), 1e-4f);
            Near(Center, _a.OnScreen(new Vector3(2f, 0f, 2f)), 0.5f, "피격 흔들림 중에도 중심 고정");
            Assert.AreEqual(Vector2.zero, _a.Combat.ShakePixels);
            _a.Combat.Apply(5.0f); // 결과 화면: LanWorld 가 꺼져 더 받지 않아도 유지
            Assert.AreEqual(1.6f, _a.Combat.Zoom(5.0f), 1e-4f, "1초 동안 유지");
            Near(Center, _a.OnScreen(new Vector3(2f, 0f, 2f)), 0.5f, "유지 중 초점 고정");
            Assert.AreEqual(1.3f, _a.Combat.Zoom(5.8f), 1e-3f, "1.75초 = 복귀 절반 (1.5초 복귀)");
            _a.Combat.Apply(6.6f);
            Assert.AreEqual(_a.Default, _a.Camera.projectionMatrix, "2.5초 뒤 원위치");
            Assert.AreEqual(Vector2.zero, _a.Combat.ShakePixels);
            _a.Combat.Apply(60f);
            Assert.AreEqual(_a.Default, _a.Camera.projectionMatrix, "실패 화면이 길어도 원위치 유지");
            Assert.AreEqual(new Vector3(0f, 10f, -6f), _a.Go.transform.position);

            _a.Feed(S(6, 0, LanPhase.Waiting, 0f, 1, P(1), P(2)), 61f);
            _a.Combat.Apply(61f);
            Assert.AreEqual(_a.Default, _a.Camera.projectionMatrix, "다시 시작하면 기본값");
        }

        [Test]
        public void Disable_RestoresDefaultProjection()
        {
            _a.Feed(S(1, P(1)), 1f);
            _a.Feed(S(2, 0, LanPhase.Failed, 0f, 1, P(1, 0f, at: new Vector3(8f, 0f, 0f))), 2f);
            _a.Combat.Apply(2f);
            Near(Center, _a.OnScreen(new Vector3(8f, 0f, 0f)), 0.5f, "쓰러진 한 사람에게 첫 프레임부터 초점");
            _a.Combat.OnDisable();
            Assert.AreEqual(_a.Default, _a.Camera.projectionMatrix);
            Assert.AreEqual(Vector2.zero, _a.Combat.ShakePixels);
        }

        // ── 내 쓰러짐 (팀은 계속) ──

        [Test]
        public void LocalDowned_ZoomsOnMeThenReturns_OverlayUntilRevive_TeammateIgnored()
        {
            var me = new Vector3(6f, 0f, 0f);
            _a.Feed(S(1, P(1, at: me), P(2)), 1f);
            _a.Feed(S(2, P(1, at: me), P(2, 0f)), 2f);
            Assert.AreEqual(1f, _a.Combat.Zoom(2.05f), "동료 쓰러짐은 확대 없음");
            Assert.IsFalse(_a.Combat.Downed(out _));

            _a.Feed(S(3, P(1, 0f, at: me), P(2)), 3f);
            _a.Combat.Apply(3f);
            Assert.AreEqual(1.6f, _a.Combat.Zoom(3f), 1e-4f, "첫 프레임부터 1.6배");
            Near(Center, _a.OnScreen(me), 0.5f, "나에게 초점");
            Assert.AreEqual(Vector2.zero, _a.Combat.ShakePixels, "확대 중 흔들림 없음 (같은 스텝 HP 감소)");
            Assert.IsTrue(_a.Combat.Downed(out _), "쓰러짐 안내");
            Assert.AreEqual(1.3f, _a.Combat.Zoom(4.75f), 1e-3f, "1초 유지 뒤 1.5초 복귀의 절반");
            _a.Combat.Apply(5.6f);
            Assert.AreEqual(_a.Default, _a.Camera.projectionMatrix, "2.5초 뒤 원위치");
            Assert.IsTrue(_a.Combat.Downed(out _), "쓰러져 있는 동안 안내 유지");

            _a.Feed(S(4, P(1, 30f, at: me), P(2)), 8f);
            Assert.IsFalse(_a.Combat.Downed(out _), "소생하면 사라짐");
            _a.Feed(S(5, P(1, 20f, at: me), P(2)), 9f);
            Assert.Greater(_a.Combat.ShakeAmount(9.03f), 0f, "소생 뒤 피격 흔들림 다시");
        }

        [Test]
        public void LocalDowned_RestartWhileDowned_NoZoom()
        {
            _a.Feed(S(1, P(1)), 1f);
            _a.Combat.Restart();
            _a.Feed(S(5, P(1, 0f)), 2f);
            Assert.AreEqual(1f, _a.Combat.Zoom(2.05f), "다시 시작한 기준 스냅샷은 쓰러짐 연출 없음");
            Assert.IsTrue(_a.Combat.Downed(out _), "안내는 실제 상태대로");
        }

        // ── 화면 피·흑백·명중 ──

        [Test]
        public void Blood_OnMyHpDropOnly_FadesOut()
        {
            _a.Combat.MaxHp = 100;
            var blood = _a.Combat.Blood;
            Assert.IsTrue(blood, "BattleAssets 에 bloodFrame·bloodSplat 연결 필요");
            int Shown(float now) { blood.Step(_a.Combat.HpShare, true, now); return blood.Shown; }
            _a.Feed(S(1, P(1), P(2)), 1f);
            _a.Feed(S(2, P(1), P(2, 50f)), 2f);
            Assert.AreEqual(0, Shown(2.01f), "동료 피격은 없음");
            _a.Feed(S(3, P(1, 95f), P(2, 50f)), 3f);
            Assert.AreEqual(2, Shown(3.03f), "약한 피격: 두 방울");
            Assert.AreEqual(0, Shown(4.5f), "1.4초 뒤 사라짐");
            _a.Feed(S(4, P(1, 50f), P(2, 50f)), 5f);
            Assert.AreEqual(4, Shown(5.03f), "큰 피격: 네 방울까지");
            for (uint i = 0; i < 9; i++) _a.Feed(S(5 + i, P(1, 49f - i), P(2, 50f)), 5.1f);
            Assert.AreEqual(8, Shown(5.2f), "연속 피격도 여덟 방울까지");
            _a.Combat.Restart();
            _a.Feed(S(20, P(1, 45f), P(2)), 5.3f);
            Assert.AreEqual(0, Shown(5.31f), "다시 시작한 첫 스냅샷은 기준만");
            var hud = Resources.Load<N3.Client.Battle.BattleHud>("UI/BattleHud").GetComponent<Canvas>();
            Assert.Less(blood.GetComponent<Canvas>().sortingOrder, hud.sortingOrder, "HUD 를 가리지 않음");
        }

        [Test]
        public void BloodFrame_FlashesOnMyHit_AtAnyHp()
        {
            _a.Combat.MaxHp = 100;
            var blood = _a.Combat.Blood;
            float Frame(float now) { blood.Step(_a.Combat.HpShare, true, now); return blood.Frame; }
            _a.Feed(S(1, P(1), P(2)), 1f);
            _a.Feed(S(2, P(1), P(2, 50f)), 2f);
            Assert.AreEqual(0f, Frame(2f), "동료 피격은 없음");
            _a.Feed(S(3, P(1, 95f), P(2, 50f)), 2f);
            var weak = Frame(2.01f);
            Assert.Greater(weak, 0.4f, "체력이 높아도 바로 보임");
            Assert.That(Frame(2.11f), Is.GreaterThan(0f).And.LessThan(weak), "서서히 옅어짐");
            for (int i = 0; i < 10; i++) Frame(2.2f + i * 0.1f);
            Assert.AreEqual(0f, blood.Frame, "체력이 높으면 완전히 사라짐");
            for (uint i = 0; i < 9; i++) _a.Feed(S(4 + i, P(1, 90f - i * 5f), P(2, 50f)), 3.2f);
            Assert.Less(Frame(3.21f), 0.66f, "연속 피격은 쌓이지 않음");
            _a.Combat.Restart();
            Assert.AreEqual(0f, Frame(3.22f), "다시 시작하면 지움");
        }

        [Test]
        public void BloodFrame_DeepensWithLowHp_ClearsWhenHealed()
        {
            var blood = _a.Combat.Blood;
            uint tick = 0;
            float now = 0f;
            float Frame(float hp)
            {
                _a.Feed(S(++tick, P(1, hp)), now);
                for (int i = 0; i < 20; i++) blood.Step(_a.Combat.HpShare, true, now += 0.1f);
                return blood.Frame;
            }

            Assert.AreEqual(0f, Frame(10f), "최대 체력을 모르면 그리지 않음");
            _a.Combat.MaxHp = 100;
            Assert.AreEqual(0f, Frame(41f));
            var low = Frame(35f);
            Assert.That(low, Is.GreaterThan(0.2f).And.LessThan(0.5f));
            Assert.Greater(Frame(22f), low, "낮을수록 짙게");
            Assert.AreEqual(0.75f, Frame(0f), 1e-4f, "쓰러짐: 맥박 없이 가장 짙게");
            Assert.AreEqual(0f, Frame(80f), "회복하면 사라짐");
        }

        [Test]
        public void Gray_OnUltimateStart_AbruptThenSmoothReturn()
        {
            _a.Feed(S(1, 0, LanPhase.Waves, 3f, 1, P(1)), 1f);
            Assert.AreEqual(0f, _a.Combat.GrayShare(1.01f), "처음 받은 상태가 이미 궁극기면 생략");
            _a.Feed(S(2, 0, LanPhase.Waves, 0f, 1, P(1)), 2f);
            _a.Feed(S(3, 0, LanPhase.Waves, 6f, 1, P(1)), 3f);
            Assert.AreEqual(1f, _a.Combat.GrayShare(3f), "시작 순간 바로 흑백");
            _a.Feed(S(4, 0, LanPhase.Waves, 5.9f, 1, P(1)), 3.1f);
            Assert.AreEqual(1f, _a.Combat.GrayShare(3.1f), "이어지는 동안 다시 시작하지 않음");
            Assert.That(_a.Combat.GrayShare(3.5f), Is.GreaterThan(0f).And.LessThan(1f), "천천히 돌아옴");
            Assert.AreEqual(0f, _a.Combat.GrayShare(4.1f));
            _a.Combat.Preview(3, 10f);
            Assert.AreEqual(1f, _a.Combat.GrayShare(10f), "미리보기 3 = 흑백");
        }

        [Test]
        public void Strike_LightHitShake_MinGap_HurtWins()
        {
            _a.Feed(S(1, P(1)), 1f);
            _a.Combat.Strike(Vector3.forward, 2f);
            Assert.AreEqual(0.0015f, _a.Combat.ShakeAmount(2.02f), 1e-4f, "명중 = 타격 흔들림");
            _a.Combat.Strike(Vector3.forward, 2.05f);
            Assert.AreEqual(0.0015f, _a.Combat.ShakeAmount(2.02f), 1e-4f, "0.10초 안의 명중은 겹치지 않음");
            _a.Combat.Preview(1, 3f);
            _a.Combat.Strike(Vector3.forward, 3.01f);
            Assert.Greater(_a.Combat.ShakeAmount(3.02f), 0.002f, "피격 흔들림 중 명중 무시");
        }

        // ── 다시 시작 (미리보기 복귀) ──

        [Test]
        public void Restart_BaselinesOnTheNextSnapshot()
        {
            _a.Feed(K(10, 40, P(1), P(2)), 1f);
            _a.Combat.Restart();
            _a.Feed(K(50, 120, P(1, 50f), P(2)), 3f); // 기준
            Assert.AreEqual(0f, _a.Combat.ShakeAmount(3.03f), "그사이 줄어든 HP 는 피격이 아님");
            Assert.AreEqual(float.NegativeInfinity, _a.Combat.MilestoneAt, "이전 40 이 기준이었다면 50·100 단위로 열렸을 것");
            _a.Feed(K(51, 149, P(1, 50f), P(2)), 4f);
            Assert.AreEqual(float.NegativeInfinity, _a.Combat.MilestoneAt);
            _a.Feed(K(52, 150, P(1, 40f), P(2)), 5f);
            Assert.AreEqual(5f, _a.Combat.MilestoneAt, "이후로는 이어서");
            Assert.Greater(_a.Combat.ShakeAmount(5.03f), 0f);
        }

        // ── 조준·표시 보정 ──

        // 12: 무기별 크기·시간이 다르고, 연사를 멈추면 기본 구도로 돌아옴
        [Test]
        public void Kick_DiffersByWeapon_AndReturnsToRest()
        {
            var weapons = N3.Shared.Content.BalanceJson.LoadPlayer().weapons;
            float Peak(int slot, out float seconds)
            {
                _a.Combat.Kick(System.Array.Find(weapons, w => w.slot == slot), Vector3.forward, 10f);
                float peak = 0f;
                seconds = 0f;
                for (int ms = 0; ms < 500; ms++)
                {
                    var amount = _a.Combat.KickAmount(10f + ms * 0.001f);
                    peak = Mathf.Max(peak, amount);
                    if (amount > 0f) seconds = ms * 0.001f;
                }
                return peak;
            }
            float rifle = Peak(1, out var rifleSeconds), shotgun = Peak(2, out var shotgunSeconds), blade = Peak(3, out var bladeSeconds);
            Assert.AreEqual(0.0027f, rifle, 1e-5f, "소총 최대 0.27%");
            Assert.AreEqual(0.0020f, blade, 1e-5f, "칼 최대 0.20%");
            Assert.AreEqual(0.013f, shotgun, 1e-5f, "산탄총 최대 1.3%");
            Assert.That(shotgun, Is.GreaterThan(blade * 1.5f));
            Assert.That(rifle, Is.GreaterThan(blade));
            Assert.That(shotgunSeconds, Is.GreaterThan(bladeSeconds));
            Assert.That(bladeSeconds, Is.GreaterThan(rifleSeconds));

            var rifleData = System.Array.Find(weapons, w => w.slot == 1);
            var now = 20f;
            for (int i = 0; i < 30; i++, now += rifleData.attackIntervalSeconds) _a.Combat.Kick(rifleData, Vector3.forward, now); // 연사
            Assert.AreEqual(0.0027f, _a.Combat.KickAmount(now - rifleData.attackIntervalSeconds + 0.012f), 1e-5f, "30발 뒤에도 같은 최대치 (쌓이지 않음)");
            _a.Combat.Apply(now - rifleData.attackIntervalSeconds + 0.012f);
            Assert.AreNotEqual(_a.Default, _a.Camera.projectionMatrix);
            Assert.That(_a.OnScreen(Vector3.zero).y, Is.Not.EqualTo(Center.y).Within(0.1f));
            _a.Combat.Apply(now + 0.1f);
            Assert.AreEqual(_a.Default, _a.Camera.projectionMatrix, "멈추면 원래 구도");
        }

        // 산탄총 실제 사격: 흔들림이 크고, 모션 블러가 짧고 강하게 켰다가 원복. 소총·칼은 블러 없음
        [Test]
        public void ShotgunKick_BigShake_ShortMotionBlur_OnlyShotgun()
        {
            var weapons = N3.Shared.Content.BalanceJson.LoadPlayer().weapons;
            var rifle = System.Array.Find(weapons, w => w.slot == 1);
            var shotgun = System.Array.Find(weapons, w => w.slot == 2);
            var blade = System.Array.Find(weapons, w => w.slot == 3);
            _a.Combat.Kick(rifle, Vector3.forward, 1f);
            Assert.AreEqual(0f, _a.Combat.BlurShare(1.01f), "소총: 블러 없음");
            _a.Combat.Kick(blade, Vector3.forward, 2f);
            Assert.AreEqual(0f, _a.Combat.BlurShare(2.01f), "칼: 블러 없음");

            _a.Combat.Kick(shotgun, Vector3.forward, 3f);
            var peak = 0f;
            for (int ms = 0; ms < 300; ms++) peak = Mathf.Max(peak, _a.Combat.KickAmount(3f + ms * 0.001f));
            Assert.Greater(peak, 0.009f, "산탄총 흔들림 1080p 약 14px (화면 높이 0.9% 이상)");
            Assert.AreEqual(1f, _a.Combat.BlurShare(3.02f), "쏜 순간 최대");
            Assert.That(_a.Combat.BlurShare(3.08f), Is.GreaterThan(0f).And.LessThan(1f), "빠르게 사라지는 중");
            Assert.AreEqual(0f, _a.Combat.BlurShare(3.14f), "0.13초 뒤 원복");
            _a.Combat.Apply(3.5f);
            Assert.AreEqual(_a.Default, _a.Camera.projectionMatrix, "끝나면 기본 투영");

            _a.Combat.Kick(shotgun, Vector3.forward, 4f);
            _a.Combat.Restart();
            Assert.AreEqual(0f, _a.Combat.BlurShare(4.01f), "다시 시작하면 지움");
        }

        [Test]
        public void ShakePixels_AimAddsAndMarkerSubtracts()
        {
            var pointer = new Vector2(1200f, 300f);
            var world = new Vector3(2f, 0f, 3f);
            var aim = _a.Camera.ScreenPointToRay(pointer);
            var marker = _a.OnScreen(world);
            _a.Feed(S(1, P(1)), 1f);
            _a.Feed(S(2, P(1, 90f)), 2f);
            _a.Combat.Apply(2.03f);
            var shake = _a.Combat.ShakePixels;
            Assert.AreEqual(0.0045f * Px, shake.magnitude, 0.05f);
            Near(marker + shake, _a.OnScreen(world), 0.01f, "화면은 +ShakePixels 로 그려짐");
            Near(marker, _a.OnScreen(world) - shake, 0.01f, "머리 위 표시는 빼면 고정");
            var kept = _a.Camera.ScreenPointToRay(pointer + shake);
            Assert.Less((kept.direction - aim.direction).magnitude, 1e-4f, "조준은 더하면 흔들리기 전과 같은 방향");
            Assert.Greater((_a.Camera.ScreenPointToRay(pointer - shake).direction - aim.direction).magnitude, 1e-3f, "빼면 틀림");
        }

        // ── 두 화면 ──

        [Test]
        public void TwoCameras_EachReactsToItsOwnPlayer_SharedDeathAndRestart()
        {
            var b = Make(2);
            var center = _a.OnScreen(Vector3.zero);
            LanPlayerState[] At(float hp1, float hp2, uint kills2) =>
                new[] { P(1, hp1, at: new Vector3(-3f, 0f, 0f)), P(2, hp2, kills2, kills2, 90f, new Vector3(3f, 0f, 0f)) };

            // 받은 스냅샷이 서로 다름: B 는 2 를 놓치고 늦게 받음
            _a.Feed(S(1, At(100f, 100f, 0)), 1f);
            b.Feed(S(1, At(100f, 100f, 0)), 1.02f);
            _a.Feed(S(2, At(90f, 100f, 0)), 2f);
            _a.Feed(S(3, At(90f, 100f, 1)), 2.5f);
            b.Feed(S(3, At(90f, 100f, 1)), 2.52f);

            _a.Combat.Apply(2.03f);
            b.Combat.Apply(2.54f);
            Near(new Vector2(0f, -0.0045f * Px), _a.OnScreen(Vector3.zero) - center, 0.05f, "P1 화면: 내 피격만 (P2 처치 무시, 피격 중)");
            Near(new Vector2(-0.0015f * Px, 0f), b.OnScreen(Vector3.zero) - center, 0.05f, "P2 화면: 내 처치만 (P1 피격 무시)");
            _a.Combat.Apply(2.6f);
            Assert.AreEqual(_a.Default, _a.Camera.projectionMatrix, "흔들림 끝나면 기본");

            var failed = S(4, 1, LanPhase.Failed, 0f, 1, At(0f, 0f, 1));
            _a.Feed(failed, 3f);
            b.Feed(failed, 3.1f);
            _a.Combat.Apply(3f);
            b.Combat.Apply(3.1f);
            Near(Center, _a.OnScreen(Vector3.zero), 0.5f, "P1 화면: 두 사람의 중점");
            Near(Center, b.OnScreen(Vector3.zero), 0.5f, "P2 화면: 두 사람의 중점");

            var again = S(5, 0, LanPhase.Waiting, 0f, 1, At(100f, 100f, 0));
            _a.Feed(again, 10f);
            b.Feed(again, 10f);
            _a.Combat.Apply(10f);
            b.Combat.Apply(10f);
            Assert.AreEqual(_a.Default, _a.Camera.projectionMatrix, "다시 시작: P1 기본값");
            Assert.AreEqual(b.Default, b.Camera.projectionMatrix, "다시 시작: P2 기본값");
        }
    }
}
