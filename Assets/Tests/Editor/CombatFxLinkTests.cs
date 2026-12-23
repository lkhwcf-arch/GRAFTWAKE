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
        public void Dashed_OnlyOnAcceptedDash_NotInitialRejoinRegenDownedOrOtherPlayer()
        {
            var cost = N3.Shared.Content.BalanceJson.LoadPlayer().dash.cost;
            Assert.IsTrue(LanPlayerView.Dashed(true, false, P(1, 100f, 100f), P(1, 100f, 100f - cost), cost), "대시: 스태미나 소모");
            Assert.IsFalse(LanPlayerView.Dashed(false, false, P(0, 0f, 0f), P(1, 100f, 100f - cost), cost), "처음 받은 상태");
            Assert.IsFalse(LanPlayerView.Dashed(true, true, P(1, 100f, 100f), P(1, 100f, 100f - cost), cost), "재접속 기준 맞추기");
            Assert.IsFalse(LanPlayerView.Dashed(true, false, P(1, 100f, 65f), P(1, 100f, 65f), cost), "같은 스냅샷 반복: 다시 안 나옴");
            Assert.IsFalse(LanPlayerView.Dashed(true, false, P(1, 100f, 65f), P(1, 100f, 66.25f), cost), "회복");
            Assert.IsFalse(LanPlayerView.Dashed(true, false, P(1, 0f, 0f), P(1, 30f, cost * 2f), cost), "소생");
            Assert.IsFalse(LanPlayerView.Dashed(true, false, P(1, 100f, 20f), P(1, 100f, 100f), cost), "다시 시작");
            Assert.IsFalse(LanPlayerView.Dashed(true, false, P(1, 100f, 100f), P(1, 0f, 100f - cost), cost), "쓰러짐");
            Assert.IsFalse(LanPlayerView.Dashed(true, false, P(1, 100f, 100f), P(1, 100f, 100f - cost * 0.4f), cost), "대시 비용보다 훨씬 작은 변화");
            Assert.IsFalse(LanPlayerView.Dashed(true, false, P(1, 100f, 100f), P(2, 100f, 100f - cost), cost), "P1 상태와 P2 상태를 섞지 않음");
            // P1·P2 는 각자 직전 상태와만 비교: P2 대시가 P1 에 나오지 않음
            Assert.IsTrue(LanPlayerView.Dashed(true, false, P(2, 100f, 100f), P(2, 100f, 100f - cost), cost));
            Assert.IsFalse(LanPlayerView.Dashed(true, false, P(1, 100f, 100f), P(1, 100f, 100f), cost));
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
