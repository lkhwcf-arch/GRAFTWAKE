using System.Linq;
using N3.Client.Flow;
using N3.Protocol.V1;
using N3.Server;
using N3.Shared.Content;
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using PlayerInput = N3.Protocol.V1.PlayerInput;

namespace N3.Client.Tests
{
    /// <summary>
    /// 전용 전투 서버 판정(ServerBattle)과 방 연결(BattleRoom)을 실제 Stage1 씬과 수치 데이터로 확인합니다.
    /// 서버 빌드처럼 클라이언트 스크립트가 하던 일(문 콜라이더·테스트 큐브)은 ServerStage 가 대신하므로, LAN 테스트와 달리 씬을 직접 고치지 않습니다.
    /// </summary>
    public sealed class ServerBattleTests
    {
        const int Hz = 30;
        const string A = "player-a", B = "player-b";

        Scene _scene;
        ServerStage _stage;
        PlayerBalance _players;
        MonsterBalance _monsters;
        ServerBattle _battle;
        uint _tick;

        [SetUp]
        public void SetUp()
        {
            _scene = EditorSceneManager.OpenPreviewScene(SceneFlow.DefaultBattleScene);
            _players = BalanceJson.LoadPlayer();
            _monsters = BalanceJson.LoadMonsters();
            _tick = 0;
        }

        [TearDown]
        public void TearDown() => EditorSceneManager.ClosePreviewScene(_scene);

        void Begin(MapDesignJson map, bool autoOpen = false, StageMapJson next = null)
        {
            _stage = ServerStage.Prepare(_scene, "door_interaction", autoOpen);
            _battle = new ServerBattle(map, _players, _monsters, _stage, new System.Random(7), next);
            _battle.AddPlayer(A, 1);
            _battle.AddPlayer(B, 2);
        }

        void Run(float seconds)
        {
            for (int i = 0; i < Mathf.RoundToInt(seconds * Hz); i++) _battle.Step(++_tick);
        }

        ServerPlayer P1 => _battle.Find(A);
        ServerPlayer P2 => _battle.Find(B);

        static PlayerInput Toward(Vector3 from, Vector3 to)
        {
            var d = Vector3.ClampMagnitude(new Vector3(to.x - from.x, 0f, to.z - from.z), 1f);
            return new PlayerInput { MoveX = d.x, MoveZ = d.z, WeaponSlot = 1 };
        }

        static MapDesignJson Empty() => new MapDesignJson { downedPolicy = { reviveWindow = { durationSeconds = 5f } } };

        [Test]
        public void Move_FollowsBalanceSpeedAndStopsAtWalls()
        {
            Begin(Empty());
            Run(0.5f);
            var start = P1.Position;
            P1.Receive(new PlayerInput { MoveZ = -1f });
            Run(1f);
            Assert.That(start.z - P1.Position.z, Is.EqualTo(_players.movement.baseSpeedUnitsPerSecond).Within(0.2f));
            Assert.That(P1.Position.y, Is.EqualTo(start.y).Within(0.05f), "바닥 위");
            P1.Receive(new PlayerInput { MoveX = 1f });
            Run(10f);
            Assert.That(P1.Position.x, Is.LessThan(18f), "벽에 막힘");
            P1.Receive(new PlayerInput { MoveX = float.NaN, MoveZ = 1f });
            Run(0.2f);
            Assert.IsTrue(float.IsFinite(P1.Position.x), "잘못된 입력은 버림");
        }

        [Test]
        public void Presses_CountFromTheFirstInput()
        {
            Begin(Empty());
            P1.Receive(new PlayerInput { WeaponSlot = 2, FireCount = 9 }); // 첫 입력의 횟수는 기준값
            Run(0.5f);
            Assert.AreEqual(0u, P1.AttackCount);
            P1.Receive(new PlayerInput { WeaponSlot = 2, FireCount = 10 });
            Run(1f);
            Assert.AreEqual(1u, P1.AttackCount, "한 번 누름 = 한 번");
            Assert.IsTrue(_battle.TryTakeEvents(out var events));
            Assert.AreEqual(A, events.Shots.Single().PlayerId);
            Assert.AreEqual(_players.weapons.First(w => w.slot == 2).Pellets, events.Shots.Single().Yaws.Count);
        }

        [Test]
        public void WeaponSwap_DoesNotShortenTheAttackInterval()
        {
            Begin(Empty());
            P1.Receive(new PlayerInput { WeaponSlot = 2 }); // 첫 입력은 누름 기준
            Run(0.5f);
            P1.Receive(new PlayerInput { WeaponSlot = 2, FireCount = 1 });
            Run(0.05f);
            Assert.AreEqual(1u, P1.AttackCount, "산탄 한 발 (간격 0.75초)");
            P1.Receive(new PlayerInput { WeaponSlot = 3, FireCount = 1 }); // 칼로 바꿨다가
            Run(0.05f);
            P1.Receive(new PlayerInput { WeaponSlot = 2, FireCount = 1 }); // 바로 산탄으로
            Run(0.2f); // 교체 0.15초는 지남
            P1.Receive(new PlayerInput { WeaponSlot = 2, FireCount = 2 });
            Run(0.05f);
            Assert.AreEqual(1u, P1.AttackCount, "바꿔도 0.75초 전에는 다시 못 쏨 (전에는 교체 끝나면 발사)");
            Run(0.5f);
            P1.Receive(new PlayerInput { WeaponSlot = 2, FireCount = 3 });
            Run(0.05f);
            Assert.AreEqual(2u, P1.AttackCount, "간격이 지나면 발사");
        }

        // 쓰러지면 진행 중 행동 취소, 쓰러진 동안 입력은 무시(누름 횟수는 기준만), 소생 뒤 새 입력은 정상
        [Test]
        public void Downed_CancelsActionsAndIgnoresInputUntilRevived()
        {
            Begin(Empty());
            P1.Receive(new PlayerInput { WeaponSlot = 1 }); // 첫 입력은 누름 기준
            Run(0.5f);
            P1.Receive(new PlayerInput { WeaponSlot = 1, FireCount = 1 });
            Run(0.05f);
            P1.Receive(new PlayerInput { WeaponSlot = 1, FireCount = 1, ReloadCount = 1 });
            Run(0.05f);
            Assert.AreEqual(1u, P1.AttackCount);
            Assert.IsTrue(P1.Reloading, "재장전 중");

            // 다음 스텝에 실행될 누름·홀드가 남은 채로 쓰러짐
            P1.Receive(new PlayerInput { WeaponSlot = 3, FireCount = 2, ReloadCount = 1, DashCount = 1, Fire = true, Interact = true, MoveX = 1f });
            P1.Hit(1000000f);
            Assert.IsTrue(P1.Downed);
            Assert.IsFalse(P1.Reloading, "재장전 취소");
            Assert.IsFalse(P1.Interacting, "상호작용 홀드 취소");

            P1.Receive(new PlayerInput { WeaponSlot = 3, FireCount = 5, ReloadCount = 4, DashCount = 3, UltimateCount = 2, Fire = true, Interact = true, MoveX = 1f, AimYaw = 90f });
            Run(0.5f + _players.health.hitStunSeconds);
            Assert.IsFalse(P1.Interacting, "쓰러진 동안 상호작용 무시");
            Assert.AreEqual(1, P1.Weapon.slot, "쓰러진 동안 무기 선택 무시");

            P1.Revive(0f);
            var start = P1.Position;
            Run(0.5f);
            Assert.AreEqual(1u, P1.AttackCount, "쓰러진 동안의 발사를 소생 뒤 재생하지 않음");
            Assert.AreEqual(1, P1.Weapon.slot);
            Assert.IsFalse(P1.Reloading, "재장전도 재생하지 않음");
            Assert.That(ServerMath.Flat(P1.Position - start).magnitude, Is.LessThan(0.01f), "이동·대시도 재생하지 않음");

            P1.Receive(new PlayerInput { WeaponSlot = 1, FireCount = 6, ReloadCount = 4, DashCount = 3, UltimateCount = 2, MoveX = 1f });
            Run(0.5f);
            Assert.AreEqual(2u, P1.AttackCount, "소생 뒤 새 누름은 한 번 실행");
            Assert.That(P1.Position.x - start.x, Is.GreaterThan(0.5f), "소생 뒤 이동은 정상");
        }

