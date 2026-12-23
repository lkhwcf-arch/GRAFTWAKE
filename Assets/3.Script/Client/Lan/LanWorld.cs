using System;
using System.Collections.Generic;
using System.Linq;
using Mirror;
using N3.Client.Battle;
using N3.Client.Testing;
using N3.Client.View;
using N3.Shared.Content;
using N3.Shared.Gimmicks;
using UnityEngine;
using UnityEngine.InputSystem;

namespace N3.Client.Lan
{
    /// <summary>
    /// LAN 전투 화면. 두 PC 가 똑같이 씁니다: 내 입력을 방(LanHost)에 보내고, 받은 스냅샷을 0.1초 늦게 이어서 그립니다.
    /// 씬의 테스트 큐브는 카메라가 따라가는 기준점으로만 남기고(움직임·충돌 끔) 내 캐릭터 위치로 옮깁니다.
    /// 조작: WASD 이동, 마우스 조준, 왼쪽 클릭 공격, R 재장전, 왼쪽 Shift 대시, Q 궁극기, 1~3 무기, E 문·소생(누르고 있기).
    /// 전용 전투 서버 접속(BattleWorld)도 같은 화면을 씁니다: BattleWorld가 Send·LocalId를 정하고 서버 상태를 바꿔 넣습니다.
    /// </summary>
    sealed class LanWorld : MonoBehaviour
    {
        /// <summary>입력을 보내는 곳. null 이면 LAN(LanSession)으로 보냄.</summary>
        internal Action<LanInput> Send;
        /// <summary>내 플레이어 번호. 처음 값은 LanSession 의 번호.</summary>
        internal int LocalId;
        bool Lan => Send == null;
        internal bool SmokeInput;
        internal void DriveSmoke(LanInput input) { _input = input; Send?.Invoke(input); }

        const float InputInterval = 1f / 30f;
        const string TrialGroup = "GW_Stage1_1_1_Monsters_Trial"; // 씬에 세워 둔 시범 몬스터

        sealed class Tracer
        {
            public uint Id;
            public Vector3 Position, Direction, Offset; // Position: 받은 판정 탄도. Offset·Join: 보이는 탄만 총구에서 합류 (ShotTrail)
            public float Speed, Left, Travelled, Join;
            public bool FromMonster;
            public GameObject Orb; // 몬스터 탄 모습 (OrbPool). 없으면 단색 구
        }

        readonly SnapshotPlayback<LanSnapshot> _playback = new SnapshotPlayback<LanSnapshot>();
        readonly Queue<LanEvents> _events = new Queue<LanEvents>();
        readonly Dictionary<int, LanPlayerView> _players = new Dictionary<int, LanPlayerView>();
        readonly Dictionary<uint, LanMonsterView> _monsters = new Dictionary<uint, LanMonsterView>();
        readonly List<Tracer> _tracers = new List<Tracer>();
        readonly List<(int player, Vector3 from, float born)> _flesh = new List<(int, Vector3, float)>();
        PlayerBalance _playerData;
        MonsterBalance _monsterData;
        Transform _cube, _character;
        WeaponCursor _cursor;
        BattleHud _hud;
        Camera _view;
        CombatCamera _combat;
        Stage1ArenaPreview _preview;
        Gimmick _door;
        Mesh _ball;
        Material _playerShot, _monsterShot, _fleshBall;
        OrbPool _orbs;
        LanSnapshot _now;     // 지금 보여 주는 상태
        uint _latestTick, _rebaseTick;
        bool _received, _localDown, _rebase, _rebaseOld, _areaOpened;
        List<Renderer> _nextArea;
        Transform[] _nextRoots;
        LanInput _input;
        Vector3? _aim; // 마지막 조준점 (탄 높이)
        float _inputTimer;
        string _addresses = "";

        GWShadowPool _shadows;
        GraftLink _link;

