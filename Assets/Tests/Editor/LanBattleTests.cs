using System;
using System.Linq;
using Mirror;
using N3.Client.Flow;
using N3.Client.Lan;
using N3.Client.Testing;
using N3.Shared.Content;
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace N3.Client.Tests
{
    /// <summary>LAN 전투 판정(LanBattle)을 실제 Stage1 씬과 수치 데이터로 확인합니다.</summary>
    public sealed class LanBattleTests
    {
        const int Hz = 30;

        Scene _scene;
        LanStage _stage;
        PlayerBalance _players;
        MonsterBalance _monsters;
        LanBattle _battle;
        uint _tick;

        [SetUp]
        public void SetUp()
        {
            _scene = EditorSceneManager.OpenPreviewScene(SceneFlow.DefaultBattleScene);
            _stage = LanStage.Find(_scene, "door_interaction");
            Open(exit: false);
            _players = BalanceJson.LoadPlayer();
            _monsters = BalanceJson.LoadMonsters();
            _tick = 0;
        }

        [TearDown]
        public void TearDown() => EditorSceneManager.ClosePreviewScene(_scene);

        // 편집 모드에서는 문 애니메이션이 돌지 않아 콜라이더를 직접 끔. 시작방 문은 늘 열려 있고, 나가는 문은 기믹을 풀면 열림
        void Open(bool exit)
        {
            foreach (var root in _scene.GetRootGameObjects())
                foreach (var door in root.GetComponentsInChildren<DoorCollider>())
                    if (door.name == "Door_ConnectorGate" == exit) door.GetComponent<BoxCollider>().enabled = false;
        }

        static MapDesignJson Map(float objectiveSeconds = 5f)
        {
            var map = new MapDesignJson { mapId = "test", startDelaySeconds = 1f };
            map.validation.normalMeleeCount = 4;
            map.validation.normalRangedCount = 1;
            map.downedPolicy.reviveWindow.durationSeconds = 5f;
            map.spawnPolicy.waves = Enumerable.Range(1, 2).Select(i => new MapDesignJson.Wave
                { waveNumber = i, totalCount = 10, globalSpawnIntervalSeconds = 0.3f, maxConcurrentMonsters = 4, maxConcurrentRanged = 1 }).ToArray();
            map.objectivePressure = new MapDesignJson.ObjectivePressure
            {
                enabled = true, durationSeconds = objectiveSeconds, spawnPointCount = 4, spawnIntervalSecondsPerPoint = 1f, spawnCountPerPointPerTick = 1,
                monsterPool = new[] { "melee", "ranged" }.Select(type => new MapDesignJson.WeightedMonster { monsterType = type, weight = 1f }).ToArray(),
            };
            return map;
        }

        // 웨이브 없는 맵
        static MapDesignJson Empty() => new MapDesignJson { downedPolicy = Map().downedPolicy };

        // 전투 단계(Waves)인데 몬스터는 안 나오는 맵
        static MapDesignJson Quiet()
        {
            var map = Empty();
            map.downedPolicy.rage.increasePerRealSecond = 20f;
            map.spawnPolicy.waves = new[] { new MapDesignJson.Wave { waveNumber = 1, totalCount = 1, globalSpawnIntervalSeconds = 1f } };
            return map;
        }

        void Begin(MapDesignJson map = null)
        {
            _battle = new LanBattle(map ?? Map(), _players, _monsters, _stage, new System.Random(7));
            _battle.AddPlayer(1);
            _battle.AddPlayer(2);
        }

        void Run(float seconds, Action each = null)
        {
            for (int i = 0; i < Mathf.RoundToInt(seconds * Hz); i++)
            {
                each?.Invoke();
                _battle.Step(++_tick);
            }
        }

        LanPlayer P1 => _battle.Find(1);
        LanPlayer P2 => _battle.Find(2);

        static LanInput Toward(Vector3 from, Vector3 to)
        {
            var d = to - from;
            d.y = 0f;
            d = Vector3.ClampMagnitude(d, 1f);
            return new LanInput { MoveX = d.x, MoveZ = d.z };
        }

        [Test]
        public void Snapshot_OwnsItsArrays_PreviousSnapshotUnchanged()
        {
            Begin(Empty());
            _battle.Spawn(_stage.Arena.center, MonsterKind.Melee, false);
            var first = _battle.Snapshot(1);
            var before = first.Players[0].Position;
            P1.Place(_stage.Arena.center);
            var second = _battle.Snapshot(2);
            Assert.AreNotSame(first.Players, second.Players);
            Assert.AreNotSame(first.Monsters, second.Monsters);
            Assert.AreEqual(1, second.Monsters.Length);
            Assert.AreEqual(before, first.Players[0].Position, "보낸 뒤 판정이 움직여도 이전 스냅샷은 그대로");
            Assert.AreNotEqual(before, second.Players[0].Position);
            second.Players[0].Hp = -1f;
            Assert.AreNotEqual(-1f, first.Players[0].Hp, "새 스냅샷을 고쳐도 이전 것과 공유하지 않음");
        }

        [Test]
        public void Move_FollowsBalanceSpeedAndStopsAtWalls()
        {
            Begin();
            Run(0.5f);
            var start = P1.Position;
            P1.Receive(new LanInput { MoveZ = -1f });
            Run(1f);
            Assert.That(start.z - P1.Position.z, Is.EqualTo(_players.movement.baseSpeedUnitsPerSecond).Within(0.2f));
            Assert.That(P1.Position.y, Is.EqualTo(start.y).Within(0.05f), "바닥 위");
            P1.Receive(new LanInput { MoveX = 1f });
            Run(10f);
            Assert.That(P1.Position.x, Is.LessThan(18f), "벽에 막힘");
            Assert.That(P1.Position.y, Is.EqualTo(start.y).Within(0.1f));
        }

        [Test]
        public void Dash_MovesTheDataDistanceOncePerPress()
        {
            Begin();
            P1.Receive(new LanInput { DashCount = 5 }); // 새 연결의 첫 횟수는 기준값일 뿐
            Run(0.5f);
            Assert.AreEqual(_players.stamina.maximum, P1.Stamina);
            var from = P1.Position;
            P1.Receive(new LanInput { DashCount = 6, AimYaw = 180f });
            Run(0.5f);
            Assert.That(Vector3.Distance(from, P1.Position), Is.EqualTo(_players.dash.distanceUnits).Within(0.05f));
        }

        [Test]
        public void Rifle_FiresAtDataRateAndReloads()
        {
            Begin();
            var rifle = P1.Weapon;
            P1.Receive(new LanInput { Fire = true });
            Run(2f);
            Assert.That(rifle.magazineSize - P1.Ammo, Is.EqualTo(2f / rifle.attackIntervalSeconds).Within(1f));
            Run(rifle.magazineSize * rifle.attackIntervalSeconds - 2f + 0.2f);
            Assert.IsTrue(P1.Reloading, "빈 탄창");
            P1.Receive(new LanInput());
            Run(rifle.reloadSeconds);
            Assert.AreEqual(rifle.magazineSize, P1.Ammo);
            Assert.That(P1.AttackCount, Is.EqualTo((uint)rifle.magazineSize));
        }

        [Test]
        public void SinglePress_IsKeptUntilTheNextStepAndNotRepeated()
        {
            Begin();
            P1.Receive(new LanInput { WeaponSlot = 2 });
            Run(0.5f);
            P1.Receive(new LanInput { WeaponSlot = 2, Fire = true, FireCount = 1 });
            P1.Receive(new LanInput { WeaponSlot = 2, FireCount = 1 }); // 같은 스텝에 떼었어도 한 번은 나감
            Run(2f);
            Assert.AreEqual(1u, P1.AttackCount);
            Assert.IsTrue(_battle.TryTakeEvents(out var events));
            Assert.AreEqual(8, events.Shots.Single().Yaws.Length);
            Assert.Less((events.Shots.Single().Origin - GunAim.Origin(P1.Chest, P1.Forward)).magnitude, 1e-3f, "탄은 총구 선에서 나감 (조준 보정과 짝)");
        }

        // 산탄 자동: 누르고 있으면 연사, 마지막 탄을 쏘면 추가 입력 없이 재장전. 누르고 있는 것은 타이밍 클릭이 아님 (ServerBattleTests 와 같음)
        [Test]
        public void Shotgun_HeldFiresAndReloadsRightAfterTheLastShell()
        {
            var shotgun = _players.weapons.First(w => w.slot == 2);
            Assert.IsTrue(shotgun.Automatic, "실제 player.json 설정이 자동 연사"); // _players 는 실제 player.json
            Begin(Empty());
            P1.Receive(new LanInput { WeaponSlot = 2 });
            Run(0.5f);
            P1.Receive(new LanInput { WeaponSlot = 2, Fire = true, FireCount = 1 });
            for (int i = 0; i < 30 * Hz && P1.AttackCount < shotgun.magazineSize; i++) _battle.Step(++_tick);
            Assert.AreEqual((uint)shotgun.magazineSize, P1.AttackCount, "누르고 있으면 연사");
            Assert.AreEqual(0, P1.Ammo, "마지막 탄은 쏜 그대로");
            Assert.IsTrue(P1.Reloading, "마지막 탄과 같은 스텝에 재장전 시작");
            Run(shotgun.reloadSeconds - 0.1f);
            Assert.IsTrue(P1.Reloading, "누르고만 있으면 타이밍 성공으로 안 끝남");
            Run(0.2f);
            Assert.IsFalse(P1.Reloading);
            Assert.That(P1.AttackCount, Is.GreaterThan((uint)shotgun.magazineSize), "장전 뒤에도 누르고 있으면 이어서 연사");
        }

        [Test]
        public void Shotgun_KnocksTheMonsterBackALittle_NotThroughWalls()
        {
            _monsters.common.invulnerableDuringEmergence = false;
            foreach (var m in _monsters.monsters) m.maxHp = 100000;
            Begin(Empty());
            P1.Receive(new LanInput { WeaponSlot = 2, AimYaw = 180f });
            Run(0.3f);
            var monster = _battle.Spawn(P1.Position + Vector3.back * 5f, MonsterKind.Melee, false); // 등장 전이라 스스로 안 움직임
            var start = monster.Position;
            P1.Receive(new LanInput { WeaponSlot = 2, AimYaw = 180f, FireCount = 1 });
            Run(0.4f);
            Assert.AreEqual(1u, P1.AttackCount);
            Assert.That(start.z - monster.Position.z, Is.InRange(0.5f, LanBattle.ShotgunKnockback + 0.01f), "맞은 방향으로 펠릿 합쳐 1.2m 안");
            Assert.That(Mathf.Abs(monster.Position.x - start.x), Is.LessThan(0.3f));

            monster.Knock(Vector3.right * 100f);
            monster.ApplyKnock();
            Assert.That(monster.Position.x, Is.LessThan(18f), "벽에 막힘");
        }

        [Test]
        public void Shots_KillAndGiveCredit_WhileWallsBlock()
        {
            _monsters.common.invulnerableDuringEmergence = false;
            Begin(Empty());
            var monster = _battle.Spawn(P1.Position + Vector3.back * 6f, MonsterKind.Melee, false);
            P1.Receive(new LanInput { Fire = true, AimYaw = 180f });
            Run(0.75f);
            Assert.IsTrue(monster.Dead);
            Assert.AreEqual(0, _battle.Monsters.Count);
            Assert.AreEqual(1u, P1.Kills);
            Assert.AreEqual(1u, _battle.TeamKills);
            P1.Receive(new LanInput { Fire = true, AimYaw = 90f }); // 시작방 옆벽
            while (_battle.TryTakeEvents(out _)) { }
            Run(1.5f);
            var ended = 0;
            while (_battle.TryTakeEvents(out var events)) ended += events.ShotEnds.Count;
            Assert.That(ended, Is.GreaterThan(0), "벽에서 끝남");
        }

        // 플레이어 탄은 rangeUnits(피해 감쇠 기준, 소총 30·산탄 15)를 넘어 펠릿마다 첫 벽까지 가서 끝남. LanShot.Range 는 유한한 비행 한도 (ServerBattleTests 와 같음)
        [TestCase(false)]
        [TestCase(true)]
        public void PlayerShots_FlyPastDamageRangeToTheFirstWall(bool shotgun)
        {
            var weapon = _players.weapons.First(w => w.slot == (shotgun ? 2 : 1));
            Begin(Empty());
            var physics = PhysicsSceneExtensions.GetPhysicsScene(_scene);
            var mask = ~(LayerMask.GetMask("Character") | Physics.IgnoreRaycastLayer);
            float Wall(Vector3 from, float yaw) =>
                physics.Raycast(from, Quaternion.Euler(0f, yaw, 0f) * Vector3.forward, out var hit, float.PositiveInfinity, mask, QueryTriggerInteraction.Ignore) ? hit.distance : 0f;
            // 시작 자리와 아레나 가운데 중 가장 먼 벽 쪽 (고르기만 하므로 가슴 높이는 대략)
            var arena = false;
            float yaw = 0f, farthest = 0f;
            for (var y = 0f; y < 360f; y += 10f)
            {
                var start = Wall(P1.Position + Vector3.up * 0.3f, y);
                var middle = Wall(_stage.Arena.center + Vector3.up * 1.3f, y);
                if (start > farthest) (arena, yaw, farthest) = (false, y, start);
                if (middle > farthest) (arena, yaw, farthest) = (true, y, middle);
            }
            Assert.That(farthest, Is.GreaterThan(weapon.rangeUnits + 1f), "테스트 자리: 피해 사거리보다 먼 벽");
            if (arena) P1.Place(_stage.Arena.center);
            var input = shotgun ? new LanInput { WeaponSlot = 2 } : new LanInput { WeaponSlot = 1 };
            input.AimYaw = yaw;
            P1.Receive(input); // 첫 입력은 누름 기준
            Run(0.5f);
            while (_battle.TryTakeEvents(out _)) { }
            input.FireCount = 1;
            P1.Receive(input);
            Run(LanBattle.ShotFlightMin / weapon.projectileSpeedUnitsPerSecond + 1f); // 펠릿마다 벽 거리가 달라 최소 한도를 다 날 시간
            var fired = new System.Collections.Generic.List<LanShot>();
            var ends = new System.Collections.Generic.Dictionary<uint, Vector3>();
            while (_battle.TryTakeEvents(out var events))
            {
                fired.AddRange(events.Shots);
                foreach (var end in events.ShotEnds) ends[end.ShotId] = end.Position;
            }
            Assert.AreEqual(1, fired.Count, "한 번 발사");
            var shot = fired[0];
            Assert.AreEqual(weapon.Pellets, shot.Yaws.Length);
            var reached = 0f;
            for (int i = 0; i < shot.Yaws.Length; i++)
            {
                var wall = Wall(shot.Origin, shot.Yaws[i]);
                if (wall <= 0f) continue; // 벽이 없는 쪽은 유한 한도에서 사라짐
                Assert.IsTrue(ends.TryGetValue(shot.FirstId + (uint)i, out var end), $"펠릿 {i} 끝 이벤트");
                Assert.That(Vector3.Distance(shot.Origin, end), Is.EqualTo(wall).Within(0.05f), $"펠릿 {i} 는 첫 벽에서 끝남");
                reached = Mathf.Max(reached, wall);
            }
            Assert.That(reached, Is.GreaterThan(weapon.rangeUnits), "피해 사거리 너머 벽까지 감");
            Assert.That(shot.Range, Is.GreaterThanOrEqualTo(LanBattle.ShotFlightMin).And.GreaterThan(reached).And.LessThan(10000f), "유한한 비행 한도");
        }

        [Test]
        public void Blade_KillHealsTheKillerOnly()
        {
            _monsters.common.invulnerableDuringEmergence = false;
            _players.health.initialHp = 50;
            Begin(Empty());
            _battle.Spawn(P1.Position + Vector3.back * 2.5f, MonsterKind.Melee, false);
            P1.Receive(new LanInput { WeaponSlot = 3, AimYaw = 180f });
            Run(0.3f);
            P1.Receive(new LanInput { WeaponSlot = 3, AimYaw = 180f, FireCount = 1 });
            Run(1f);
            Assert.AreEqual(1u, P1.Kills);
            Assert.AreEqual(50 + _players.fleshPickup.hpPerItem, P1.Hp);
            Assert.AreEqual(50, P2.Hp);
        }

        [Test]
        public void Monsters_ChaseAndDownPlayers_ThenReviveOrFail()
        {
            _players.health.initialHp = 10;
            Begin(Empty());
            _battle.Spawn(P1.Position + Vector3.back * 5f, MonsterKind.Melee, false);
            Run(6f, () => { if (!P1.Downed) P2.Receive(Toward(P2.Position, P1.Position + Vector3.forward * 1f)); });
            Assert.IsTrue(P1.Downed, "근거리 공격 피해");

            // 다른 몬스터가 방해하지 않게 새 판에서 소생만
            SetUpAgain();
            P1.Hit(1000f);
            Run(2.1f, () => P2.Receive(new LanInput { Interact = true }));
            Assert.IsTrue(P1.Downed, "떨어져 있으면 소생 안 됨");
            Run(0.5f, () => P2.Receive(Toward(P2.Position, P1.Position)));
            Run(_players.revive.holdSeconds + 0.1f, () => P2.Receive(new LanInput { Interact = true }));
            Assert.IsFalse(P1.Downed);
            Assert.AreEqual(_players.revive.restoredHp, P1.Hp);

            Run(_players.revive.invulnerabilitySeconds + 0.1f, () => P2.Receive(new LanInput()));
            P1.Hit(1000f);
            Run(5.2f);
            Assert.AreEqual(LanPhase.Failed, _battle.Phase, "소생 제한 시간");
            Assert.IsTrue(_battle.Finished);
        }

        // ServerBattleTests 와 같은 규칙: 쓰러지면 진행 중 행동 취소, 쓰러진 동안 입력은 무시(누름 횟수는 기준만), 소생 뒤 새 입력은 정상
        [Test]
        public void Downed_CancelsActionsAndIgnoresInputUntilRevived()
        {
            Begin(Empty());
            P1.Receive(new LanInput { WeaponSlot = 1 }); // 첫 입력은 누름 기준
            Run(0.5f);
            P1.Receive(new LanInput { WeaponSlot = 1, FireCount = 1 });
            Run(0.05f);
            P1.Receive(new LanInput { WeaponSlot = 1, FireCount = 1, ReloadCount = 1 });
            Run(0.05f);
            Assert.AreEqual(1u, P1.AttackCount);
            Assert.IsTrue(P1.Reloading, "재장전 중");

            // 다음 스텝에 실행될 누름·홀드가 남은 채로 쓰러짐
            P1.Receive(new LanInput { WeaponSlot = 3, FireCount = 2, ReloadCount = 1, DashCount = 1, Fire = true, Interact = true, MoveX = 1f });
            P1.Hit(1000000f);
            Assert.IsTrue(P1.Downed);
            Assert.IsFalse(P1.Reloading, "재장전 취소");
            Assert.IsFalse(P1.Interacting, "구조(상호작용) 홀드 중단");

            var downedAt = P1.Position;
            P1.Receive(new LanInput { WeaponSlot = 3, FireCount = 5, ReloadCount = 4, DashCount = 3, UltimateCount = 2, Fire = true, Interact = true, MoveX = 1f, AimYaw = 90f });
            Run(0.5f + _players.health.hitStunSeconds);
            Assert.AreEqual(1u, P1.AttackCount, "쓰러진 동안 공격 무시");
            Assert.That(Flat(P1.Position - downedAt), Is.LessThan(0.01f), "쓰러진 동안 이동·대시 무시");
            Assert.IsFalse(P1.Interacting, "쓰러진 동안 상호작용 무시");
            Assert.AreEqual(1, P1.Weapon.slot, "쓰러진 동안 무기 선택 무시");

            P1.Revive(0f);
            var start = P1.Position;
            Run(0.5f);
            Assert.AreEqual(1u, P1.AttackCount, "쓰러진 동안의 발사를 소생 뒤 재생하지 않음");
            Assert.AreEqual(1, P1.Weapon.slot);
            Assert.IsFalse(P1.Reloading, "재장전도 재생하지 않음");
            Assert.That(Flat(P1.Position - start), Is.LessThan(0.01f), "이동·대시도 재생하지 않음");

            P1.Receive(new LanInput { WeaponSlot = 1, FireCount = 6, ReloadCount = 4, DashCount = 3, UltimateCount = 2, MoveX = 1f });
            Run(0.5f);
            Assert.AreEqual(2u, P1.AttackCount, "소생 뒤 새 누름은 한 번 실행");
            Assert.That(P1.Position.x - start.x, Is.GreaterThan(0.5f), "소생 뒤 이동은 정상");
        }

        static float Flat(Vector3 v) => new Vector2(v.x, v.z).magnitude;

        [Test]
        public void Rage_FollowsTeamDistanceAndDownedRule()
        {
            Begin(Quiet());
            var arena = _stage.Arena.center;
            void Apart(float distance)
            {
                P1.Place(arena);
                P2.Place(arena + Vector3.right * distance);
                Run(_players.teamDistance.transitionHoldSeconds + 0.1f); // 단계가 바뀔 때까지
            }
            float Change(float seconds) { var before = P1.Rage; Run(seconds); return P1.Rage - before; }
            Apart(10f);
            Assert.AreEqual(8f, Change(1f), 0.01f, "멀면 초당 +8");
            Assert.AreEqual(P1.Rage, P2.Rage);
            Apart(6f);
            Assert.AreEqual(4f, Change(1f), 0.01f, "중간은 초당 +4");
            P1.Rage = P2.Rage = 50f;
            Apart(1f); // 소생 거리 안
            Assert.AreEqual(-10f, Change(1f), 0.01f, "가까우면 초당 -10");
            Run(6f);
            Assert.AreEqual(0f, P1.Rage, "0 아래로 안 내려감");

            P1.Hit(1000f);
            Run(0.1f);
            Assert.AreEqual(20f, Change(1f), 0.01f, "한 명이 쓰러지면 초당 +20");
            P1.Rage = P2.Rage = 40f;
            Run(_players.revive.holdSeconds + 0.1f, () => P2.Receive(new LanInput { Interact = true }));
            Assert.IsFalse(P1.Downed);
            Assert.AreEqual(0f, P1.Rage, "소생된 사람은 0");
            Assert.That(P2.Rage, Is.InRange(70f, 82f), "구한 사람은 오른 게이지에서 다시 줄어듦");
        }

        [Test]
        public void Rage_FullGaugeKillsAndFails_NotOutsideCombat()
        {
            var max = _players.rage.maxGauge;
            Begin(Empty());
            P1.Place(_stage.Arena.center);
            P2.Place(_stage.Arena.center + Vector3.right * 10f);
            P1.Rage = P2.Rage = max - 1f;
            Run(3f);
            Assert.AreEqual(max - 1f, P1.Rage, "싸우지 않는 동안은 멀어도 오르지 않음");

            Begin(Quiet());
            P1.Place(_stage.Arena.center);
            P2.Place(_stage.Arena.center + Vector3.right * 10f);
            Run(1f);
            Assert.AreEqual(LanPhase.Waves, _battle.Phase);
            P1.Rage = max - 4f;
            P2.Rage = 0f;
            Run(0.4f);
            Assert.IsFalse(P1.Downed, "가득 차기 전");
            Run(0.2f);
            Assert.IsTrue(P1.Downed);
            Assert.AreEqual(0f, P1.Hp);
            Assert.AreEqual(0f, P1.ToState().ReviveSecondsLeft, "소생할 시간이 없음");
            Assert.IsFalse(P2.Downed, "게이지가 안 찬 동료는 서 있음");
            Assert.AreEqual(LanPhase.Failed, _battle.Phase);
            Assert.AreEqual(N3.Client.Battle.CharacterMotion.RageDeathReason, _battle.FailReason);
        }

        [Test]
        public void ActiveReload_OneTryPerReload_FinishesOnlyInsideTheWindow()
        {
            Begin(Empty());
            uint fires = 0, reloads = 0;
            void Send() => P1.Receive(new LanInput { WeaponSlot = 1, FireCount = fires, ReloadCount = reloads });
            void Click() { fires++; Send(); Run(0.04f); }
            void ShootAndReload() { Click(); Run(0.5f); reloads++; Send(); Run(0.04f); Assert.IsTrue(P1.Reloading); }
            var rifle = P1.Weapon;
            Send(); // 첫 입력은 누름 횟수의 기준
            Run(0.1f);

            ShootAndReload();
            Click();
            Assert.IsTrue(P1.Reloading, "시작 직후 클릭은 시도로 안 셈");
            Run(rifle.reloadSeconds * 0.57f - 0.08f);
            Click();
            Assert.IsFalse(P1.Reloading, "성공 구간에서 누르면 바로 끝남");
            Assert.AreEqual(rifle.magazineSize, P1.Ammo);
            Assert.AreEqual(1u, P1.AttackCount, "재장전 클릭은 발사가 아님");

            ShootAndReload();
            Run(rifle.reloadSeconds * 0.35f - 0.04f);
            Click();
            Run(rifle.reloadSeconds * 0.22f - 0.04f);
            Click();
            Assert.IsTrue(P1.Reloading, "놓친 뒤에는 구간 안에서 눌러도 안 됨");
            Run(rifle.reloadSeconds * 0.43f + 0.1f);
            Assert.IsFalse(P1.Reloading, "놓쳐도 원래 시간에 끝남");
            Assert.AreEqual(rifle.magazineSize, P1.Ammo);
            Assert.AreEqual(2u, P1.AttackCount);
        }

        [Test]
        public void RageBonus_RaisesDamageAndFireRateByStageAndDistance()
        {
            var rage = _players.rage;
            Assert.AreEqual(new[] { 0f, 0.1f, 0.2f, 0.35f }, new[] { 24.9f, 25f, 50f, 100f }.Select(g => rage.AtStage(g, rage.damageBonusFractions)).ToArray());
            float Damage(float apart, float gauge, bool down = false)
            {
                SetUpAgain();
                P1.Place(_stage.Arena.center);
                P2.Place(_stage.Arena.center + Vector3.right * apart);
                if (down) P2.Hit(1000f);
                var monster = _battle.Spawn(_stage.Arena.center + Vector3.back * 8f, MonsterKind.Melee, false);
                while (monster.Invulnerable) Run(0.1f); // 등장 중에는 무적
                P1.Rage = gauge;
                var before = monster.Hp;
                _battle.DamageMonster(P1, monster, 10f, false);
                return before - monster.Hp;
            }
            Assert.AreEqual(13.5f, Damage(10f, 100f), 0.001f, "멀면 전부");
            Assert.AreEqual(11.75f, Damage(6f, 100f), 0.001f, "중간은 절반");
            Assert.AreEqual(10f, Damage(1f, 100f), 0.001f, "가까우면 없음");
            Assert.AreEqual(13.5f, Damage(10f, 100f, true), 0.001f, "동료가 쓰러져 있어도 거리 규칙 그대로");
            P1.Rage = 90f; // 가득 차면 사망
            _battle.RemovePlayer(2);
            Run(0.1f);
            Assert.AreEqual(0f, _battle.RageBonus(P1, rage.damageBonusFractions), "혼자 남으면 없음");

            uint Shots(float gauge)
            {
                SetUpAgain();
                P1.Place(_stage.Arena.center);
                P2.Place(_stage.Arena.center + Vector3.right * 10f);
                Run(0.5f);
                var before = P1.AttackCount;
                Run(2f, () => { P1.Rage = gauge; P1.Receive(new LanInput { WeaponSlot = 1, Fire = true }); }); // 2초면 탄창(30발) 안에서 끝남
                return P1.AttackCount - before;
            }
            Assert.AreEqual(0.15f, rage.AtStage(100f, rage.attackSpeedBonusFractions), "최대 단계 공속 +15%");
            var rifle = _players.weapons.First(w => w.id == "rifle");
            // 2초 동안 기대 발수, 첫 발 타이밍 때문에 +1발까지 허용
            uint Expected(float gauge) => (uint)Mathf.RoundToInt(2f * (1f + rage.AtStage(gauge, rage.attackSpeedBonusFractions)) / rifle.attackIntervalSeconds);
            var normal = Shots(0f);
            var raged = Shots(90f); // 가득 차기 전의 최대 단계
            Assert.That(normal, Is.InRange(Expected(0f), Expected(0f) + 1), "기본 연사");
            Assert.That(raged, Is.InRange(Expected(90f), Expected(90f) + 1), "분노 최대 연사");
            Assert.That(raged, Is.GreaterThan(normal), "분노가 연사를 올림");
        }

        [Test]
        public void GunBalance_MatchesTunedRateAndProjectileSpeed()
        {
            var rifle = _players.weapons.First(w => w.id == "rifle");
            var shotgun = _players.weapons.First(w => w.id == "shotgun");
            Assert.AreEqual(0.10f, rifle.attackIntervalSeconds, 0.0001f, "소총 0.125초에서 25% 빨라짐");
            Assert.AreEqual(0.60f, shotgun.attackIntervalSeconds, 0.0001f, "산탄총 0.75초에서 25% 빨라짐");
            Assert.AreEqual(45f, rifle.projectileSpeedUnitsPerSecond, 0.0001f);
            Assert.AreEqual(45f, shotgun.projectileSpeedUnitsPerSecond, 0.0001f);
            Assert.AreEqual(30f, rifle.rangeUnits, 0.0001f);
            Assert.AreEqual(15f, shotgun.rangeUnits, 0.0001f);
            Assert.AreEqual(4f, shotgun.DamageAt(15f), 0.0001f, "최대 사거리에서 8의 50%");
            Assert.IsTrue(shotgun.Automatic, "산탄총은 자동 연사");
        }

        void SetUpAgain()
        {
            TearDown();
            SetUp();
            Begin(Empty());
            Run(0.2f);
        }

        [Test]
        public void RangedMonster_ShotHitsAndBladeGuards()
        {
            _players.health.initialHp = 100;
            Begin(Empty());
            _battle.Spawn(P1.Position + Vector3.back * 6f, MonsterKind.Ranged, false);
            _battle.RemovePlayer(2);
            Run(5f);
            Assert.AreEqual(90, P1.Hp, "부채꼴 세 발 중 가운데 한 발");
        }

        [Test]
        public void FullSnapshot_FitsOneUnreliablePacket()
        {
            Begin(Empty());
            for (int i = 0; i < 50; i++) _battle.Spawn(_stage.Arena.center, MonsterKind.Melee, false);
            var sent = _battle.Snapshot(uint.MaxValue);
            for (int i = 0; i < sent.Monsters.Length; i++) { sent.Monsters[i].Id += 400; sent.Monsters[i].AttackCount = 200; }
            using var writer = NetworkWriterPool.Get();
            writer.Write(sent);
            Assert.That(writer.Position, Is.LessThan(1150), "LanHost.ManyMonsters 마릿수까지는 패킷 하나");
            using var reader = NetworkReaderPool.Get(writer.ToArraySegment());
            var received = reader.Read<LanSnapshot>();
            Assert.AreEqual(50, received.Monsters.Length);
            Assert.That(Vector3.Distance(received.Monsters[49].Position, _battle.Monsters[49].Position), Is.LessThan(0.02f));
            Assert.AreEqual(P2.Position, received.Players[1].Position);
        }

        [Test]
        public void Player_CanJoinAndLeaveDuringTheBattle()
        {
            Begin();
            Run(0.5f);
            _battle.RemovePlayer(2);
            Run(0.5f);
            Assert.AreEqual(1, _battle.Snapshot(_tick).Players.Length);
            _battle.AddPlayer(2);
            Run(0.5f);
            Assert.AreEqual(_players.health.initialHp, P2.Hp);
            P2.Receive(new LanInput { MoveX = float.NaN });
            Run(0.1f);
            Assert.IsTrue(float.IsFinite(P2.Position.x), "잘못된 입력은 버림");
        }

        [Test]
        public void ObjectiveTimeout_Fails()
        {
            _players.health.initialHp = _players.health.maxHp = 1000000;
            Begin(Map(1f));
            Play(60f, () => _battle.Phase == LanPhase.Failed, solve: false);
            Assert.AreEqual(LanPhase.Failed, _battle.Phase);
        }

        [Test]
        public void WholeRoom_WavesObjectiveDoorAndNextRoom()
        {
            _players.health.initialHp = _players.health.maxHp = 1000000;
            Begin();
            int mostAlive = 0, mostRanged = 0;
            var biggest = 0;
            Play(180f, () =>
            {
                if (_battle.Phase == LanPhase.Waves)
                {
                    mostAlive = Mathf.Max(mostAlive, _battle.Monsters.Count);
                    mostRanged = Mathf.Max(mostRanged, _battle.Monsters.Count(m => m.Ranged));
                }
                if (_battle.Phase == LanPhase.Cleared) Open(exit: true);
                using (var writer = NetworkWriterPool.Get())
                {
                    writer.Write(_battle.Snapshot(_tick));
                    biggest = Mathf.Max(biggest, writer.Position);
                }
                foreach (var p in _battle.Players) Assert.That(p.Position.y, Is.InRange(0f, 1f), "바닥을 벗어남 " + p.Position);
                return _battle.Finished;
            }, solve: true);
            Assert.AreEqual(LanPhase.Complete, _battle.Phase, _battle.FailReason);
            Assert.AreEqual(4, mostAlive, "동시 수 상한");
            Assert.AreEqual(1, mostRanged, "원거리 상한");
            Assert.That(_battle.TeamKills, Is.GreaterThanOrEqualTo(20u));
            Debug.Log($"[LanBattleTests] {_battle.Now:0}초, 처치 {_battle.TeamKills}, 가장 큰 스냅샷 {biggest}바이트");
        }

        // 대시·재장전·교체·공격이 겹치는 순서마다: 누른 만큼만 실행되고 탄약·스태미나는 한 번씩만 줄어듦. 마지막 스텝까지 떼면 더 나가지 않음
        [Test]
        public void OverlappingInputs_RunOnceEach_AndReleaseStops([Values("dash,fire", "fire,dash", "dash,swap,fire", "swap,fire,dash", "fire,reload,fire", "reload,fire,swap", "fire,swap,reload")] string order)
        {
            _players.stamina.regenPerRealSecond = 0f;
            Begin(Empty());
            var input = new LanInput { WeaponSlot = 1 };
            P1.Receive(input); // 첫 입력은 누름 기준
            Run(0.5f);
            // 재장전이 의미 있게 한 발 비움
            input.FireCount++;
            P1.Receive(input);
            Run(0.5f);
            int full = _players.weapons.First(w => w.slot == 1).magazineSize, shots = (int)P1.AttackCount;
            var stamina = P1.Stamina;
            Assert.AreEqual(1, shots);
            Assert.AreEqual(full - 1, P1.Ammo);
            var dashes = 0;
            foreach (var action in order.Split(','))
            {
                if (action == "dash") { input.DashCount++; dashes++; }
                if (action == "fire") input.FireCount++;
                if (action == "reload") input.ReloadCount++;
                if (action == "swap") input.WeaponSlot = 2;
                P1.Receive(input);
                P1.Receive(input); // 같은 입력이 두 번 와도 (재전송) 한 번
                Run(1f / Hz);
            }
            Run(3f);
            Assert.That(stamina - P1.Stamina, Is.EqualTo(dashes * _players.dash.cost).Within(0.001f), "스태미나는 대시마다 한 번");
            int fired = (int)P1.AttackCount - shots;
            Assert.That(fired, Is.LessThanOrEqualTo(order.Split(',').Count(a => a == "fire")), "누른 수보다 많이 쏘지 않음");
            var weapon = _players.weapons.First(w => w.slot == P1.Weapon.slot);
            Assert.That(P1.Ammo, Is.InRange(weapon.magazineSize - fired - 1, weapon.magazineSize), "탄약은 쏜 만큼만");
            Assert.IsFalse(P1.Reloading);

            input.Fire = true; // 연사 중 떼기
            input.WeaponSlot = 1;
            P1.Receive(input);
            Run(1f);
            input.Fire = false;
            P1.Receive(input);
            Run(1f / Hz);
            var stopped = P1.AttackCount;
            Run(1f);
            Assert.AreEqual(stopped, P1.AttackCount, "떼면 멈춤");
        }

        // 구조를 중간에 떼면 쓰러진 채 조작 차단, 다시 처음부터 채우면 소생하고 그 뒤에만 조작 복귀
        [Test]
        public void Revive_CancelledThenCompleted()
        {
            Begin(Empty());
            P2.Place(P1.Position + Vector3.right * 1f);
            P1.Hit(1000000f);
            var hold = _players.revive.holdSeconds;
            Run(hold * 0.6f, () => P2.Receive(new LanInput { Interact = true }));
            Assert.That(P1.ReviveDone, Is.GreaterThan(0f));
            var at = P1.Position;
            Run(0.3f, () => { P2.Receive(new LanInput()); P1.Receive(new LanInput { MoveX = 1f, Fire = true }); });
            Assert.IsTrue(P1.Downed, "취소하면 쓰러진 상태 유지");
            Assert.AreEqual(0f, P1.ReviveDone, "진행도 초기화");
            Assert.That(Flat(P1.Position - at), Is.LessThan(0.01f), "쓰러진 동안 조작 차단");
            Run(hold - 0.2f, () => P2.Receive(new LanInput { Interact = true }));
            Assert.IsTrue(P1.Downed, "처음부터 다시 채워야 함");
            Run(0.4f, () => P2.Receive(new LanInput { Interact = true }));
            Assert.IsFalse(P1.Downed);
            Run(0.5f, () => P1.Receive(new LanInput { MoveX = 1f }));
            Assert.That(P1.Position.x - at.x, Is.GreaterThan(1f), "소생 뒤 조작 복귀");
            Assert.IsFalse(_battle.Finished);
        }

        // 돌진: 조준 뒤 고정한 길로 사거리 끝까지 달리며 한 사람을 한 번만 맞힘. 벽이 있으면 앞에서 멈춤
        [Test]
        public void Charger_RunsItsLaneAndHitsOnce()
        {
            Begin(Empty());
            var data = _monsters.Find("charger");
            var center = _stage.Arena.center;
            P1.Place(center + Vector3.left * 1f);
            P2.Place(center + new Vector3(6f, 0f, 6f));
            var charger = _battle.Spawn(center + Vector3.left * 7f, MonsterKind.Charger, false);
            P1.Receive(Idle());
            var hp = P1.Hp;
            for (int i = 0; i < 6 * Hz && charger.AttackCount == 0; i++) Run(1f / Hz);
            Assert.AreEqual(1u, charger.AttackCount);
            var from = charger.Position;
            Run(data.attack.WindupSeconds - 0.1f);
            Assert.That(Flat(charger.Position - from), Is.LessThan(0.05f), "준비 동안 제자리");
            Assert.AreEqual(hp, P1.Hp);
            Run(data.attack.rangeUnits / data.attack.speedUnitsPerSecond + 0.3f);
            Assert.AreEqual(hp - data.attack.damagePerHit, P1.Hp, 0.001f, "지나가며 한 번");
            Assert.AreEqual(_players.health.initialHp, P2.Hp, "길 밖은 안 맞음");
            Assert.That(Flat(charger.Position - from), Is.EqualTo(data.attack.rangeUnits).Within(0.6f), "사거리 끝까지");
            var stopped = charger.Position;
            Run(data.attack.recoverySeconds - 0.4f);
            Assert.That(Flat(charger.Position - stopped), Is.LessThan(0.05f), "회복 동안 제자리");
            Assert.AreEqual(1u, charger.AttackCount);
            _battle.DamageMonster(P1, charger, 10000f, false);

            // 벽 앞의 사람에게: 벽을 넘지 않음
            var wall = center.x + _stage.Arena.extents.x;
            P1.Place(new Vector3(center.x + 8f, center.y, center.z));
            P2.Place(center + new Vector3(-8f, 0f, 6f));
            var second = _battle.Spawn(center + Vector3.right * 1f, MonsterKind.Charger, false);
            Run(6f);
            Assert.That(second.Position.x, Is.LessThan(wall + 1f), "벽에서 멈춤 " + second.Position);
            Assert.That(second.Position.y, Is.EqualTo(from.y).Within(0.1f));
        }

        LanMonster Caught(out Vector3 center)
        {
            Begin(Empty());
            center = _stage.Arena.center;
            P1.Place(center + Vector3.right * 5f);
            P2.Place(center + new Vector3(-2f, 0f, 7f));
            var grabber = _battle.Spawn(center + Vector3.left * 5f, MonsterKind.Grabber, false);
            grabber.Aim(P1);
            P1.Receive(Idle());
            P2.Receive(Idle());
            for (int i = 0; i < 6 * Hz && P1.Hold == null; i++) Run(1f / Hz);
            Assert.IsNotNull(P1.Hold, "붙잡힘");
            Assert.AreEqual(_players.health.initialHp - _monsters.Find("grabber").attack.damagePerHit, P1.Hp, 0.001f);
            return grabber;
        }

        // 붙잡힘: 앞 2.9m 로 끌려오고 이동·발사가 막힘. 좌우를 번갈아 8번 눌러야 풀리고, 누르고 있는 것은 세지 않음. 풀린 뒤 4초는 다시 안 잡힘
        [Test]
        public void Grabber_PullsBindsAndEscapes()
        {
            var grabber = Caught(out _);
            var attacks = P1.AttackCount;
            var input = Idle();
            input.Fire = true;
            P1.Receive(input);
            Run(GrabHold.PullSeconds + 0.1f);
            Assert.That(Flat(P1.Position - grabber.Position), Is.EqualTo(GrabHold.HoldDistance).Within(0.2f), "포획형 앞으로");
            Assert.That(Bound(P1), Is.InRange(2.7f, 3f), "화면에 남은 시간");
            var at = P1.Position;
            for (int press = 1; press <= 7; press++)
            {
                P1.Receive(Side(press % 2 == 0 ? 1f : -1f, press));
                P1.Receive(Side(press % 2 == 0 ? 1f : -1f, press)); // 같은 쪽을 누르고 있음
                Run(0.1f);
                Assert.AreEqual(press, P1.Hold.Presses);
            }
            Assert.That(Flat(P1.Position - at), Is.LessThan(0.05f), "이동 막힘");
            Assert.AreEqual(attacks, P1.AttackCount, "발사 막힘");
            P1.Receive(Side(1f, 8));
            Run(0.1f);
            Assert.IsNull(P1.Hold, "8번이면 풀림");
            Assert.AreEqual(0f, Bound(P1));
            P1.Receive(Idle());
            for (int i = 0; i < 3 * Hz; i++)
            {
                Run(1f / Hz);
                Assert.IsNull(P1.Hold, "막 풀려난 사람은 다시 안 잡힘");
            }
        }

        [Test]
        public void Grabber_TimesOutWithDamage_ButNotWhenAlone()
        {
            Caught(out _);
            var hp = P1.Hp;
            Run(GrabHold.PullSeconds + 2.9f);
            Assert.IsNotNull(P1.Hold);
            Run(0.3f);
            Assert.IsNull(P1.Hold, "3초 뒤 자동 해방");
            Assert.AreEqual(hp - GrabHold.TimeoutDamage, P1.Hp, 0.001f, "피해 한 번");

            Caught(out _);
            hp = P1.Hp;
            P2.Hit(1000000f, true);
            Run(GrabHold.PullSeconds + 1.7f);
            Assert.IsNull(P1.Hold, "혼자면 1.5초");
            Assert.AreEqual(hp, P1.Hp, 0.001f, "혼자면 피해 없음");
        }

        // 동료가 팔을 쏘거나 베면 풀림. 몸을 맞히지 않아도 되고, 죽이면 바로 풀림
        [TestCase(1u)]
        [TestCase(3u)]
        [TestCase(0u)]
        public void Grabber_MateFreesByArmOrKill(uint slot)
        {
            var grabber = Caught(out _);
            Run(GrabHold.PullSeconds + 0.1f);
            var arm = (P1.Position + grabber.Position) * 0.5f;
            P2.Place(new Vector3(arm.x + 0.5f, _stage.Arena.center.y, arm.z + 1.6f));
            var hp = grabber.Hp;
            if (slot == 0) _battle.DamageMonster(P2, grabber, 10000f, false);
            else
            {
                var input = Idle();
                input.WeaponSlot = (byte)slot;
                input.AimYaw = 180f;
                P2.Receive(input);
                Run(0.3f);
                Assert.IsNotNull(P1.Hold);
                input.FireCount++;
                input.Fire = slot == 1;
                P2.Receive(input);
            }
            Run(1f);
            Assert.IsNull(P1.Hold, "풀려남");
            Assert.IsFalse(P1.Downed);
            if (slot == 1) Assert.That(grabber.Hp, Is.EqualTo(hp), "팔에 맞은 탄은 몸 피해가 아님");
        }

        // 붙잡힌 사람이 나간 바로 그 스텝에 동료가 팔을 베어도 전투가 계속됨
        [Test]
        public void Grabber_HeldPlayerLeaves()
        {
            var grabber = Caught(out _);
            Run(GrabHold.PullSeconds + 0.1f);
            var arm = (P1.Position + grabber.Position) * 0.5f;
            P2.Place(new Vector3(arm.x + 0.5f, _stage.Arena.center.y, arm.z + 1.6f));
            var input = Idle();
            input.WeaponSlot = 3;
            input.AimYaw = 180f;
            P2.Receive(input);
            Run(0.3f);
            input.FireCount++;
            P2.Receive(input);
            Run(1f / Hz);
            _battle.RemovePlayer(P1.Id);
            Assert.DoesNotThrow(() => Run(1f));
            Assert.AreEqual(1, _battle.Players.Count);
            Assert.IsFalse(_battle.Grabbing && P2.Hold == null && grabber.AttackCount == 1, "나간 사람을 계속 붙잡고 있지 않음");
        }

        // 포획형은 한 번에 한 마리, 가까이에는 안 나옴
        [Test]
        public void Grabber_OneAtATime()
        {
            var map = Empty();
            map.spawnPolicy.waves = new[] { new MapDesignJson.Wave { waveNumber = 1, totalCount = 1, globalSpawnIntervalSeconds = 0.1f, maxConcurrentMonsters = 20, maxConcurrentRanged = 5 } };
            map.validation.normalMeleeCount = 1;
            map.startDelaySeconds = 0.1f;
            var hall = StageMapJson.Parse("{\"map\":{\"mapId\":\"t\",\"waves\":[{\"waveNumber\":1,\"monsters\":[{\"monsterType\":\"grabber\",\"spawnCount\":2,\"anchorName\":\"MonsterSpawn_North\"},{\"monsterType\":\"melee\",\"spawnCount\":3,\"anchorName\":\"MonsterSpawn_West\"}]}]}}", out var error);
            Assert.IsNull(error);
            BeginSecond(map, hall);
            int most = 0, melee = 0;
            var seen = new System.Collections.Generic.HashSet<uint>();
            for (int i = 0; i < 12 * Hz; i++)
            {
                _battle.Step(++_tick);
                var grabbers = 0;
                foreach (var monster in _battle.Monsters.ToArray())
                {
                    if (monster.Kind == MonsterKind.Grabber) grabbers++;
                    if (!seen.Add(monster.Id)) continue;
                    if (monster.Kind != MonsterKind.Grabber) { melee++; continue; }
                    foreach (var player in _battle.Players) Assert.That(Flat(player.Position - monster.Position), Is.GreaterThan(4.9f), "사람과 5m 이상");
                }
                most = Mathf.Max(most, grabbers);
                if (i == 6 * Hz)
                {
                    Assert.AreEqual(3, melee, "막혀 있는 동안 다른 종류가 먼저 다 나옴");
                    foreach (var monster in _battle.Monsters.ToArray())
                        if (monster.Kind == MonsterKind.Grabber) _battle.DamageMonster(P1, monster, 10000f, false);
                }
            }
            Assert.AreEqual(1, most);
            Assert.AreEqual(5, seen.Count, "두 번째는 첫째가 죽은 뒤");
        }

        static LanInput Idle() => new LanInput { WeaponSlot = 1 };
        static LanInput Side(float x, int seq) => new LanInput { WeaponSlot = 1, MoveX = x };
        static float Bound(LanPlayer player) => player.ToState().BoundSecondsLeft;

        void BeginSecond(MapDesignJson map, StageMapJson next)
        {
            _battle = new LanBattle(map, _players, _monsters, _stage, new System.Random(7), next);
            _battle.AddPlayer(1);
            _battle.AddPlayer(2);
            typeof(LanBattle).GetField("_room", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).SetValue(_battle, 2);
            P1.Place(_stage.SecondArena.center);
            P2.Place(_stage.SecondArena.center + Vector3.right * 2f);
        }

        // 1-1 → 1-2(앵커 스폰·레이저) → 둘 다 승강기에 타야 끝 → 2스테이지에서 각자 이동·발사
        [Test]
        public void SecondRoom_ThenLift_ThenStageTwo()
        {
            _players.health.initialHp = _players.health.maxHp = 1000000;
            var map = Empty();
            map.startDelaySeconds = 0.5f;
            map.validation.normalMeleeCount = 1;
            map.spawnPolicy.waves = new[] { new MapDesignJson.Wave { waveNumber = 1, totalCount = 1, globalSpawnIntervalSeconds = 0.1f, maxConcurrentMonsters = 5, maxConcurrentRanged = 1 } };
            var next = StageMapJson.Parse("{\"map\":{\"mapId\":\"t\",\"waves\":[{\"waveNumber\":1,\"monsters\":[" +
                "{\"monsterType\":\"melee\",\"spawnCount\":2,\"anchorName\":\"MonsterSpawn_West\"},{\"monsterType\":\"laser\",\"spawnCount\":1,\"anchorName\":\"MonsterSpawn_North\"}]}]}}", out var error);
            Assert.IsNull(error);
            _battle = new LanBattle(map, _players, _monsters, _stage, new System.Random(7), next);
            _battle.AddPlayer(1);
            _battle.AddPlayer(2);
            P1.Place(_stage.Arena.center);
            P2.Place(_stage.Arena.center + Vector3.right * 2f);
            int entered = 0, room = 1;
            var kinds = new System.Collections.Generic.Dictionary<uint, MonsterKind>();
            void Until(LanPhase phase, float seconds, bool kill)
            {
                for (int i = 0; i < seconds * Hz && _battle.Phase != phase && !_battle.Finished; i++)
                {
                    _battle.Step(++_tick);
                    if (_battle.Room != room) { entered++; room = _battle.Room; }
                    foreach (var monster in _battle.Monsters.ToArray())
                    {
                        if (_battle.Room == 2) kinds[monster.Id] = monster.Kind;
                        if (kill && !monster.Invulnerable) _battle.DamageMonster(P1, monster, 10000f, false);
                    }
                }
            }
            // 마지막 적이 남아 있으면 1-2 자리에 서 있어도 넘어가지 않음
            Until(LanPhase.Cleared, 3f, kill: false);
            P1.Place(_stage.SecondArena.center);
            Run(1f);
            Assert.AreEqual(1, _battle.Room, "완료 전에는 진입하지 않음");
            P1.Place(_stage.Arena.center);
            Until(LanPhase.Cleared, 10f, kill: true);
            Assert.AreEqual(LanPhase.Cleared, _battle.Phase, "1-1");
            P1.Place(_stage.SecondArena.center);
            P2.Place(_stage.SecondArena.center + Vector3.right * 2f);
            Until(LanPhase.Waves, 3f, kill: false);
            Assert.AreEqual(2, _battle.Room);
            Assert.AreEqual(2, _battle.Snapshot(_tick).Room);
            // 레이저가 쏠 때까지 살려 둠 (LAN 도 전용 서버와 같은 광선 이벤트)
            var beams = 0;
            for (int i = 0; i < 15 * Hz && beams == 0; i++)
            {
                _battle.Step(++_tick);
                foreach (var monster in _battle.Monsters) kinds[monster.Id] = monster.Kind;
                while (_battle.TryTakeEvents(out var events)) beams += events.Beams.Count;
            }
            Assert.AreEqual(1, beams, "레이저 광선");
            Until(LanPhase.Cleared, 20f, kill: true);
            Assert.AreEqual(LanPhase.Cleared, _battle.Phase, "1-2");
            CollectionAssert.AreEquivalent(new[] { MonsterKind.Melee, MonsterKind.Melee, MonsterKind.Laser }, kinds.Values);
            Assert.AreEqual(1, entered, "1-2 는 한 번만 시작");

            // 다리를 걸어 승강기까지. 한 명만 타면 출발하지 않음
            P1.Place(new Vector3(-0.8f, _stage.SecondArena.center.y, -67f));
            P2.Place(new Vector3(0.8f, _stage.SecondArena.center.y, -67f));
            var lift = new Vector3(0f, 0f, -96.2f);
            Run(4f, () => P1.Receive(Toward(P1.Position, lift + Vector3.left * 0.8f)));
            Assert.IsTrue(_stage.OnLift(P1.Position), "걸어서 승강기에 닿음 " + P1.Position);
            Assert.AreEqual(LanPhase.Cleared, _battle.Phase, "한 명만 타면 기다림");
            Run(4f, () => P2.Receive(Toward(P2.Position, lift + Vector3.right * 0.8f)));
            Assert.AreEqual(LanPhase.Complete, _battle.Phase, "둘 다 타면 끝 " + P2.Position);
            Assert.AreEqual("", _battle.FailReason ?? "");

            // 2스테이지: 각자 이동·발사하며 2-1 에 들어가 2-1 → 문 → 2-2 → 문 → 2-3 → 성공
            var scene = EditorSceneManager.OpenPreviewScene(N3.Client.Stage.StageTwo.ScenePath);
            try
            {
                N3.Client.Stage.StageTwo.Install(scene, 1);
                StageMapJson Hall(string kind, string anchor) => StageMapJson.Parse("{\"map\":{\"mapId\":\"t\",\"waves\":[{\"waveNumber\":1,\"monsters\":[{\"monsterType\":\"" + kind + "\",\"spawnCount\":1,\"anchorName\":\"MonsterSpawn_" + anchor + "\"}]}]}}", out _);
                var halls = LanStage.StageTwo(scene);
                map.startDelaySeconds = 10f;
                _battle = new LanBattle(map, _players, _monsters, halls, new System.Random(7), null, new[] { Hall("charger", "East"), Hall("grabber", "North"), Hall("melee", "West") });
                _battle.AddPlayer(1);
                _battle.AddPlayer(2);
                Run(0.5f);
                Assert.AreEqual(3, _battle.Snapshot(_tick).Room);
                foreach (var player in _battle.Players)
                    Assert.That(player.Position.y - LanPlayer.Height * 0.5f, Is.InRange(-0.02f, 0.1f), "승강기 바닥에 섬 " + player.Position);
                P1.Receive(new LanInput { WeaponSlot = 1 });
                P2.Receive(new LanInput { WeaponSlot = 1 });
                Run(4f, () =>
                {
                    P1.Receive(new LanInput { MoveZ = 1f, WeaponSlot = 1, Fire = true });
                    P2.Receive(new LanInput { MoveZ = 0.5f, WeaponSlot = 1, Fire = true });
                });
                Assert.AreEqual(LanPhase.StartDelay, _battle.Phase, "2-1 에 들어감");
                Assert.That(P1.Position.z, Is.GreaterThan(0f), "다리를 지나 2-1 안으로 " + P1.Position);
                Assert.That(P2.Position.z, Is.GreaterThan(-12f), "각자 움직임 " + P2.Position);
                Assert.That(P1.AttackCount, Is.GreaterThan(5u));
                Assert.That(P2.AttackCount, Is.GreaterThan(5u));
                Run(6f, () => P1.Receive(new LanInput { MoveX = 1f, MoveZ = 1f }));
                Assert.That(P1.Position.x, Is.LessThan(17.1f), "둘레 벽에 막힘");
                Assert.That(P1.Position.z, Is.LessThan(15.1f));
                Assert.That(P1.Position.y, Is.InRange(0.9f, 1.1f), "떨어지지 않음");
                kinds.Clear();
                room = 3;
                Until(LanPhase.Cleared, 20f, kill: true);
                Assert.AreEqual((3, LanPhase.Cleared), (_battle.Room, _battle.Phase), "2-1");
                P1.Place(new Vector3(0f, 0f, 12f));
                Run(6f, () => P1.Receive(new LanInput { MoveZ = 1f, WeaponSlot = 1 }));
                Assert.AreEqual(4, _battle.Room, "열린 문으로 걸어서 2-2 " + P1.Position);
                for (int i = 0; i < 60 * Hz && !_battle.Finished; i++)
                {
                    if (_battle.Phase == LanPhase.Cleared && i % (6 * Hz) == 0)
                    {
                        P1.Place(new Vector3(0f, 0f, 62f));
                        P1.Receive(new LanInput { MoveZ = 1f, WeaponSlot = 1 });
                    }
                    _battle.Step(++_tick);
                    foreach (var monster in _battle.Monsters.ToArray())
                    {
                        Assert.That(monster.Position.z, _battle.Room == 4 ? Is.InRange(35f, 66f) : Is.InRange(85f, 116f), "그 방 자리에 스폰");
                        if (!monster.Invulnerable) _battle.DamageMonster(P1, monster, 10000f, false);
                    }
                }
                Assert.AreEqual((5, LanPhase.Complete), (_battle.Room, _battle.Phase), "2-3 까지 깨면 성공");
            }
            finally { EditorSceneManager.ClosePreviewScene(scene); }
        }

        // 두 사람이 아레나로 가서 가장 가까운 몬스터를 쏘고, 목표 단계면 문으로 가 열고 다음 방으로 감
        void Play(float seconds, Func<bool> done, bool solve)
        {
            for (int i = 0; i < seconds * Hz && !done(); i++)
            {
                foreach (var player in _battle.Players)
                {
                    var goal = new Vector3(player.Id == 1 ? -3f : 3f, 0f, 0f);
                    if (solve && _battle.Phase == LanPhase.Objective) goal = _stage.Gimmick + Vector3.forward * 2f;
                    if (_battle.Phase == LanPhase.Cleared) goal = new Vector3(0f, 0f, player.Position.z - 3f);
                    if (player.Position.z > 16f) goal = new Vector3(0f, 0f, 14f);
                    var input = Toward(player.Position, goal);
                    var target = _battle.Monsters.OrderBy(m => (m.Position - player.Position).sqrMagnitude).FirstOrDefault();
                    if (target != null)
                    {
                        var to = target.Position - player.Position;
                        input.AimYaw = Mathf.Atan2(to.x, to.z) * Mathf.Rad2Deg;
                        input.Fire = true;
                    }
                    input.Interact = true;
                    player.Receive(input);
                }
                _battle.Step(++_tick);
            }
        }
    }
}