        // 반복 전투 테스트에서 봇이 소생에 실패한 원인: 상태가 0.2초 늦으면 소생 반경을 지나쳐 진행이 초기화되고, 1-2 기둥에 막힘
        [TestCase(-10f, 0f, 5f, 0f)]
        [TestCase(-3f, -47.6f, -11f, -64.6f)]
        [TestCase(-10f, -64.6f, -10f, -52.6f)]
        [TestCase(2f, -58f, -13.5f, -61.6f)]
        public void SmokeRescue_FinishesInTimeWithLateStateAndPillars(float fromX, float fromZ, float mateX, float mateZ)
        {
            const int Late = 6; // 스텝 (0.2초)
            Begin(Empty());
            var mate = _battle.Find(B);
            Assert.IsFalse(PhysicsSceneExtensions.GetPhysicsScene(_scene).OverlapSphere(new Vector3(mateX, _stage.Arena.center.y + 0.8f, mateZ), 0.3f, new Collider[1], ~0, QueryTriggerInteraction.Ignore) > 0, "동료 자리가 벽 속");
            P1.Place(new Vector3(fromX, _stage.Arena.center.y, fromZ));
            mate.Place(new Vector3(mateX, _stage.Arena.center.y, mateZ));
            mate.Hit(1000000f);
            var seen = new System.Collections.Generic.Queue<Vector3>();
            for (int i = 0; i < 6 * Hz && mate.Downed && !_battle.Finished; i++)
            {
                seen.Enqueue(P1.Position);
                var at = seen.Count > Late ? seen.Dequeue() : seen.Peek();
                var move = N3.Client.Testing.BattleSmoke.RescueMove(PhysicsSceneExtensions.GetPhysicsScene(_scene), at, mate.Position);
                P1.Receive(new PlayerInput { MoveX = move.x, MoveZ = move.z, WeaponSlot = 1, Interact = true });
                Run(1f / Hz);
            }
            Assert.IsFalse(mate.Downed, $"소생 실패: {_battle.FailReason}, 나 {P1.Position}, 동료 {mate.Position}");
        }

        [Test]
        public void Shots_KillMonstersAndGoIntoTheSnapshot()
        {
            _monsters.common.invulnerableDuringEmergence = false;
            Begin(Empty());
            var monster = _battle.Spawn(P1.Position + Vector3.back * 6f, MonsterKind.Melee, false);
            var state = _battle.Snapshot(_tick).Monsters.Single();
            Assert.AreEqual(MonsterKind.Melee, state.Kind);
            Assert.That(Vector3.Distance(new Vector3(state.Position.X, state.Position.Y, state.Position.Z), monster.Position), Is.LessThan(0.001f));
            P1.Receive(new PlayerInput { Fire = true, AimYaw = 180f, WeaponSlot = 1 });
            Run(0.75f);
            Assert.IsTrue(monster.Dead);
            var snapshot = _battle.Snapshot(_tick);
            Assert.AreEqual(0, snapshot.Monsters.Count);
            Assert.AreEqual(1u, snapshot.TeamKills);
            Assert.AreEqual(1u, snapshot.Players.Single(p => p.PlayerId == A).Kills);
            Assert.That(snapshot.Players.Single(p => p.PlayerId == A).Ammo, Is.LessThan((uint)P1.Weapon.magazineSize));
            var ended = 0;
            while (_battle.TryTakeEvents(out var events)) ended += events.ShotEnds.Count;
            Assert.That(ended, Is.GreaterThan(0), "맞은 탄의 끝");
        }

        // 산탄 자동: 누르고 있으면 연사, 마지막 탄을 쏘면 추가 입력 없이 재장전. 누르고 있는 것은 타이밍 클릭이 아님
        [Test]
        public void Shotgun_HeldFiresAndReloadsRightAfterTheLastShell()
        {
            var shotgun = _players.weapons.First(w => w.slot == 2);
            Assert.IsTrue(shotgun.Automatic, "실제 player.json 설정이 자동 연사"); // _players 는 실제 player.json
            Begin(Empty());
            P1.Receive(new PlayerInput { WeaponSlot = 2 }); // 첫 입력은 누름 기준
            Run(0.5f);
            P1.Receive(new PlayerInput { WeaponSlot = 2, Fire = true, FireCount = 1 });
            for (int i = 0; i < 30 * Hz && P1.AttackCount < shotgun.magazineSize; i++) _battle.Step(++_tick);
            Assert.AreEqual((uint)shotgun.magazineSize, P1.AttackCount, "누르고 있으면 연사");
            Assert.AreEqual(0, P1.Ammo, "마지막 탄은 쏜 그대로");
            Assert.IsTrue(P1.Reloading, "마지막 탄과 같은 스텝에 재장전 시작");
            Assert.IsTrue(_battle.Snapshot(_tick).Players.Single(p => p.PlayerId == A).Reloading);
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
            P1.Receive(new PlayerInput { WeaponSlot = 2, AimYaw = 180f });
            Run(0.3f);
            var monster = _battle.Spawn(P1.Position + Vector3.back * 5f, MonsterKind.Melee, false); // 등장 전이라 스스로 안 움직임
            var start = monster.Position;
            while (_battle.TryTakeEvents(out _)) { }
            P1.Receive(new PlayerInput { WeaponSlot = 2, AimYaw = 180f, FireCount = 1 });
            Run(0.4f);
            Assert.AreEqual(1u, P1.AttackCount);
            Assert.IsTrue(_battle.TryTakeEvents(out var events));
            Assert.Less((new Vector3(events.Shots[0].Origin.X, events.Shots[0].Origin.Y, events.Shots[0].Origin.Z) - GunAim.Origin(P1.Chest, P1.Forward)).magnitude, 1e-3f, "탄은 총구 선에서 나감 (조준 보정과 짝, LAN 과 같음)");
            Assert.That(start.z - monster.Position.z, Is.InRange(0.5f, ServerBattle.ShotgunKnockback + 0.01f), "맞은 방향으로 펠릿 합쳐 1.2m 안");
            Assert.That(Mathf.Abs(monster.Position.x - start.x), Is.LessThan(0.3f));

            monster.Knock(Vector3.right * 100f);
            monster.ApplyKnock();
            Assert.That(monster.Position.x, Is.LessThan(18f), "벽에 막힘");
        }