        void Awake()
        {
            _playerData = BalanceJson.LoadPlayer();
            _monsterData = BalanceJson.LoadMonsters();
            _shadows = GWShadowPool.Create(transform);
            var mover = FindAnyObjectByType<TestCubeWasdMover>();
            if (mover == null) throw new InvalidOperationException("전투 씬에 플레이어(TestCubeWasdMover)가 없습니다.");
            _cube = mover.transform;
            _view = mover.ViewCamera;
            mover.enabled = false;
            Stage1ArenaPreview.PlaceAtStartDeck(_cube);
            _cube.GetComponent<CharacterController>().enabled = false;
            _cursor = _cube.GetComponent<WeaponCursor>();
            _character = _cube.GetComponentInChildren<PlayerWeapons>().transform;
            while (_character.parent != _cube) _character = _character.parent;
            _character.gameObject.SetActive(false);
            _preview = Stage1ArenaPreview.Create(_cube.gameObject); // 시작방 문을 엶

            var all = StageDressing.Walk(gameObject.scene); // 씬은 여기서 한 번만 훑음 (시범 몬스터·1-2 숨김·열기)
            var trial = StageDressing.FindActive(all, TrialGroup);
            if (trial) trial.gameObject.SetActive(false);
            var kind = MapDesignJson.Load().GimmickKind;
            _door = Gimmick.All.FirstOrDefault(g => g.Kind == kind);

            var sphere = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            _ball = sphere.GetComponent<MeshFilter>().sharedMesh;
            Destroy(sphere);
            _playerShot = new Material(BattleAssets.Get.ball) { color = new Color(1f, 0.85f, 0.3f) };
            _monsterShot = new Material(BattleAssets.Get.ball) { color = new Color(1f, 0.2f, 0.15f) };
            _fleshBall = new Material(BattleAssets.Get.ball) { color = new Color(0.8f, 0.1f, 0.35f) };
            _orbs = new OrbPool(transform, BattleAssets.Get.monsterOrb);
            _input.WeaponSlot = 1;
            LocalId = LanSession.LocalPlayerId;
            if (LanSession.IsHost) _addresses = LanSession.LocalAddresses();
            _hud = BattleHud.Create(transform);
            _link = GraftLink.Create(transform);
            // 카메라에 따로 붙여 결과 화면에서 이 화면이 꺼져도 사망 확대를 마치고 유지함
            _combat = _view.gameObject.AddComponent<CombatCamera>();
            _nextRoots = StageDressing.NextAreaRoots(all);
            _nextArea = StageDressing.Hide(_nextRoots); // 1-1 동안 1-2 모습만 숨김
            StageDressing.Haze(all);
        }

        /// <summary>전용 서버 재접속(BattleStart 다시 받음): 이미 받아 둔 스냅샷이 아닌 새 스냅샷부터 연출 기준으로 삼음.</summary>
        internal void Rejoin()
        {
            if (_combat) _combat.Rejoin(_received, _latestTick);
            if (_hud) _hud.ResetKills();
            _rebase = true;
            _rebaseOld = _received;
            _rebaseTick = _latestTick;
        }

        // 재접속: 받아 둔 옛 스냅샷과 그다음 첫 새 스냅샷은 HP 감소 연출(붉은 번쩍임·피) 없이 기준만 맞춤 (CombatCamera.Rejoin 과 같은 규칙)
        bool Quiet(uint tick)
        {
            if (!_rebase) return false;
            if (!_rebaseOld || unchecked((int)(tick - _rebaseTick)) > 0) _rebase = false;
            return true;
        }

        void OnDestroy()
        {
            CombatFx.ShowNextArea(_nextArea);
            if (_combat) Destroy(_combat);
            Destroy(_playerShot);
            Destroy(_monsterShot);
            Destroy(_fleshBall);
            _orbs?.Dispose();
        }

        void OnEnable() => Visible(true);
        void OnDisable() => Visible(false);

        void Visible(bool on)
        {
            if (_cursor) _cursor.enabled = on;
            if (_hud) _hud.gameObject.SetActive(on);
            if (_combat) _combat.Overlay = on; // 결과 화면에서는 피·흑백·쓰러짐 안내 없음 (확대 복귀는 계속)
            _orbs?.Visible(on); // 꺼진 동안 탄이 멈춘 채 보이지 않게
        }

