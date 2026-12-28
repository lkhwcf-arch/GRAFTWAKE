using N3.Client.Battle;
using N3.Client.Lan;
using N3.Client.View;
using NUnit.Framework;
using UnityEngine;
using Object = UnityEngine.Object;

namespace N3.Client.Tests
{
    /// <summary>Assets/GW_CombatFX 연결: 대시 잔상(01_DashBurst) 1회 판정·생성, 원거리 몬스터 탄(03_MonsterOrb) 재사용 풀·폴백. GW_Link 1P·2P 연결선.</summary>
    public sealed class CombatFxLinkTests
    {
        [Test]
        public void BattleAssets_LinksDashBurstAndMonsterOrb()
        {
            var assets = BattleAssets.Get;
            Assert.IsNotNull(assets.dashBurst, "BattleAssets.dashBurst 에 01_DashBurst 연결 필요");
            Assert.AreEqual("01_DashBurst", assets.dashBurst.name);
            Assert.IsNotNull(assets.dashBurst.GetComponent<Animator>(), "1회 클립을 도는 애니메이터");
            Assert.IsNotNull(assets.monsterOrb, "BattleAssets.monsterOrb 에 03_MonsterOrb 연결 필요");
            Assert.AreEqual("03_MonsterOrb", assets.monsterOrb.name);
            Assert.IsEmpty(assets.monsterOrb.GetComponentsInChildren<Collider>(true), "보이기만: 판정에 끼지 않음");
        }

        [Test]
        public void GraftLink_TierHoldsNearBorders()
        {
            Assert.AreEqual(0, GraftLink.TierAt(4.4f, 0), "가까움은 4.5 까지 버팀");
            Assert.AreEqual(1, GraftLink.TierAt(4.6f, 0));
            Assert.AreEqual(1, GraftLink.TierAt(3.6f, 1), "중간은 3.5 까지 버팀");
            Assert.AreEqual(0, GraftLink.TierAt(3.4f, 1));
            Assert.AreEqual(1, GraftLink.TierAt(8.4f, 1), "중간은 8.5 까지 버팀");
            Assert.AreEqual(2, GraftLink.TierAt(8.6f, 1));
            Assert.AreEqual(2, GraftLink.TierAt(7.6f, 2), "멀어짐은 7.5 까지 버팀");
            Assert.AreEqual(1, GraftLink.TierAt(7.4f, 2));
        }

        [Test]
        public void GraftLink_CreatedHidden_SwitchesTierAfterHold_AndHides()
        {
            var link = GraftLink.Create(null);
            try
            {
                Assert.IsNotNull(link, "BattleAssets.graftLink 에 GW_GraftLink 연결 필요");
                var line = link.GetComponent<LineRenderer>();
                Assert.IsNotNull(line.sharedMaterial, "GraftLink.mat");
                Assert.IsFalse(line.enabled, "만들 때는 숨김");
                link.Show(Vector3.zero, Vector3.right * 10, 0.1f);
                Assert.AreEqual(2, link.Tier, "처음은 그 거리 단계에서 바로");
                Assert.IsTrue(line.enabled);
                Assert.AreEqual(Vector3.right * 10, line.GetPosition(1));
                link.Show(Vector3.zero, Vector3.right, 0.1f);
                Assert.AreEqual(2, link.Tier, "0.2초 머물기 전에는 그대로");
                link.Show(Vector3.zero, Vector3.right, 0.1f);
                Assert.AreEqual(0, link.Tier);
                var props = new MaterialPropertyBlock();
                line.GetPropertyBlock(props);
                Assert.AreEqual(1, props.GetVector("_Pulse").z, 0.001f, "z = 거리");
                link.Hide();
                Assert.IsFalse(line.enabled);
            }
            finally
            {
                if (link) Object.DestroyImmediate(link.gameObject);
            }
        }