        // 플레이어 탄은 rangeUnits(피해 감쇠 기준, 소총 30·산탄 15)를 넘어 펠릿마다 첫 벽까지 가서 끝남. ShotFired.Range 는 유한한 비행 한도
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
            P1.Receive(new PlayerInput { WeaponSlot = shotgun ? 2u : 1u, AimYaw = yaw }); // 첫 입력은 누름 기준
            Run(0.5f);
            while (_battle.TryTakeEvents(out _)) { }
            P1.Receive(new PlayerInput { WeaponSlot = shotgun ? 2u : 1u, AimYaw = yaw, FireCount = 1 });
            Run(ServerBattle.ShotFlightMin / weapon.projectileSpeedUnitsPerSecond + 1f); // 펠릿마다 벽 거리가 달라 최소 한도를 다 날 시간
            ShotFired fired = null;
            var ends = new System.Collections.Generic.Dictionary<uint, Vector3>();
            while (_battle.TryTakeEvents(out var events))
            {
                fired ??= events.Shots.FirstOrDefault();
                foreach (var end in events.ShotEnds) ends[end.ShotId] = new Vector3(end.Position.X, end.Position.Y, end.Position.Z);
            }
            Assert.IsNotNull(fired, "발사");
            Assert.AreEqual(weapon.Pellets, fired.Yaws.Count);
            var origin = new Vector3(fired.Origin.X, fired.Origin.Y, fired.Origin.Z);
            var reached = 0f;
            for (int i = 0; i < fired.Yaws.Count; i++)
            {
                var wall = Wall(origin, fired.Yaws[i]);
                if (wall <= 0f) continue; // 벽이 없는 쪽은 유한 한도에서 사라짐
                Assert.IsTrue(ends.TryGetValue(fired.FirstId + (uint)i, out var end), $"펠릿 {i} 끝 이벤트");
                Assert.That(Vector3.Distance(origin, end), Is.EqualTo(wall).Within(0.05f), $"펠릿 {i} 는 첫 벽에서 끝남");
                reached = Mathf.Max(reached, wall);
            }
            Assert.That(reached, Is.GreaterThan(weapon.rangeUnits), "피해 사거리 너머 벽까지 감");
            Assert.That(fired.Range, Is.GreaterThanOrEqualTo(ServerBattle.ShotFlightMin).And.GreaterThan(reached).And.LessThan(10000f), "유한한 비행 한도");
        }