        // ── 받기 ──

        internal void Receive(LanSnapshot snapshot)
        {
            if (_received && unchecked((int)(snapshot.Tick - _latestTick)) <= 0) return; // 순서가 뒤바뀌어 늦게 온 것
            _received = true;
            _latestTick = snapshot.Tick;
            _localDown = LocalDowned(snapshot.Players, LocalId); // 순서 지난 것은 위에서 버림: 가장 최근 받은 상태
            _playback.Add(snapshot, snapshot.Tick, Time.unscaledTimeAsDouble);
        }

        internal void Receive(LanEvents events) => _events.Enqueue(events);

        // ── 화면 ──

        void Update()
        {
            Play();
            ShowHud();
        }

        void Play()
        {
            // 전용 서버 전투: 격벽 교대·연결문 시연을 돌리지 않음 (서버 콜라이더와 어긋남). 시작문만 열린 채로 두고 연결문은 기믹 상태로 엶
            if (Lan) _preview?.Advance(Time.deltaTime);
            ReadInput();
            if (!_playback.Step(Time.unscaledDeltaTime, out var from, out var to, out var t, out var seconds)) return;
            _now = to;
            var timeScale = to.UltimateSecondsLeft > 0f ? _playerData.ultimate.monsterTimeScale : 1f;
            var quiet = Quiet(to.Tick);
            ShowPlayers(from, to, t, seconds, quiet);
            ShowMonsters(from, to, t, seconds, timeScale, quiet);
            _combat.Read(to, LocalId, Time.unscaledTime); // HUD 와 같은 스냅샷이라 50킬 색 전환과 줌이 같은 프레임에 시작
            var done = to.Phase == LanPhase.Cleared || to.Phase == LanPhase.Complete;
            if (_door && to.Phase != LanPhase.Failed) // 1-2 에 들어간 뒤에는 1-1 문은 계속 풀린 상태
                _door.Apply(to.Room >= 2 ? GimmickState.Solved : to.Phase < LanPhase.Objective ? GimmickState.Locked : to.Phase == LanPhase.Objective ? GimmickState.Active : GimmickState.Solved);
            if (done || to.Room >= 2)
            {
                _preview?.OpenConnector();
                CombatFx.ShowNextArea(_nextArea); // 연결문이 열리기 전에 되돌림
                _areaOpened = true;
            }
            else if (_areaOpened && to.Phase == LanPhase.Waiting) // F5 다시 시작: 다시 숨김
            {
                _areaOpened = false;
                StageDressing.Hide(_nextRoots, _nextArea); // 처음 찾아 둔 1-2 뿌리 재사용 (씬을 다시 훑지 않음)
            }
            if (done && to.Room >= 2) _preview?.OpenExit();
            MoveTracers(timeScale);
            while (_events.Count > 0 && _playback.Reached(_events.Peek().Tick)) Show(_events.Dequeue());
            DrawFlesh();
        }

        void ShowPlayers(in LanSnapshot from, in LanSnapshot to, float t, float seconds, bool quiet)
        {
            foreach (var state in to.Players)
            {
                if (!_players.TryGetValue(state.Id, out var view))
                {
                    _players[state.Id] = view = new LanPlayerView(state, _cube, _character, _playerData, transform);
                    if (state.Id == LocalId && _cursor) _cursor.Follow(view.Weapons);
                }
                var mine = state.Id == LocalId;
                var index = Array.FindIndex(from.Players, p => p.Id == state.Id);
                if (view.Show(index < 0 ? state : from.Players[index], state, t, seconds, mine ? _input.AimYaw : (float?)null,
                    CharacterMotion.PoseOf(state.Downed, state.ReviveSecondsLeft, to.Phase == LanPhase.Failed, to.FailReason), quiet) && mine && _cursor) _cursor.Kick();
                if (mine) _cube.position = view.Root.position; // 카메라와 가림 처리가 큐브를 따라감
            }
            var players = to.Players;
            foreach (var id in _players.Keys.Where(id => !Array.Exists(players, p => p.Id == id)).ToList())
            {
                _players[id].Remove();
                _players.Remove(id);
            }
            if (!_link) return;
            if (_players.TryGetValue(1, out var p1) && _players.TryGetValue(2, out var p2)) _link.Show(p1.Chest, p2.Chest, Time.unscaledDeltaTime);
            else _link.Hide();
        }