        static LanPlayerState P(byte id, float hp, float stamina) => new LanPlayerState { Id = id, Hp = hp, Stamina = stamina };

        [Test]
        public void Dashed_OnlyOnAcceptedDash_NotInitialRegenDownedOrOtherPlayer()
        {
            var cost = N3.Shared.Content.BalanceJson.LoadPlayer().dash.cost;
            Assert.IsTrue(LanPlayerView.Dashed(true, P(1, 100f, 100f), P(1, 100f, 100f - cost), cost), "대시: 스태미나 소모");
            Assert.IsFalse(LanPlayerView.Dashed(false, P(0, 0f, 0f), P(1, 100f, 100f - cost), cost), "처음 받은 상태");
            Assert.IsFalse(LanPlayerView.Dashed(true, P(1, 100f, 65f), P(1, 100f, 65f), cost), "같은 스냅샷 반복: 다시 안 나옴");
            Assert.IsFalse(LanPlayerView.Dashed(true, P(1, 100f, 65f), P(1, 100f, 66.25f), cost), "회복");
            Assert.IsFalse(LanPlayerView.Dashed(true, P(1, 0f, 0f), P(1, 30f, cost * 2f), cost), "소생");
            Assert.IsFalse(LanPlayerView.Dashed(true, P(1, 100f, 20f), P(1, 100f, 100f), cost), "다시 시작");
            Assert.IsFalse(LanPlayerView.Dashed(true, P(1, 100f, 100f), P(1, 0f, 100f - cost), cost), "쓰러짐");
            Assert.IsFalse(LanPlayerView.Dashed(true, P(1, 100f, 100f), P(1, 100f, 100f - cost * 0.4f), cost), "대시 비용보다 훨씬 작은 변화");
            Assert.IsFalse(LanPlayerView.Dashed(true, P(1, 100f, 100f), P(2, 100f, 100f - cost), cost), "P1 상태와 P2 상태를 섞지 않음");
            // P1·P2 는 각자 직전 상태와만 비교: P2 대시가 P1 에 나오지 않음
            Assert.IsTrue(LanPlayerView.Dashed(true, P(2, 100f, 100f), P(2, 100f, 100f - cost), cost));
            Assert.IsFalse(LanPlayerView.Dashed(true, P(1, 100f, 100f), P(1, 100f, 100f), cost));
        }

        [Test]
        public void Dash_SpawnsAtFeet_FacesMove_FollowsBodyWithoutParenting_AndFallsBack()
        {
            var prefab = new GameObject("FakeDash");
            var body = new GameObject("Body");
            GameObject a = null, b = null;
            try
            {
                body.transform.SetPositionAndRotation(new Vector3(1f, 1f, 0f), Quaternion.Euler(0f, 90f, 0f));
                var feet = new Vector3(1f, 0f, 0f);
                a = BattleFx.Dash(prefab, body.transform, feet, new Vector3(0f, 5f, 3f));
                Assert.AreEqual(feet, a.transform.position);
                Assert.Less(Vector3.Angle(Vector3.forward, a.transform.forward), 0.01f, "+Z 가 이동 방향 (높이 성분 버림)");
                Assert.IsNull(a.transform.parent, "몸 밖: 피격 점멸·스포트라이트와 무관");
                var follow = a.GetComponent<DashFollow>();
                Assert.AreSame(body.transform, follow.Body);
                Assert.AreEqual(new Vector3(0f, -1f, 0f), follow.Offset);
                Assert.GreaterOrEqual(DashFollow.Seconds, 0.59f, "클립 끝까지 재생 뒤 지움");

                b = BattleFx.Dash(prefab, body.transform, feet, Vector3.zero);
                Assert.Less(Vector3.Angle(Vector3.right, b.transform.forward), 0.01f, "제자리 대시: 몸 방향");

                Assert.IsNull(BattleFx.Dash(null, body.transform, feet, Vector3.forward), "프리팹 없음: 생략");
                Assert.IsNull(BattleFx.Dash(prefab, null, feet, Vector3.forward), "몸 없음: 생략");
            }
            finally
            {
                if (a) Object.DestroyImmediate(a);
                if (b) Object.DestroyImmediate(b);
                Object.DestroyImmediate(body);
                Object.DestroyImmediate(prefab);
            }
        }