        // 웨이브 → 목표 → 문(서버가 문 콜라이더를 끔) → 다음 방. 클라이언트 문 스크립트 없이 끝까지 갈 수 있어야 함
        [TestCase(false)]
        [TestCase(true)]
        public void WholeRoom_ReachesTheNextRoomThroughTheServerDoor(bool autoOpen)
        {
            _players.health.initialHp = _players.health.maxHp = 1000000;
            var map = new MapDesignJson { mapId = "test", startDelaySeconds = 1f };
            map.validation.normalMeleeCount = 4;
            map.validation.normalRangedCount = 1;
            map.downedPolicy.reviveWindow.durationSeconds = 5f;
            map.spawnPolicy.waves = new[] { new MapDesignJson.Wave { waveNumber = 1, totalCount = 6, globalSpawnIntervalSeconds = 0.3f, maxConcurrentMonsters = 4, maxConcurrentRanged = 1 } };
            map.objectivePressure = new MapDesignJson.ObjectivePressure { enabled = true, durationSeconds = 30f, spawnPointCount = 1, spawnIntervalSecondsPerPoint = 5f, spawnCountPerPointPerTick = 1,
                monsterPool = new[] { new MapDesignJson.WeightedMonster { monsterType = "melee", weight = 1f } } };
            if (autoOpen)
                foreach (var g in _scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<N3.Shared.Gimmicks.Gimmick>(true))) Object.DestroyImmediate(g);
            Begin(map, autoOpen);
            bool sawObjective = false;
            for (int i = 0; i < 180 * Hz && !_battle.Finished; i++)
            {
                sawObjective |= _battle.Phase == BattlePhase.Objective;
                foreach (var player in _battle.Players)
                {
                    var goal = new Vector3(player.Index == 1 ? -3f : 3f, 0f, 0f);
                    if (_battle.Phase == BattlePhase.Objective) goal = _stage.Gimmick + Vector3.forward * 2f;
                    if (_battle.Phase == BattlePhase.Cleared) goal = new Vector3(0f, 0f, player.Position.z - 3f);
                    if (player.Position.z > 16f) goal = new Vector3(0f, 0f, 14f);
                    var input = Toward(player.Position, goal);
                    var target = _battle.Monsters.OrderBy(m => (m.Position - player.Position).sqrMagnitude).FirstOrDefault();
                    if (target != null)
                    {
                        var to = target.Position - player.Position;
                        input.AimYaw = Mathf.Repeat(Mathf.Atan2(to.x, to.z) * Mathf.Rad2Deg, 360f);
                        input.Fire = true;
                    }
                    input.Interact = true;
                    player.Receive(input);
                }
                _battle.Step(++_tick);
            }
            Assert.AreEqual(BattlePhase.Complete, _battle.Phase, _battle.FailReason);
            Assert.That(_battle.TeamKills, Is.GreaterThanOrEqualTo(6u));
            Assert.AreEqual(!autoOpen, sawObjective, "기믹 없는 테스트만 상호작용 단계를 건너뜀");
        }

        // Resources/Balance/stage_01_01.json 은 메인 서버 content 의 1-1 맵과 같은 파일
        static MapDefinition MainServerMap() => MapDefinition.Parser.ParseJson(Resources.Load<TextAsset>("Balance/stage_01_01").text);

        // 메인 서버가 BattleSetup 에 넣어 보내는 플레이어·몬스터 정의 (N3_Server content 와 같은 내용인 빌드 안 파일로 만듦)
        static BattleSetup WithDefs(BattleSetup setup)
        {
            setup.PlayerInfo = PlayerDef.Parser.ParseJson(Resources.Load<TextAsset>("Balance/player").text);
            setup.MonsterInfo = MonsterDef.Parser.ParseJson(Resources.Load<TextAsset>("Balance/monster").text);
            // 첫 스테이지: 1-1, 1-2. 메인 서버처럼 간단 형식(1-2)에도 최상위 map_id 를 채움
            var second = MapDefinition.Parser.ParseJson(Resources.Load<TextAsset>("Balance/stage_01_02").text);
            second.MapId = second.Map.MapId;
            setup.Stage = new StageMaps { StageId = "stage_01", NextStageId = "stage_02", Maps = { Packed(MainServerMap()), Packed(second) } };
            setup.MapData = setup.Stage.Maps[0].MapData;
            setup.MapSha256 = setup.Stage.Maps[0].MapSha256;
            return setup;
        }

        static StageMap Packed(MapDefinition map)
        {
            var data = Google.Protobuf.MessageExtensions.ToByteString(map);
            return new StageMap { MapId = map.MapId, MapData = data, MapSha256 = BattleSetupCheck.Sha256(data) };
        }

        static BattleSetup FullSetup()
        {
            var setup = WithDefs(new BattleSetup { RoomId = "full", RoomNo = 1, Seed = 7 });
            setup.PlayerIds.Add(new[] { A, B });
            return setup;
        }

        // 1-2 도 빌드 안 파일이 아니라 메인 서버가 보낸 묶음에서 읽음
        [Test]
        public void SecondRoom_ComesFromTheMainServer()
        {
            var setup = FullSetup();
            Assert.AreEqual(JsonUtility.ToJson(StageMapJson.Load("stage_01_02")), JsonUtility.ToJson(BattleRoom.ReadNextRoom(setup.Stage)), "변환 중 값이 빠지지 않음");
            var changed = MapDefinition.Parser.ParseFrom(setup.Stage.Maps[1].MapData);
            changed.Map.Waves[0].Monsters[0].SpawnCount = 3;
            setup.Stage.Maps[1] = Packed(changed);
            Assert.AreEqual(3, BattleRoom.ReadNextRoom(setup.Stage).map.waves[0].monsters[0].spawnCount, "빌드 파일이 아니라 받은 값");
            setup.Stage.Maps.RemoveAt(1);
            Assert.IsNull(BattleRoom.ReadNextRoom(setup.Stage), "방이 하나뿐인 스테이지");
            Assert.Throws<System.InvalidOperationException>(() => BattleRoom.ReadNextRoom(null), "빌드 파일로 대신하지 않음");
        }

        [Test]
        public void SetupCheck_RejectsBadStageMaps()
        {
            Assert.IsTrue(BattleSetupCheck.TryVerify(FullSetup(), null, out _, out var error), error);
            void Rejected(System.Action<BattleSetup> edit, string why)
            {
                var setup = FullSetup();
                edit(setup);
                Assert.IsFalse(BattleSetupCheck.TryVerify(setup, null, out var map, out var reason), why);
                Assert.IsNull(map);
                Assert.IsNotEmpty(reason);
            }
            Rejected(s => s.Stage = null, "stage 없음");
            Rejected(s => s.Stage.Maps[1].MapSha256 = s.Stage.Maps[0].MapSha256, "해시 불일치");
            Rejected(s => s.Stage.Maps[1].MapId = "stage_01_03", "map_id 불일치");
            Rejected(s => s.Stage.Maps.RemoveAt(0), "첫 맵이 map_data 와 다름");
            Rejected(s => s.Stage.Maps.Add(s.Stage.Maps[1].Clone()), "한 씬에 방 3개");
            var other = FullSetup();
            other.Stage.NextStageId = "";
            Assert.IsFalse(BattleSetupCheck.SameContent(FullSetup(), other));
            Assert.IsTrue(BattleSetupCheck.SameContent(FullSetup(), FullSetup()));
            Assert.AreEqual(2, BattleServer.SetupResult.Ok(FullSetup()).Ack.StageMapSha256.Count, "ack 에 맵마다 해시");
        }

        // 전투 단계(Waves)인데 몬스터는 안 나오는 맵
        static MapDesignJson Quiet()
        {
            var map = Empty();
            map.downedPolicy.rage.increasePerRealSecond = 20f;
            map.spawnPolicy.waves = new[] { new MapDesignJson.Wave { waveNumber = 1, totalCount = 1, globalSpawnIntervalSeconds = 1f } };
            return map;
        }

        [Test]
        public void Rage_GoesIntoTheSnapshot()
        {
            var map = BattleRoom.ReadMap(MainServerMap());
            Assert.AreEqual(20f, map.downedPolicy.rage.increasePerRealSecond, "메인 서버가 보낸 맵의 값");
            for (int i = 0; i < map.spawnPolicy.waves.Length; i++) map.spawnPolicy.waves[i].maxConcurrentMonsters = 0; // 게이지만 봄
            Begin(map);
            P1.Place(_stage.Arena.center);
            _battle.Find(B).Place(_stage.Arena.center + Vector3.right * 10f);
            Run(map.startDelaySeconds + 0.5f); // 전투 시작 + 거리 단계 유지 시간
            var before = P1.Rage;
            Run(1f);
            Assert.AreEqual(before + 8f, P1.Rage, 0.01f, "멀면 초당 +8");
            var monster = _battle.Spawn(_stage.Arena.center + Vector3.back * 8f, N3.Protocol.V1.MonsterKind.Melee, false);
            while (monster.Invulnerable) Run(0.1f); // 등장 중에는 무적
            P1.Rage = 100f;
            var hp = monster.Hp;
            _battle.DamageMonster(P1, monster, 10f, false);
            Assert.AreEqual(hp - 13.5f, monster.Hp, 0.001f, "멀고 게이지가 가득이면 공격력 +35%");
            Assert.AreEqual(0.15f, _battle.RageBonus(P1, _players.rage.attackSpeedBonusFractions), 0.0001f);
            P1.Rage = 0f;
            P1.Hit(1000f);
            Run(0.1f);
            before = P1.Rage;
            Run(1f);
            Assert.AreEqual(before + 20f, P1.Rage, 0.01f, "한 명이 쓰러지면 초당 +20");
            var sent = BattleSnapshot.Parser.ParseFrom(Google.Protobuf.MessageExtensions.ToByteArray(_battle.Snapshot(_tick)));
            Assert.AreEqual(P1.Rage, sent.Players[0].Rage);
            Assert.AreEqual(_battle.Find(B).Rage, sent.Players[1].Rage);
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
            Assert.AreEqual(BattlePhase.Waves, _battle.Phase);
            P1.Rage = max - 4f;
            P2.Rage = 0f;
            Run(0.4f);
            Assert.IsFalse(P1.Downed, "가득 차기 전");
            Run(0.2f);
            Assert.IsTrue(P1.Downed);
            Assert.AreEqual(0f, P1.Hp);
            Assert.AreEqual(0f, P1.ToState().ReviveSecondsLeft, "소생할 시간이 없음");
            Assert.IsFalse(P2.Downed, "게이지가 안 찬 동료는 서 있음");
            Assert.AreEqual(BattlePhase.Failed, _battle.Phase);
            Assert.AreEqual(N3.Client.Battle.CharacterMotion.RageDeathReason, _battle.FailReason);
        }

        [Test]
        public void ActiveReload_OneTryPerReload_FinishesOnlyInsideTheWindow()
        {
            Begin(Empty());
            uint fires = 0, reloads = 0;
            void Send() => P1.Receive(new PlayerInput { WeaponSlot = 1, FireCount = fires, ReloadCount = reloads });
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

        // 1-1 (웨이브 → 문 자동 개방) → 1-2 방 JSON 웨이브(앵커 둘레 스폰, 레이저 포함) → 출구 개방 → 다리에 올라서면 성공
        [Test]
        public void SecondRoom_FollowsTheRoomJson()
        {
            var real = StageMapJson.Load("stage_01_02");
            Assert.IsNotNull(real, "Resources/Balance/stage_01_02.json");
            CollectionAssert.AreEqual(new[] { 70, 80, 90 }, real.map.waves.Select(w => w.monsters.Sum(m => m.spawnCount)).ToArray());
            var map = Empty();
            map.startDelaySeconds = 0.5f;
            map.validation.normalMeleeCount = 1;
            map.spawnPolicy.waves = new[] { new MapDesignJson.Wave { waveNumber = 1, totalCount = 1, globalSpawnIntervalSeconds = 0.1f, maxConcurrentMonsters = 5, maxConcurrentRanged = 1 } };
            var next = StageMapJson.Parse("{\"map\":{\"mapId\":\"t\",\"waves\":[{\"waveNumber\":1,\"monsters\":[" +
                "{\"monsterType\":\"melee\",\"spawnCount\":2,\"anchorName\":\"MonsterSpawn_West\"},{\"monsterType\":\"laser\",\"spawnCount\":1,\"anchorName\":\"MonsterSpawn_North\"}]}]}}", out var error);
            Assert.IsNull(error);
            Begin(map, true, next);
            foreach (var anchor in real.map.waves.SelectMany(w => w.monsters).Select(m => m.anchorName).Distinct())
                Assert.DoesNotThrow(() => _stage.Anchor(anchor), "씬에 앵커 " + anchor);
            var mate = _battle.Find(B);
            P1.Place(_stage.Arena.center);
            mate.Place(_stage.Arena.center + Vector3.right * 2f);
            var seen = new System.Collections.Generic.HashSet<uint>();
            var kinds = new System.Collections.Generic.List<N3.Protocol.V1.MonsterKind>();
            void KillUntilCleared(float seconds)
            {
                for (int i = 0; i < seconds * Hz && _battle.Phase != BattlePhase.Cleared; i++)
                {
                    _battle.Step(++_tick);
                    foreach (var monster in _battle.Monsters.ToArray())
                    {
                        if (seen.Add(monster.Id) && _battle.Room == 2)
                        {
                            kinds.Add(monster.Kind);
                            var anchor = _stage.Anchor(monster.Kind == N3.Protocol.V1.MonsterKind.Laser ? "MonsterSpawn_North" : "MonsterSpawn_West");
                            Assert.That(ServerMath.Flat(monster.Position - anchor).magnitude, Is.LessThan(2.6f), monster.Kind + " 는 앵커 둘레에 스폰");
                        }
                        if (!monster.Invulnerable) _battle.DamageMonster(P1, monster, 10000f, false);
                    }
                }
            }
            KillUntilCleared(10f);
            Assert.AreEqual(BattlePhase.Cleared, _battle.Phase, "1-1");
            Assert.AreEqual(1, _battle.Room);
            P1.Place(_stage.SecondArena.center);
            mate.Place(_stage.SecondArena.center + Vector3.right * 2f);
            Run(0.1f);
            Assert.AreEqual(2, _battle.Room, "1-2 에 들어감");
            Assert.AreNotEqual(BattlePhase.Complete, _battle.Phase);
            KillUntilCleared(20f);
            Assert.AreEqual(BattlePhase.Cleared, _battle.Phase, "1-2 웨이브를 다 깸");
            CollectionAssert.AreEquivalent(new[] { N3.Protocol.V1.MonsterKind.Melee, N3.Protocol.V1.MonsterKind.Melee, N3.Protocol.V1.MonsterKind.Laser }, kinds);
            Assert.AreEqual(2u, _battle.Snapshot(_tick).Room);
            var exit = _scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<Transform>()).First(t => t.name == "Door_ExitGate");
            Assert.IsFalse(exit.GetComponent<Collider>().enabled, "출구 문 열림");
            P1.Place(new Vector3(-0.8f, _stage.SecondArena.center.y, -96.2f));
            Run(0.1f);
            Assert.AreEqual(BattlePhase.Cleared, _battle.Phase, "한 명만 타면 기다림");
            mate.Place(new Vector3(0.8f, _stage.SecondArena.center.y, -96.2f));
            Run(0.1f);
            Assert.AreEqual(BattlePhase.Complete, _battle.Phase, "둘 다 타면 끝");

            // 2스테이지: 상태는 이어지고 새 씬에서 다시 움직임
            P1.Hit(10f);
            var hp = P1.Hp;
            var before = _battle.Snapshot(_tick);
            Assert.That(hp, Is.LessThan(_players.health.initialHp));
            var second = EditorSceneManager.OpenPreviewScene(N3.Shared.Maps.BattleScene.StageTwo);
            try
            {
                _stage = ServerStage.PrepareStageTwo(second);
                StageMapJson Hall(string monsters) => StageMapJson.Parse("{\"map\":{\"mapId\":\"t\",\"waves\":[{\"waveNumber\":1,\"monsters\":[" + monsters + "]}]}}", out _);
                var halls = new[]
                {
                    Hall("{\"monsterType\":\"melee\",\"spawnCount\":2,\"anchorName\":\"MonsterSpawn_West\"},{\"monsterType\":\"charger\",\"spawnCount\":1,\"anchorName\":\"MonsterSpawn_East\"}"),
                    Hall("{\"monsterType\":\"laser\",\"spawnCount\":1,\"anchorName\":\"MonsterSpawn_North\"}"),
                    Hall("{\"monsterType\":\"ranged\",\"spawnCount\":1,\"anchorName\":\"MonsterSpawn_NorthEast\"}"),
                };
                _battle.EnterStageTwo(_stage, halls);
                Assert.AreEqual(BattlePhase.Waiting, _battle.Phase);
                P1.Receive(new PlayerInput { MoveZ = 1f, WeaponSlot = 1, FireCount = 0 });
                Run(1f);
                Assert.That(P1.Position.z, Is.GreaterThan(_stage.PlayerStart(1).z + 1f), "새 씬에서 이동");
                foreach (var player in _battle.Players)
                    Assert.That(player.Position.y, Is.InRange(0.5f, 1.5f), "새 바닥에 섬 " + player.Position);
                var after = _battle.Snapshot(_tick);
                Assert.AreEqual(3u, after.Room);
                Assert.AreEqual(hp, P1.Hp, 0.001f, "체력 유지");
                Assert.AreEqual(before.TeamKills, after.TeamKills);
                Assert.AreEqual(before.Players[0].Ammo, after.Players[0].Ammo, "탄 유지");
                Assert.AreEqual(before.Players[0].AttackCount, after.Players[0].AttackCount, "저절로 쏘지 않음");
                Assert.AreEqual(BattlePhase.Waiting, _battle.Phase, "방에 들어가기 전에는 시작하지 않음");

                // 2-1 → 문 → 다리 → 2-2 → 문 → 다리 → 2-3 → 성공
                var spawned = new System.Collections.Generic.List<(int room, N3.Protocol.V1.MonsterKind kind)>();
                void StepAndWatch(bool kill)
                {
                    _battle.Step(++_tick);
                    foreach (var monster in _battle.Monsters.ToArray())
                    {
                        if (seen.Add(monster.Id)) // 스폰된 스텝에 바로 자리를 잼
                        {
                            spawned.Add((_battle.Room, monster.Kind));
                            var name = monster.Kind == N3.Protocol.V1.MonsterKind.Melee ? "MonsterSpawn_West" : monster.Kind == MonsterKinds.Charger ? "MonsterSpawn_East" : monster.Kind == N3.Protocol.V1.MonsterKind.Laser ? "MonsterSpawn_North" : "MonsterSpawn_NorthEast";
                            Assert.That(ServerMath.Flat(monster.Position - _stage.Anchor(_battle.Room, name)).magnitude, Is.LessThan(2.6f), $"방 {_battle.Room} {monster.Kind} 자리");
                            Assert.That(monster.Position.y, Is.InRange(-0.1f, 2f), "바닥 위");
                        }
                        if (kill && !monster.Invulnerable) _battle.DamageMonster(P1, monster, 10000f, false);
                    }
                }
                void Fight(System.Func<bool> until)
                {
                    for (int i = 0; i < 20 * Hz && !until(); i++) StepAndWatch(kill: true);
                }
                void Walk(float seconds)
                {
                    for (int i = 0; i < seconds * Hz; i++)
                    {
                        foreach (var player in _battle.Players) player.Receive(new PlayerInput { MoveZ = 1f, WeaponSlot = 1 });
                        StepAndWatch(kill: false);
                    }
                }
                void Stop() { foreach (var player in _battle.Players) player.Receive(new PlayerInput { WeaponSlot = 1 }); }
                Walk(3f);
                Stop();
                Assert.AreNotEqual(BattlePhase.Waiting, _battle.Phase, "2-1 에 들어감 " + P1.Position);
                foreach (var player in _battle.Players) player.Place(new Vector3(player.Index == 1 ? -0.8f : 0.8f, 0f, 12f));
                Walk(0.6f);
                Stop();
                Assert.That(P1.Position.z, Is.LessThan(15f), "깨기 전에는 문이 막음");
                Fight(() => _battle.Phase == BattlePhase.Cleared);
                Assert.AreEqual(BattlePhase.Cleared, _battle.Phase, "2-1");
                Assert.AreEqual(3, _battle.Room);
                Walk(6f);
                Stop();
                Assert.AreEqual(4, _battle.Room, "걸어서 2-2 에 들어감 " + P1.Position);
                foreach (var player in _battle.Players) player.Place(new Vector3(player.Index == 1 ? -0.8f : 0.8f, 0f, 62f));
                Walk(0.6f);
                Stop();
                Assert.That(P1.Position.z, Is.LessThan(65.3f), "2-2 도 깨기 전에는 문이 막음");
                Fight(() => _battle.Phase == BattlePhase.Cleared);
                Assert.AreEqual((4, BattlePhase.Cleared), (_battle.Room, _battle.Phase), "2-2");
                Walk(6f);
                Stop();
                Assert.AreEqual(5, _battle.Room, "걸어서 2-3 에 들어감 " + P1.Position);
                Assert.That(P1.Position.z, Is.GreaterThan(86f), "2-3 바닥 위");
                Assert.That(P1.Position.y, Is.InRange(0.9f, 1.1f));
                Fight(() => _battle.Finished);
                Assert.AreEqual(BattlePhase.Complete, _battle.Phase, "마지막 방을 깨면 성공");
                CollectionAssert.AreEquivalent(new[] { (3, N3.Protocol.V1.MonsterKind.Melee), (3, N3.Protocol.V1.MonsterKind.Melee), (3, MonsterKinds.Charger), (4, N3.Protocol.V1.MonsterKind.Laser), (5, N3.Protocol.V1.MonsterKind.Ranged) }, spawned);
                Assert.Throws<System.InvalidOperationException>(() => _battle.EnterStageTwo(_stage, halls), "두 번 옮기지 않음");
            }
            finally { EditorSceneManager.ClosePreviewScene(second); }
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
            var charger = _battle.Spawn(center + Vector3.left * 7f, MonsterKinds.Charger, false);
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
            var second = _battle.Spawn(center + Vector3.right * 1f, MonsterKinds.Charger, false);
            Run(6f);
            Assert.That(second.Position.x, Is.LessThan(wall + 1f), "벽에서 멈춤 " + second.Position);
            Assert.That(second.Position.y, Is.EqualTo(from.y).Within(0.1f));
        }

        ServerMonster Caught(out Vector3 center)
        {
            Begin(Empty());
            center = _stage.Arena.center;
            P1.Place(center + Vector3.right * 5f);
            P2.Place(center + new Vector3(-2f, 0f, 7f));
            var grabber = _battle.Spawn(center + Vector3.left * 5f, MonsterKinds.Grabber, false);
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
                input.WeaponSlot = slot;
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
                    if (monster.Kind == MonsterKinds.Grabber) grabbers++;
                    if (!seen.Add(monster.Id)) continue;
                    if (monster.Kind != MonsterKinds.Grabber) { melee++; continue; }
                    foreach (var player in _battle.Players) Assert.That(Flat(player.Position - monster.Position), Is.GreaterThan(4.9f), "사람과 5m 이상");
                }
                most = Mathf.Max(most, grabbers);
                if (i == 6 * Hz)
                {
                    Assert.AreEqual(3, melee, "막혀 있는 동안 다른 종류가 먼저 다 나옴");
                    foreach (var monster in _battle.Monsters.ToArray())
                        if (monster.Kind == MonsterKinds.Grabber) _battle.DamageMonster(P1, monster, 10000f, false);
                }
            }
            Assert.AreEqual(1, most);
            Assert.AreEqual(5, seen.Count, "두 번째는 첫째가 죽은 뒤");
        }

        static PlayerInput Idle() => new PlayerInput { WeaponSlot = 1 };
        static PlayerInput Side(float x, int seq) => new PlayerInput { WeaponSlot = 1, MoveX = x };
        static float Flat(Vector3 v) => ServerMath.Flat(v).magnitude;
        float Bound(ServerPlayer player) => _battle.Snapshot(_tick).Players.First(p => p.PlayerId == player.Id).ReviveSecondsLeft;

        void BeginSecond(MapDesignJson map, StageMapJson next)
        {
            Begin(map, false, next);
            typeof(ServerBattle).GetField("_room", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).SetValue(_battle, 2);
            P1.Place(_stage.SecondArena.center);
            P2.Place(_stage.SecondArena.center + Vector3.right * 2f);
        }

        // 메인 서버의 실제 2스테이지 데이터가 옆 저장소에 있으면: 모든 방을 읽을 수 있고 앵커 자리가 있음
        [Test]
        public void StageTwoContent_IsReadable()
        {
            var folder = new[] { "N3_tsServer", "N3_Server" }.Select(repo => System.IO.Path.Combine(Application.dataPath, "../../" + repo + "/content/n3.v1.MapDefinition")).FirstOrDefault(System.IO.Directory.Exists);
            if (folder == null) Assert.Ignore("N3_tsServer 가 옆에 없음");
            var stage = new StageMaps { StageId = "stage_02" };
            foreach (var file in System.IO.Directory.GetFiles(folder, "stage_02_*.json").OrderBy(f => f))
            {
                var map = MapDefinition.Parser.ParseJson(System.IO.File.ReadAllText(file));
                map.MapId = map.Map.MapId;
                stage.Maps.Add(Packed(map));
            }
            var rooms = BattleRoom.ReadRooms(stage);
            Assert.That(rooms.Length, Is.GreaterThan(0));
            foreach (var spawn in rooms.SelectMany(r => r.map.waves).SelectMany(w => w.monsters))
                Assert.IsNotNull(N3.Shared.Maps.StageTwoLayout.DefaultAnchor(spawn.anchorName), spawn.anchorName);
        }

        // 서버의 전환 순서: 맵 받기 → 새 씬 요청 → 연출 뒤 BattleStart → 모두 준비 + 씬 열림 → 이어서 판정, 이전 씬 내림
        [Test]
        public void StageChange_WaitsForMapRideReadyAndScene()
        {
            var setup = FullSetup();
            var room = new BattleRoom(setup, MainServerMap(), _scene) { State = BattleRoomState.InBattle };
            room.Begin();
            _battle = room.Battle;
            Assert.IsFalse(room.ReachedNextStage);
            void Private(string name, object value) => typeof(ServerBattle).GetField(name, System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).SetValue(_battle, value);
            Private("_room", 2);
            typeof(ServerBattle).GetProperty("Phase").SetValue(_battle, BattlePhase.Complete);
            Assert.IsTrue(room.ReachedNextStage);
            room.Stage.NextStageId = "";
            Assert.IsFalse(room.ReachedNextStage, "다음 스테이지가 없으면 그대로 성공");
            room.Stage.NextStageId = "stage_02";

            var stageTwo = new StageMaps { StageId = "stage_02", NextStageId = "", Maps = { Packed(MapDefinition.Parser.ParseJson("{\"mapId\":\"stage_02_01\",\"map\":{\"mapId\":\"stage_02_01\",\"waves\":[{\"waveNumber\":1,\"monsters\":[{\"monsterType\":\"melee\",\"spawnCount\":1,\"anchorName\":\"MonsterSpawn_West\"}]}]}}")) } };
            var fetch = new System.Threading.Tasks.TaskCompletionSource<(SetupStatus, StageMaps)>();
            var started = new System.Collections.Generic.List<string>();
            var unloaded = new System.Collections.Generic.List<Scene>();
            var loader = new StageLoader(path => { started.Add(path); return true; }, unloaded.Add);
            var holder = new GameObject("test server");
            var second = EditorSceneManager.OpenPreviewScene(N3.Shared.Maps.BattleScene.StageTwo);
            try
            {
                var server = holder.AddComponent<BattleServer>();
                typeof(BattleServer).GetField("_stages", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).SetValue(server, loader);
                room.StageChange = new StageChange { Since = 0f, Fetch = fetch.Task };
                server.UpdateStageChange(room, 10f, false);
                Assert.IsNull(room.StageChange.SentAt, "맵을 받기 전에는 알리지 않음");

                fetch.SetResult((SetupStatus.Ok, stageTwo));
                server.UpdateStageChange(room, 1f, false);
                loader.Update(1f);
                CollectionAssert.AreEqual(new[] { N3.Shared.Maps.BattleScene.StageTwo }, started, "맵 ID 로 2스테이지 씬");
                Assert.IsNull(room.StageChange.SentAt, "승강기 연출 중");
                var start = room.CreateStageStart();
                Assert.AreEqual(3u, start.FirstRoom);
                Assert.AreEqual(stageTwo.Maps[0].MapSha256, start.MapSha256);
                CollectionAssert.AreEqual(new[] { A, B }, start.PlayerIds);

                server.UpdateStageChange(room, 6f, false);
                Assert.IsNotNull(room.StageChange.SentAt);
                server.UpdateStageChange(room, 6.1f, false);
                Assert.AreEqual(2, room.Battle.Room, "서버 씬이 열리기 전");
                room.Scene = second;
                server.UpdateStageChange(room, 7f, false);
                Assert.IsNull(room.StageChange);
                Assert.AreEqual(3, room.Battle.Room);
                Assert.IsFalse(room.ReachedNextStage);
                loader.Update(7f);
                CollectionAssert.AreEqual(new[] { _scene }, unloaded, "이전 씬만 내림");
            }
            finally
            {
                Object.DestroyImmediate(holder);
                EditorSceneManager.ClosePreviewScene(second);
            }
        }

        [Test]
        public void Laser_HitsInALineAndSendsTheBeam()
        {
            Begin(Empty());
            P1.Place(_stage.Arena.center);
            _battle.Find(B).Place(_stage.Arena.center + Vector3.right * 12f);
            _battle.Spawn(_stage.Arena.center + Vector3.back * 8f, N3.Protocol.V1.MonsterKind.Laser, false);
            var hp = P1.Hp;
            var beams = 0;
            for (int i = 0; i < 10 * Hz && beams == 0; i++)
            {
                _battle.Step(++_tick);
                while (_battle.TryTakeEvents(out var events)) beams += events.Beams.Count;
            }
            Assert.AreEqual(1, beams, "광선 이벤트");
            var health = _players.health;
            Assert.AreEqual(hp - Mathf.Max(0f, _monsters.Find("laser").attack.damagePerHit * health.incomingDamageMultiplier - health.defense), P1.Hp, 0.001f, "한 번 맞음");
        }

        [Test]
        public void MainServerMap_IsWhatTheBattleUses()
        {
            var definition = MainServerMap();
            Assert.AreEqual(JsonUtility.ToJson(MapDesignJson.Load()), JsonUtility.ToJson(BattleRoom.ReadMap(definition)), "LAN 사본과 같은 값");
            definition.StartDelaySeconds = 7f;
            definition.SpawnPolicy.Waves[0].TotalCount = 3;
            var read = BattleRoom.ReadMap(definition);
            Assert.AreEqual(7f, read.startDelaySeconds, "빌드에 든 JSON 이 아니라 받은 맵");
            Assert.AreEqual(3, read.spawnPolicy.waves[0].totalCount);
            Assert.Throws<System.InvalidOperationException>(() => BattleRoom.ReadMap(new MapDefinition { MapId = "empty" }), "웨이브 없는 맵");
            Assert.Throws<System.InvalidOperationException>(() => BattleRoom.ReadMap(null));
        }

        // Linux 서버 빌드에서 화면 메시가 빠져도 바닥 콜라이더로 같은 자리를 찾음
        [Test]
        public void Stage_FallsBackToFloorCollidersWithoutMeshes()
        {
            var meshes = ServerStage.Prepare(_scene, "door_interaction");
            foreach (var renderer in _scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<Renderer>(true))) Object.DestroyImmediate(renderer);
            var colliders = ServerStage.Prepare(_scene, "door_interaction");
            var info = $"메시 {meshes.Arena.center}/{meshes.Arena.size} 시작 {meshes.PlayerStart(1)}, 콜라이더 {colliders.Arena.center}/{colliders.Arena.size} 시작 {colliders.PlayerStart(1)}";
            Assert.That(Vector3.Distance(meshes.Arena.center, colliders.Arena.center), Is.LessThan(3f), info);
            Assert.That(Vector3.Distance(meshes.Arena.size, colliders.Arena.size), Is.LessThan(6f), info);
            Assert.That(Vector3.Distance(meshes.PlayerStart(1), colliders.PlayerStart(1)), Is.LessThan(2f), info);
            Assert.IsTrue(colliders.InArena(meshes.Arena.center), info);
        }

        [Test]
        public void LargestInput_FitsTheServerLimit()
        {
            const uint max = uint.MaxValue;
            var input = new PlayerInput { MoveX = -0.6f, MoveZ = 0.8f, Seq = max, AimYaw = 359.9f, Fire = true, Interact = true,
                WeaponSlot = max, FireCount = max, ReloadCount = max, DashCount = max, UltimateCount = max };
            Assert.That(input.CalculateSize(), Is.LessThanOrEqualTo(BattleServer.InputMaxBytes));
        }

        // BattleRoom: 모두 준비된 뒤 Begin → 고정 스텝마다 판정·tick, 명단 순서로 시작방에 섬
        [Test]
        public void Room_BeginsTheBattleAndSnapshotsEveryPlayer()
        {
            var setup = WithDefs(new BattleSetup { RoomId = "room", RoomNo = 1, Seed = 7 });
            setup.PlayerIds.Add(A);
            setup.PlayerIds.Add(B);
            var room = new BattleRoom(setup, MainServerMap(), _scene);
            Assert.AreEqual(0, room.CreateSnapshot().Players.Count, "판정 전");
            room.Begin();
            Assert.AreEqual(30, room.Advance(1f));
            var snapshot = room.CreateSnapshot();
            Assert.AreEqual(30u, snapshot.Tick);
            Assert.AreEqual(BattlePhase.Waiting, snapshot.Phase);
            CollectionAssert.AreEqual(new[] { A, B }, snapshot.Players.Select(p => p.PlayerId).ToArray());
            Assert.That(snapshot.Players[0].Position.X, Is.LessThan(snapshot.Players[1].Position.X), "1번은 왼쪽, 2번은 오른쪽");
            Assert.AreEqual(_players.health.initialHp, snapshot.Players[0].Hp);
        }

        // 메인 서버가 보낸 정의를 변환한 값 = 빌드 안 파일을 바로 읽은 값 (변환 중 값이 빠지거나 기본값으로 바뀌지 않음)
        [Test]
        public void Room_ReadsMainServerDefinitionsLikeTheBuildFiles()
        {
            var setup = WithDefs(new BattleSetup());
            Assert.AreEqual(JsonUtility.ToJson(BalanceJson.LoadPlayer()), JsonUtility.ToJson(BattleRoom.ReadPlayer(setup.PlayerInfo)));
            Assert.AreEqual(JsonUtility.ToJson(BalanceJson.LoadMonsters()), JsonUtility.ToJson(BattleRoom.ReadMonsters(setup.MonsterInfo)));
            Assert.Throws<System.InvalidOperationException>(() => BattleRoom.ReadPlayer(null));
            Assert.Throws<System.InvalidOperationException>(() => BattleRoom.ReadMonsters(null));
        }

        // 재접속 없음: 전투 중 끊기면 바로 이탈하고 남은 사람은 계속. 판정이 끝난 뒤 끊긴 사람은 승자에서 빠지지 않음
        [Test]
        public void Disconnect_LeavesAtOnceDuringBattle_ButNotAfterTheResult()
        {
            var setup = WithDefs(new BattleSetup { RoomId = "drop", RoomNo = 1 });
            setup.PlayerIds.Add(new[] { A, B });
            var room = new BattleRoom(setup, MainServerMap(), _scene) { State = BattleRoomState.InBattle };
            room.Begin();
            var holder = new GameObject("test server");
            try
            {
                var server = holder.AddComponent<BattleServer>();
                var connections = (System.Collections.Generic.Dictionary<int, (BattleRoom, string)>)typeof(BattleServer)
                    .GetField("_byConnection", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).GetValue(server);
                void Drop(int id, string player)
                {
                    var connection = new Mirror.NetworkConnectionToClient(id);
                    room.Players[player].Connection = connection;
                    connections[id] = (room, player);
                    server.OnDisconnected(connection);
                }

                Drop(1, A);
                Assert.IsTrue(room.Players[A].Left);
                Assert.IsNull(room.Battle.Find(A));
                Assert.IsNotNull(room.Battle.Find(B), "남은 사람은 계속");
                Assert.AreEqual(BattleRoomState.InBattle, room.State);

                room.Battle.Find(B).Hit(1000000f);
                room.Advance(0.1f);
                Assert.IsTrue(room.Battle.Finished);
                Drop(2, B);
                Assert.IsFalse(room.Players[B].Left, "판정 뒤");
                Assert.AreEqual(BattleRoomState.InBattle, room.State, "결과 보고가 방을 닫음");
            }
            finally { Object.DestroyImmediate(holder); }
        }

        [Test]
        public void ResultTime_DoesNotIncludeTheServerResultHold()
        {
            var setup = WithDefs(new BattleSetup { RoomId = "timer", RoomNo = 1 });
            setup.PlayerIds.Add(new[] { A, B });
            var room = new BattleRoom(setup, MainServerMap(), _scene);
            room.Begin();
            foreach (var player in room.Battle.Players) player.Hit(1000000f);
            room.Advance(0.1f);
            Assert.IsTrue(room.Battle.Finished);
            var finishedTick = room.Tick;
            Assert.That(finishedTick, Is.GreaterThan(0u));
            Assert.AreEqual(0, room.Advance(3f));
            Assert.AreEqual(finishedTick, room.CreateSnapshot().Tick);
        }
    }
}