        void ShowMonsters(in LanSnapshot from, in LanSnapshot to, float t, float seconds, float timeScale, bool quiet)
        {
            var before = new Dictionary<uint, LanMonsterState>();
            foreach (var state in from.Monsters) before[state.Id] = state;
            var alive = new HashSet<uint>();
            foreach (var state in to.Monsters)
            {
                alive.Add(state.Id);
                if (!_monsters.TryGetValue(state.Id, out var view)) _monsters[state.Id] = view = new LanMonsterView(state, _monsterData, transform, _shadows);
                var threat = state.Position;
                var nearest = float.PositiveInfinity;
                foreach (var player in to.Players)
                {
                    var distance = (player.Position - state.Position).sqrMagnitude;
                    if (distance >= nearest) continue;
                    nearest = distance;
                    threat = player.Position;
                }
                view.Show(before.TryGetValue(state.Id, out var previous) ? previous : state, state, t, seconds, timeScale, threat, quiet);
            }
            foreach (var id in _monsters.Keys.Where(id => !alive.Contains(id)).ToList())
            {
                _monsters[id].Die(quiet);
                _monsters.Remove(id);
            }
        }

        void Show(LanEvents events)
        {
            foreach (var shot in events.Shots)
            {
                Vector3? muzzle = null;
                if (shot.PlayerId > 0 && _players.TryGetValue(shot.PlayerId, out var player)) muzzle = player.ShowShot();
                if (shot.PlayerId == 0 && _monsters.TryGetValue(shot.MonsterId, out var monster)) monster.ShowShot();
                // 내 탄은 지금 커서 거리에서, 상대 탄은 기본 거리에서 판정 탄도에 합류
                var aim = shot.PlayerId == LocalId && _aim.HasValue ? BattleMath.Flat(_aim.Value - shot.Origin).magnitude : ShotTrail.DefaultJoin;
                for (int i = 0; i < shot.Yaws.Length; i++)
                {
                    var direction = BattleMath.Forward(shot.Yaws[i]);
                    var (offset, join) = ShotTrail.Start(shot.Origin, direction, muzzle, aim);
                    _tracers.Add(new Tracer
                    {
                        Id = shot.FirstId + (uint)i, Position = shot.Origin, Direction = direction, Offset = offset, Join = join,
                        Speed = shot.Speed, Left = shot.Range, FromMonster = shot.PlayerId == 0,
                        Orb = shot.PlayerId == 0 ? _orbs.Take(shot.Origin, direction) : null,
                    });
                }
            }
            foreach (var end in events.ShotEnds)
            {
                var index = _tracers.FindIndex(s => s.Id == end.ShotId);
                if (index < 0) continue;
                if (end.Guarded) BattleFx.Spark(end.Position, -_tracers[index].Direction);
                _orbs.Give(_tracers[index].Orb);
                _tracers.RemoveAt(index);
            }
            foreach (var flesh in events.Flesh)
                for (int i = 0; i < flesh.Count; i++) _flesh.Add((flesh.PlayerId, flesh.Position, Time.time));
            if (events.Beams != null)
                foreach (var beam in events.Beams)
                    if (_monsters.TryGetValue(beam.MonsterId, out var laser)) laser.ShowBeam(beam.Origin, beam.End);
        }