        // 15: 벽에 막혀 멈추면 바로, 계속 움직여도 대시 구간이 끝나면 몸에서 떨어짐
        [Test]
        public void Dash_LetsGoWhenTheBodyStops_OrTheDashEnds()
        {
            var body = new GameObject("Body");
            var fx = new GameObject("Dash").AddComponent<DashFollow>();
            try
            {
                fx.Begin(body.transform, Vector3.zero);
                var steps = 0;
                for (; steps < 60; steps++)
                {
                    if (steps < 3) body.transform.position += Vector3.forward * 15f / 60f; // 3프레임 뒤 벽
                    if (!fx.Step(1 / 60f)) break;
                }
                Assert.That(steps, Is.InRange(4, 8), "멈추면 0.06초 안에 끊김");
                Assert.AreEqual(body.transform.position, fx.transform.position, "벽 너머로 가지 않음");
                fx.Begin(body.transform, Vector3.zero); // 재사용
                for (steps = 0; steps < 60; steps++)
                {
                    body.transform.position += Vector3.forward * 10f / 60f;
                    if (!fx.Step(1 / 60f)) break;
                }
                Assert.That(steps / 60f, Is.EqualTo(DashFollow.FollowSeconds).Within(0.04f), "대시가 끝난 뒤 걷는 동안 따라오지 않음");
            }
            finally
            {
                Object.DestroyImmediate(body);
                Object.DestroyImmediate(fx.gameObject);
            }
        }

        // 14: 때린 반대쪽으로 밀리고, 벽 앞에서 멈추고, 바닥이 없으면 밀리지 않음. 방향마다 다른 쓰러짐
        [Test]
        public void MonsterDeath_PushesAway_StopsAtWallsAndEdges()
        {
            var at = new Vector3(500f, 0f, 500f); // 열린 씬과 떨어진 자리
            var floor = new GameObject("Floor").AddComponent<BoxCollider>();
            var wall = new GameObject("Wall").AddComponent<BoxCollider>();
            var body = new GameObject("Body");
            try
            {
                floor.transform.position = at + Vector3.down * 0.5f;
                floor.size = new Vector3(10f, 1f, 6f);
                wall.transform.position = at + Vector3.right * 2.5f; // 면은 x 2
                wall.size = new Vector3(1f, 4f, 6f);
                Physics.SyncTransforms();
                body.transform.position = at;
                Assert.AreEqual(Vector3.right, MonsterDeath.Away(body.transform, at + Vector3.left * 4f));
                Assert.AreEqual(Vector3.left, MonsterDeath.Away(body.transform, at + Vector3.right * 4f), "반대편에서 때리면 반대로");
                var chest = at + Vector3.up * 0.8f;
                Assert.That(MonsterDeath.Reach(chest, Vector3.left, 1.3f), Is.EqualTo(MonsterDeath.Distance).Within(0.01f), "트인 쪽");
                Assert.That(MonsterDeath.Reach(chest, Vector3.right, 1.3f), Is.InRange(0f, 0.71f), "벽 앞에서 멈춤");
                Assert.AreEqual(0f, MonsterDeath.Reach(at + new Vector3(0f, 0.8f, 2.5f), Vector3.forward, 1.3f), "바닥이 끊기면 밀지 않음");
            }
            finally
            {
                Object.DestroyImmediate(body);
                Object.DestroyImmediate(floor.gameObject);
                Object.DestroyImmediate(wall.gameObject);
            }
            Assert.AreNotEqual(MonsterDeath.Clip("ranged", Vector3.left), MonsterDeath.Clip("ranged", Vector3.right));
            Assert.AreNotEqual(MonsterDeath.Clip("melee", Vector3.left), MonsterDeath.Clip("melee", Vector3.right));
            Assert.AreNotEqual(MonsterDeath.Clip("charger", Vector3.forward), MonsterDeath.Clip("charger", Vector3.back));
            Assert.AreNotEqual(MonsterDeath.Clip("laser", Vector3.forward), MonsterDeath.Clip("laser", Vector3.back));
        }

        // 14: 스냅샷에는 누가 죽였는지 없어, 처치 수가 오른 사람 → 가까운 사람 순으로 고름
        [Test]
        public void Killer_IsWhoseKillsRose_ElseTheNearest()
        {
            N3.Client.Lan.LanPlayerState P(int id, uint kills, float x) => new N3.Client.Lan.LanPlayerState { Id = (byte)id, Kills = kills, Position = Vector3.right * x };
            var before = new[] { P(1, 3, 1f), P(2, 5, 10f) };
            Vector3 Pick(uint one, uint two) => N3.Client.Lan.MonsterViews.Killer(before, new[] { P(1, one, 1f), P(2, two, 10f) }, Vector3.zero);
            Assert.AreEqual(Vector3.right * 10f, Pick(3, 6), "멀어도 처치한 사람");
            Assert.AreEqual(Vector3.right * 1f, Pick(4, 6), "둘 다면 가까운 쪽");
            Assert.AreEqual(Vector3.right * 1f, Pick(3, 5), "아무도 아니면 가까운 쪽");
        }

        // 16: 경계 위아래로 단계가 오르내리고, 내려가면 0 까지 꺼짐
        [Test]
        public void RageAura_FollowsTheDataStages_UpAndDown()
        {
            var data = N3.Shared.Content.BalanceJson.LoadPlayer().rage;
            var body = new GameObject("Body");
            try
            {
                var bounds = data.stageLowerBounds;
                for (int i = 1; i < bounds.Length; i++)
                {
                    Assert.AreEqual(i - 1, RageAura.StageOf(data, bounds[i] - 0.01f), "경계 바로 아래");
                    Assert.AreEqual(i, RageAura.StageOf(data, bounds[i]), "경계");
                }
                var aura = RageAura.Create(body.transform, data);
                foreach (var gauge in new[] { data.maxGauge, bounds[1], bounds[2], 0f })
                {
                    aura.Show(gauge);
                    for (int i = 0; i < 60; i++) aura.Step(1 / 60f);
                    Assert.AreEqual(RageAura.StageOf(data, gauge), aura.Stage);
                    Assert.AreEqual(1, body.GetComponentsInChildren<ParticleSystem>().Length, "불티는 하나를 다시 씀");
                }
                Assert.AreEqual(0f, aura.Amount, "0 단계는 꺼짐");
            }
            finally { Object.DestroyImmediate(body); }
        }

        // 11: 승강기가 출발할 때 날던 탄을 지우고, 그 뒤 온 탄은 한 번씩만 보임
        [Test]
        public void ShotTracers_ClearDropsOldShots()
        {
            var root = new GameObject("Shots");
            var shots = new N3.Client.Lan.ShotTracers(root.transform, null);
            try
            {
                var shot = new N3.Client.Lan.LanShot { FirstId = 1, PlayerId = 1, Origin = new Vector3(500f, 1f, 500f), Yaws = new[] { -5f, 0f, 5f }, Speed = 10f, Range = 10f };
                shots.Add(shot, null, 0f, 0f, 1f);
                Assert.AreEqual(3, shots.Count);
                shots.Clear();
                Assert.AreEqual(0, shots.Count);
                shot.FirstId = 4;
                shots.Add(shot, null, 0f, 0f, 1f);
                Assert.AreEqual(3, shots.Count);
            }
            finally { Object.DestroyImmediate(root); }
        }