        void MoveTracers(float timeScale)
        {
            for (int i = _tracers.Count - 1; i >= 0; i--)
            {
                var tracer = _tracers[i];
                var step = tracer.Speed * Time.deltaTime * (tracer.FromMonster ? timeScale : 1f);
                tracer.Position += tracer.Direction * step;
                tracer.Travelled += step;
                tracer.Left -= step;
                if (tracer.Left <= 0f)
                {
                    _orbs.Give(tracer.Orb);
                    _tracers.RemoveAt(i);
                    continue;
                }
                var at = ShotTrail.At(tracer.Position, tracer.Offset, tracer.Travelled, tracer.Join);
                if (tracer.Orb) tracer.Orb.transform.position = at;
                else Ball(at, tracer.FromMonster ? 0.3f : 0.12f, tracer.FromMonster ? _monsterShot : _playerShot);
            }
        }

        // 살점이 떠올랐다가 받는 사람에게 날아감. 회복은 판정 쪽에서 같은 시간 뒤에 함
        void DrawFlesh()
        {
            var pickup = _playerData.fleshPickup;
            for (int i = _flesh.Count - 1; i >= 0; i--)
            {
                var (id, from, born) = _flesh[i];
                var age = Time.time - born;
                if (age >= pickup.riseSeconds + pickup.travelSeconds || !_players.TryGetValue(id, out var player) || player.State.Downed)
                {
                    _flesh.RemoveAt(i);
                    continue;
                }
                var top = from + Vector3.up;
                Ball(age < pickup.riseSeconds ? Vector3.Lerp(from, top, age / pickup.riseSeconds)
                    : Vector3.Lerp(top, player.Chest, (age - pickup.riseSeconds) / pickup.travelSeconds), 0.25f, _fleshBall);
            }
        }

        void Ball(Vector3 at, float size, Material material) => Graphics.DrawMesh(_ball, Matrix4x4.TRS(at, Quaternion.identity, Vector3.one * size), material, 0);

        // ── 입력 ──

        void ReadInput()
        {
            if (SmokeInput) return;
            var keys = Keyboard.current;
            var mouse = Mouse.current;
            var pressed = false;
            var move = Vector2.zero;
            _input.Fire = _input.Interact = false;
            // 쓰러진 동안: 키·마우스를 안 읽음 (이동 0, 누름 횟수·무기·조준 그대로). 보내기·Sequence 는 계속해 연결 유지, 소생 스냅샷부터 다시 읽음
            // 받은 최신(쓰러짐 즉시) 또는 화면 재생 중(쓰러짐 연출이 끝날 때까지) 어느 쪽이든 쓰러짐이면 막음
            var down = _localDown || LocalDowned(_now.Players, LocalId);
            if (!down && keys != null && Application.isFocused)
            {
                static float Axis(bool plus, bool minus) => (plus ? 1f : 0f) - (minus ? 1f : 0f);
                move = new Vector2(Axis(keys.dKey.isPressed || keys.rightArrowKey.isPressed, keys.aKey.isPressed || keys.leftArrowKey.isPressed),
                    Axis(keys.wKey.isPressed || keys.upArrowKey.isPressed, keys.sKey.isPressed || keys.downArrowKey.isPressed));
                _input.Interact = keys.eKey.isPressed;
                if (keys.rKey.wasPressedThisFrame) { _input.ReloadCount++; pressed = true; }
                if (keys.leftShiftKey.wasPressedThisFrame) { _input.DashCount++; pressed = true; }
                if (keys.qKey.wasPressedThisFrame) { _input.UltimateCount++; pressed = true; }
                foreach (var weapon in _playerData.weapons)
                    if (weapon.slot >= 1 && weapon.slot <= 9 && keys[Key.Digit1 + (weapon.slot - 1)].wasPressedThisFrame) { _input.WeaponSlot = (byte)weapon.slot; pressed = true; }
            }
            if (!down && mouse != null && Application.isFocused)
            {
                _input.Fire = mouse.leftButton.isPressed;
                if (mouse.leftButton.wasPressedThisFrame) { _input.FireCount++; pressed = true; }
                Aim(mouse.position.ReadValue()); // 흔들림 보정은 BattleMath.AimPoint 가 함
            }
            var camera = _view.transform;
            var forward = BattleMath.Flat(camera.forward).normalized;
            var right = BattleMath.Flat(camera.right).normalized;
            var direction = Vector3.ClampMagnitude(right * move.x + forward * move.y, 1f);
            _input.MoveX = direction.x;
            _input.MoveZ = direction.z;

            _inputTimer += Time.unscaledDeltaTime;
            if (!NetworkClient.isConnected || (!pressed && _inputTimer < InputInterval)) return;
            _inputTimer = 0f;
            _input.Sequence++;
            if (Lan) NetworkClient.Send(_input, Channels.Unreliable);
            else Send(_input);
        }