        [Test]
        public void OrbPool_MissingPrefab_ReturnsNullForSphereFallback()
        {
            var pool = new OrbPool(null, null);
            Assert.IsNull(pool.Root, "빈 묶음도 만들지 않음");
            Assert.IsNull(pool.Take(Vector3.zero, Vector3.forward));
            pool.Give(null);
            pool.Visible(false);
            pool.Dispose();
        }

        [Test]
        public void OrbPool_ReusesReturned_ResetsTrail_IgnoresDoubleGive_HidesAndCleansUp()
        {
            var prefab = new GameObject("FakeOrb");
            new GameObject("Trail", typeof(TrailRenderer)).transform.SetParent(prefab.transform, false);
            var owner = new GameObject("Owner");
            var pool = new OrbPool(owner.transform, prefab);
            try
            {
                var a = pool.Take(new Vector3(1f, 2f, 3f), Vector3.right);
                var b = pool.Take(Vector3.zero, Vector3.zero);
                Assert.AreNotSame(a, b);
                Assert.AreSame(owner.transform, pool.Root.parent, "주인과 함께 사라짐");
                Assert.AreSame(pool.Root, a.transform.parent);
                Assert.AreEqual(new Vector3(1f, 2f, 3f), a.transform.position);
                Assert.IsTrue(a.activeSelf && b.activeSelf);

                var trail = a.GetComponentInChildren<TrailRenderer>();
                trail.AddPosition(new Vector3(9f, 9f, 9f));
                Assert.Greater(trail.positionCount, 0);
                pool.Give(a);
                Assert.IsFalse(a.activeSelf, "명중·만료: 꺼서 돌려받음");
                pool.Give(a); // 두 번 돌려줘도 한 번만
                var c = pool.Take(Vector3.one, Vector3.forward);
                var d = pool.Take(Vector3.one, Vector3.forward);
                Assert.AreSame(a, c, "돌려받은 것을 재사용");
                Assert.AreNotSame(c, d, "두 번 돌려준 것이 두 탄에 겹쳐 쓰이지 않음");
                Assert.AreNotSame(b, d);
                Assert.AreEqual(0, trail.positionCount, "지난 탄 꼬리 지움");
                Assert.AreEqual(3, pool.Root.childCount, "새로 만든 것은 부족할 때만");

                pool.Give(d);
                Object.DestroyImmediate(d); // 밖에서 지워진 것
                Assert.IsTrue(pool.Take(Vector3.zero, Vector3.forward), "지워진 것은 건너뛰고 새로");

                pool.Visible(false);
                Assert.IsFalse(pool.Root.gameObject.activeSelf, "화면이 꺼진 동안 숨김");
                pool.Visible(true);
                Assert.IsTrue(pool.Root.gameObject.activeSelf);

                var root = pool.Root.gameObject;
                pool.Dispose();
                Assert.IsTrue(root == null, "씬 정리: 모두 지움");
                Assert.IsNull(pool.Take(Vector3.zero, Vector3.forward), "정리 뒤에는 구 폴백");
            }
            finally
            {
                Object.DestroyImmediate(owner);
                Object.DestroyImmediate(prefab);
            }
        }

        [Test]
        public void OrbPool_OwnerDestroyed_TakesOrbsWithIt()
        {
            var prefab = new GameObject("FakeOrb");
            var owner = new GameObject("Owner");
            try
            {
                var pool = new OrbPool(owner.transform, prefab);
                var orb = pool.Take(Vector3.zero, Vector3.forward);
                Object.DestroyImmediate(owner);
                Assert.IsTrue(orb == null, "LanWorld 와 함께 사라짐");
                Assert.IsNull(pool.Take(Vector3.zero, Vector3.forward));
                pool.Give(orb);
                pool.Dispose();
            }
            finally
            {
                if (owner) Object.DestroyImmediate(owner);
                Object.DestroyImmediate(prefab);
            }
        }
    }
}