        internal static bool LocalDowned(LanPlayerState[] players, int localId) =>
            players != null && Array.Exists(players, p => p.Id == localId && p.Downed);

        // 탄이 나는 높이(LanPlayer.Chest, 서버도 같음)에서 마우스가 가리키는 곳을 봄: 탄이 커서 아래를 지나감.
        // 기준은 화면에 보이는 내 위치(_cube): 탄 이벤트도 같은 지연으로 재생돼 화면 위 커서와 맞음
        void Aim(Vector2 pointer)
        {
            if (!BattleMath.AimPoint(_view, pointer, _cube.position.y + LanPlayer.ShotHeight - LanPlayer.Height * 0.5f, out var aim)) return;
            _aim = aim;
            var look = BattleMath.Flat(aim - _cube.position);
            if (look.sqrMagnitude > 0.01f) _input.AimYaw = Quaternion.LookRotation(look).eulerAngles.y;
        }

        // ── 화면 표시 ──

        void ShowHud()
        {
            _hud.SetMessage(Message());
            if (Lan) _hud.SetInfo((_players.Count < LanSession.MaxPlayers ? "상대를 기다리는 중\n" : "") + (LanSession.IsHost ? $"이 PC 의 IP: {_addresses}\nF5 다시 시작   " : "") + "F10 나가기");
            if (!_received || _now.Players == null) return;
            _hud.Show(_now, LocalId, _playerData, Time.time);
            _hud.Flash(Time.unscaledTime - _combat.MilestoneAt);
            for (int id = 1; id <= LanSession.MaxPlayers; id++)
            {
                var here = _players.TryGetValue(id, out var player);
                _hud.PlaceMarker(id, here ? _view.WorldToScreenPoint(player.Root.position + Vector3.up * 1.6f) - (Vector3)_combat.ShakePixels : Vector3.zero, here);
            }
        }

        string Message()
        {
            if (!_received) return "전투를 준비하는 중...";
            foreach (var player in _players.Values)
            {
                var state = player.State;
                if (!state.Downed || _now.Phase == LanPhase.Failed) continue;
                var progress = state.ReviveSecondsDone > 0f ? $"소생 중 {state.ReviveSecondsDone:0.0} / {_playerData.revive.holdSeconds:0.0}초" : $"남은 시간 {state.ReviveSecondsLeft:0.0}초";
                return player.Id == LocalId ? "쓰러졌습니다. " + progress : $"P{player.Id} 가 쓰러졌습니다. 옆에서 E 를 누르고 있으세요. {progress}";
            }
            switch (_now.Phase)
            {
                case LanPhase.Waiting: return "아레나로 들어가면 시작합니다.";
                case LanPhase.StartDelay: return $"{_now.PhaseSecondsLeft:0.0}초 뒤 시작";
                case LanPhase.Objective: return $"문 앞에서 E: 문 열기. 남은 시간 {_now.PhaseSecondsLeft:0.0}초";
                case LanPhase.Cleared: return _now.Room >= 2 ? "출구가 열렸습니다. 다리로 나가세요." : "문이 열렸습니다. 다음 방으로 가세요.";
                case LanPhase.Complete: return "성공" + Again();
                case LanPhase.Failed: return "실패: " + _now.FailReason + Again();
                default: return "";
            }
        }

        string Again() => !Lan ? "\n잠시 뒤 로비로 돌아갑니다." : LanSession.IsHost ? "\nF5 다시 시작" : "\n방을 만든 사람이 다시 시작할 수 있습니다.";
    }
}
