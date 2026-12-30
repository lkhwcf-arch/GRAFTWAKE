using System;
using System.Collections.Generic;
using System.Linq;
using Mirror;
using N3.Client.Battle;
using N3.Client.Testing;
using N3.Client.View;
using N3.Shared.Content;
using N3.Shared.Maps;
using N3.Shared.Gimmicks;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.InputSystem;

namespace N3.Client.Lan
{
    /// <summary>
    /// LAN 전투 화면. 두 PC 가 똑같이 씁니다: 내 입력을 방(LanHost)에 보내고, 받은 스냅샷을 0.1초 늦게 이어서 그립니다.
    /// 씬의 플레이어(CharacterController + PlayerWeapons, 테스트 큐브)는 카메라가 따라가는 기준점으로만 남기고(움직임·충돌 끔) 내 캐릭터 위치로 옮깁니다.
    /// 포획형에게 붙잡히면 A·D 를 번갈아 눌러 풀려납니다 (화면 아래 게이지).
    /// 조작: WASD 이동, 마우스 조준, 왼쪽 클릭 공격(재장전 중에는 타이밍 재장전), R 재장전, 왼쪽 Shift 대시, Q 궁극기, 1~3 무기, E 문·소생(누르고 있기).
    /// 이동은 스테이지 준비 확인(StageGate)을 통과한 뒤부터 받습니다. 그 전에도 스냅샷·이벤트 수신, 표시 초기화, 멈춤 입력 보내기는 계속합니다.
    /// 책임: 입력 LanInputReader, 탄 ShotTracers, 몬스터 MonsterViews. 여기서는 받기·재생·플레이어·HUD·스테이지 연출만.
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
        /// <summary>스모크 입력. 막힌 동안(LocalBlocked)은 보내지 않고 누른 횟수를 마지막 보낸 값으로 되돌려, 풀린 뒤 몰아 보내지 않음.</summary>
        internal void DriveSmoke(ref LanInput input)
        {
            if (_reader == null) return; // Awake 실패(!Initialized)로 _reader 를 못 만든 경우만
            if (LocalBlocked)
            {
                input.FireCount = _reader.Input.FireCount;
                input.ReloadCount = _reader.Input.ReloadCount;
                input.DashCount = _reader.Input.DashCount;
                input.UltimateCount = _reader.Input.UltimateCount;
                return;
            }
            if (input.FireCount != _reader.Input.FireCount) _reload.Click(Time.unscaledTime);
            _reader.Input = input;
            Send?.Invoke(input);
        }
        /// <summary>스모크: 지금 누르면 타이밍 재장전 성공.</summary>
        internal bool ReloadInZone => _reload.InZone(Time.unscaledTime);
        internal int PerfectReloads => _reload.Perfects;
        /// <summary>Awake 를 끝까지 마침. Unity 는 AddComponent 중 Awake 예외를 부른 쪽에 넘기지 않아, 만든 쪽(SceneFlow·LanSession)이 이것으로 실패를 알아냄.</summary>
        internal bool Initialized { get; private set; }

        const string TrialGroup = "GW_Stage1_1_1_Monsters_Trial"; // 씬에 세워 둔 시범 몬스터

        readonly SnapshotPlayback<LanSnapshot> _playback = new SnapshotPlayback<LanSnapshot>();
        readonly Queue<LanEvents> _events = new Queue<LanEvents>();
        readonly Dictionary<int, LanPlayerView> _players = new Dictionary<int, LanPlayerView>();
        readonly List<int> _gone = new List<int>(); // 매 프레임 새 목록을 만들지 않음
        readonly List<(int player, Vector3 from, float born)> _flesh = new List<(int, Vector3, float)>();
        PlayerBalance _playerData;
        Transform _cube, _character;
        WeaponCursor _cursor;
        BattleHud _hud;
        Camera _view;
        CombatCamera _combat;
        Stage1ArenaPreview _preview;
        Gimmick _door;
        Mesh _ball;
        Material _fleshBall;
        LanInputReader _reader;
        readonly ReloadTimer _reload = new ReloadTimer(); // 내 재장전 게이지. 재생 지연 없이 받은 최신 상태로
        ShotTracers _shots;
        MonsterViews _monsters;
        StageGate _gate;
        LanSnapshot _now;     // 지금 보여 주는 상태
        uint _latestTick;
        bool _received, _localDown, _localBound, _areaOpened;
        List<Renderer> _nextArea;
        Transform[] _nextRoots;
        double _timeline;     // 지난 프레임의 재생 시각
        float _timeScale = 1f;
        string _addresses = "";
        int _infoPlayers = -1; // 안내 문구를 만든 때의 인원. 바뀔 때만 다시 만듦

        GWShadowPool _shadows;
        GraftLink _link;
        Stage.LiftRide _ride; // 1-2 → 2스테이지 승강기를 타는 중
        bool _rode;
        int _hall = StageTwoLayout.Room; // 다음에 출구를 열 2스테이지 방

        void Awake()
        {
            _playerData = BalanceJson.LoadPlayer();
            _shadows = GWShadowPool.Create(transform);
            _cube = FindPlayer(gameObject.scene);
            _view = FindView(_cube);
            if (!_view.TryGetComponent(out CameraFollow _)) _view.gameObject.AddComponent<CameraFollow>(); // 테스트 큐브가 없어도 같은 추적
            if (_cube.TryGetComponent(out TestCubeWasdMover mover)) mover.enabled = false; // 있으면 끔: 큐브는 내 캐릭터 위치만 따라감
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
            _fleshBall = new Material(BattleAssets.Get.ball) { color = new Color(0.8f, 0.1f, 0.35f) };
            _shots = new ShotTracers(transform, _ball);
            _monsters = new MonsterViews(BalanceJson.LoadMonsters(), transform, _shadows);
            _reader = new LanInputReader(_playerData);
            LocalId = LanSession.LocalPlayerId;
            if (LanSession.IsHost) _addresses = LanSession.LocalAddresses();
            _hud = BattleHud.Create(transform);
            _hud.ResetKills(); // 2스테이지처럼 처치가 쌓인 채 새 화면이 떠도, 누적 처치를 새 콤보로 세지 않음 (타기 전 콤보는 이어짐)
            _link = GraftLink.Create(transform);
            // 카메라에 따로 붙여 결과 화면에서 이 화면이 꺼져도 사망 확대를 마치고 유지함
            _combat = _view.gameObject.AddComponent<CombatCamera>();
            _combat.MaxHp = _playerData.health.maxHp;
            _nextRoots = StageDressing.NextAreaRoots(all);
            _nextArea = StageDressing.Hide(_nextRoots); // 1-1 동안 1-2 모습만 숨김
            StageDressing.Haze(all);
            _gate = new StageGate(gameObject.scene, "전투 화면");
            Initialized = true;
        }

        // 이 씬의 플레이어: 무기(PlayerWeapons)를 든 CharacterController. 테스트 큐브 컴포넌트에 기대지 않음
        static Transform FindPlayer(UnityEngine.SceneManagement.Scene scene)
        {
            foreach (var weapons in FindObjectsByType<PlayerWeapons>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
            {
                var body = weapons.GetComponentInParent<CharacterController>();
                if (body && body.gameObject.scene == scene) return body.transform;
            }
            throw new InvalidOperationException("전투 씬에 플레이어(CharacterController + PlayerWeapons)가 없습니다.");
        }

        // 플레이어를 따라가는(PositionConstraint 소스) 이 씬의 카메라. 없으면 이 씬에 켜진 카메라가 하나뿐일 때만 그것
        static Camera FindView(Transform player)
        {
            Camera only = null;
            var count = 0;
            foreach (var camera in FindObjectsByType<Camera>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
            {
                if (camera.gameObject.scene != player.gameObject.scene) continue;
                var rig = camera.GetComponentInParent<PositionConstraint>();
                if (rig && rig.sourceCount > 0 && rig.GetSource(0).sourceTransform == player) return camera;
                only = camera;
                count++;
            }
            if (count == 1) return only;
            throw new InvalidOperationException("전투 씬에서 플레이어를 따라가는 카메라(PositionConstraint)를 찾지 못했습니다.");
        }

        void OnDestroy()
        {
            CombatFx.ShowNextArea(_nextArea);
            if (_combat) Destroy(_combat);
            Destroy(_fleshBall);
            _shots?.Dispose();
        }

        void OnEnable() => Visible(true);
        void OnDisable() => Visible(false);

        void Visible(bool on)
        {
            if (_cursor) _cursor.enabled = on;
            if (_hud) _hud.gameObject.SetActive(on);
            if (_combat) _combat.Overlay = on; // 결과 화면에서는 피·흑백·쓰러짐 안내 없음 (확대 복귀는 계속)
            _shots?.Visible(on); // 꺼진 동안 탄이 멈춘 채 보이지 않게
        }

        // ── 받기 ──

        internal void Receive(LanSnapshot snapshot)
        {
            if (_received && unchecked((int)(snapshot.Tick - _latestTick)) <= 0) return; // 순서가 뒤바뀌어 늦게 온 것
            _received = true;
            _latestTick = snapshot.Tick;
            // 순서 지난 것은 위에서 버림: 가장 최근 받은 상태에서 쓰러짐 또는 내 플레이어 없음. Players 가 null 이면 LocalDowned 결과 그대로
            _localDown = LocalDowned(snapshot.Players, LocalId) || snapshot.Players != null && IndexOf(snapshot.Players, LocalId) < 0;
            var me = snapshot.Players == null ? -1 : IndexOf(snapshot.Players, LocalId);
            _localBound = me >= 0 && snapshot.Players[me].Bound;
            FollowReload(snapshot.Players);
            _playback.Add(snapshot, snapshot.Tick, Time.unscaledTimeAsDouble);
        }

        void FollowReload(LanPlayerState[] players)
        {
            var index = players == null ? -1 : IndexOf(players, LocalId);
            var now = Time.unscaledTime;
            if (index < 0)
            {
                _reload.End(now);
                return;
            }
            int slot = players[index].WeaponSlot;
            var weapon = _playerData.InSlot(slot);
            _reload.Follow(players[index].Reloading && weapon != null, slot, weapon == null ? 0f : weapon.reloadSeconds, now, Mathf.Clamp((float)NetworkTime.rtt, 0f, 0.5f));
        }

        internal void Receive(LanEvents events) => _events.Enqueue(events);

        // ── 화면 ──

        void Update()
        {
            if (!Initialized) return; // Awake 실패: 만든 쪽이 실패로 처리함
            _gate.Check(LocalFeet(), _view, _hud && _combat && _character);
            Play();
            ShowHud();
        }

        Vector3? LocalFeet() => _players.TryGetValue(LocalId, out var me) ? me.Root.position + Vector3.down * (LanPlayer.Height * 0.5f) : (Vector3?)null;

        void Play()
        {
            ReadInput();
            if (_ride) // 판정이 끝난 상태라 그대로 두고, 자리는 LiftRide 가 발판과 같이 내림
            {
                foreach (var player in _players.Values) player.Stand();
                return;
            }
            if (!_playback.Step(Time.unscaledDeltaTime, out var from, out var to, out var t, out var seconds)) return;
            var played = Mathf.Max(0f, (float)(_playback.Timeline - _timeline)); // 이번 프레임에 흐른 재생 시간 (탄도 이 시간으로)
            _timeline = _playback.Timeline;
            _now = to;
            _timeScale = to.UltimateSecondsLeft > 0f ? _playerData.ultimate.monsterTimeScale : 1f;
            ShowPlayers(from, to, t, seconds);
            _monsters.Show(from, to, t, seconds, _timeScale);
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
            if (_hall < to.Room || _hall == to.Room && to.Phase == LanPhase.Cleared) Stage.StageTwo.OpenExit(gameObject.scene, _hall++);
            if (to.Phase == LanPhase.Complete && to.Room == 2) Ride();
            _shots.Move(played, _timeScale);
            while (_events.Count > 0 && _playback.Reached(_events.Peek().Tick)) Show(_events.Dequeue());
            DrawFlesh();
        }

        // 한 번만 출발. 다음 씬은 방장(LanHost)이나 전투 서버(BattleStart)가 두 PC 에 같이 알림
        void Ride()
        {
            if (_rode) return;
            _rode = true;
            _events.Clear();
            _flesh.Clear();
            _shots.Clear();
            if (_link) _link.Hide();
            var riders = new List<Transform> { _cube };
            foreach (var player in _players.Values) riders.Add(player.Root);
            _ride = Stage.LiftRide.Begin(gameObject.scene, _view.GetComponentInParent<PositionConstraint>(), riders.ToArray());
        }

        void ShowPlayers(in LanSnapshot from, in LanSnapshot to, float t, float seconds)
        {
            foreach (var state in to.Players)
            {
                if (!_players.TryGetValue(state.Id, out var view))
                {
                    _players[state.Id] = view = new LanPlayerView(state, _cube, _character, _playerData, transform);
                    if (state.Id == LocalId && _cursor) _cursor.Follow(view.Weapons);
                }
                var mine = state.Id == LocalId;
                var index = IndexOf(from.Players, state.Id);
                if (view.Show(index < 0 ? state : from.Players[index], state, t, seconds, mine ? _reader.Input.AimYaw : (float?)null,
                    CharacterMotion.PoseOf(state.Downed, state.ReviveSecondsLeft, to.Phase == LanPhase.Failed, to.FailReason)) && mine) Kick(view);
                if (mine) _cube.position = view.Root.position; // 카메라와 가림 처리가 큐브를 따라감
            }
            _gone.Clear();
            foreach (var id in _players.Keys)
                if (IndexOf(to.Players, id) < 0) _gone.Add(id);
            foreach (var id in _gone)
            {
                _players[id].Remove();
                _players.Remove(id);
            }
            if (!_link) return;
            if (_players.TryGetValue(1, out var p1) && _players.TryGetValue(2, out var p2)) _link.Show(p1.Chest, p2.Chest, Time.unscaledDeltaTime);
            else _link.Hide();
        }

        void Kick(LanPlayerView view)
        {
            if (_cursor) _cursor.Kick();
            _combat.Kick(view.Weapon, view.Root.forward, Time.unscaledTime);
        }

        static int IndexOf(LanPlayerState[] players, int id)
        {
            for (int i = 0; i < players.Length; i++)
                if (players[i].Id == id) return i;
            return -1;
        }

        const int LateMs = 300;

        // 화면이 끊겼다 이어지면 밀린 이벤트가 한 프레임에 몰려 옴: 늦은 것의 순간 연출(화염·광선·탄흔)은 건너뛰고, 날아가는 탄은 지금 자리에 맞춤
        internal static bool Late(float since) => since * 1000 > LateMs;

        void Show(LanEvents events)
        {
            var since = (float)_playback.Since(events.Tick - 1); // 판정 탄은 발사 스텝에 이미 한 스텝 날아감: 그 시작부터 지금까지
            var late = Late(since);
            foreach (var shot in events.Shots)
            {
                Vector3? muzzle = null;
                if (!late && shot.PlayerId > 0 && _players.TryGetValue(shot.PlayerId, out var player)) muzzle = player.ShowShot();
                if (!late && shot.PlayerId == 0 && _monsters.TryGet(shot.MonsterId, out var monster)) monster.ShowShot();
                _shots.Add(shot, muzzle, since, _timeScale);
            }
            foreach (var end in events.ShotEnds) _shots.End(end, !late);
            foreach (var flesh in events.Flesh)
                for (int i = 0; i < flesh.Count; i++) _flesh.Add((flesh.PlayerId, flesh.Position, Time.time - Mathf.Max(0f, since)));
            if (events.Beams != null && !late)
                foreach (var beam in events.Beams)
                    if (_monsters.TryGet(beam.MonsterId, out var laser)) laser.ShowBeam(beam.Origin, beam.End);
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
                ShotTracers.Ball(_ball, age < pickup.riseSeconds ? Vector3.Lerp(from, top, age / pickup.riseSeconds)
                    : Vector3.Lerp(top, player.Chest, (age - pickup.riseSeconds) / pickup.travelSeconds), 0.25f, _fleshBall);
            }
        }

        // ── 입력 ──

        void ReadInput()
        {
            if (SmokeInput) return;
            // 막힘: LocalBlocked, 창 포커스 없음.
            // 막힌 동안 키·마우스를 안 읽음 (이동 0, 누름 횟수·무기·조준 그대로). 보내기·Sequence 는 계속해 연결 유지
            var blocked = LocalBlocked || !Application.isFocused;
            var clicks = _reader.Input.FireCount;
            var send = _reader.Read(_view, _cube.position, blocked, _localBound, NetworkClient.isConnected, Time.unscaledDeltaTime);
            if (_reader.Input.FireCount != clicks) _reload.Click(Time.unscaledTime);
            if (!send) return;
            if (Lan) NetworkClient.Send(_reader.Input, Channels.Unreliable);
            else Send(_reader.Input);
        }

        // 스테이지 준비 확인 전, 재생 중인 상태 또는 받은 최신 스냅샷에 내 플레이어 없음, 쓰러짐(받은 최신 또는 재생 중인 상태, 쓰러짐 연출이 끝날 때까지)
        bool LocalBlocked => !Initialized || !_gate.Open || !_players.ContainsKey(LocalId) || _localDown || LocalDowned(_now.Players, LocalId);

        internal static bool LocalDowned(LanPlayerState[] players, int localId)
        {
            if (players == null) return false;
            foreach (var p in players)
                if (p.Id == localId && p.Downed) return true;
            return false;
        }

        // ── 화면 표시 ──

        void ShowHud()
        {
            // 내가 쓰러지면 CombatCamera 의 띠가 같은 자리에 나오므로 안내는 그 둘째 줄에만
            var down = _combat.Downed(out _);
            _combat.Notice = down ? DownNotice() : null;
            _hud.SetMessage(down ? "" : Message());
            if (Lan && _infoPlayers != _players.Count)
            {
                _infoPlayers = _players.Count;
                _hud.SetInfo((_players.Count < LanSession.MaxPlayers ? "상대를 기다리는 중\n" : "") + (LanSession.IsHost ? $"이 PC 의 IP: {_addresses}\nF5 다시 시작   " : "") + "F10 나가기");
            }
            if (!_received || _now.Players == null) return;
            _hud.Show(_now, LocalId, _playerData, Time.time);
            _hud.ShowReload(_reload, Time.unscaledTime);
            var mine = IndexOf(_now.Players, LocalId);
            if (mine >= 0 && _now.Players[mine].Bound) _hud.ShowEscape(_now.Players[mine].EscapePresses, GrabHold.Needed(OneStanding(_now.Players)), _reader.NextEscape);
            else _hud.ShowEscape(0, 0, "");
            _hud.Flash(Time.unscaledTime - _combat.MilestoneAt);
            for (int id = 1; id <= LanSession.MaxPlayers; id++)
            {
                var here = _players.TryGetValue(id, out var player);
                _hud.PlaceMarker(id, here ? _view.WorldToScreenPoint(player.Root.position + Vector3.up * 1.6f) - (Vector3)_combat.ShakePixels : Vector3.zero, here);
            }
        }

        static bool OneStanding(LanPlayerState[] players)
        {
            var standing = 0;
            for (int i = 0; i < players.Length; i++)
                if (!players[i].Downed) standing++;
            return standing == 1;
        }

        /// <summary>내가 쓰러진 동안 띠의 둘째 줄: 실패 사유와 다음 안내, 소생 진행. null = 띠의 기본 안내(남은 시간).</summary>
        string DownNotice()
        {
            if (_now.Phase == LanPhase.Failed) return _now.FailReason + Again();
            var me = IndexOf(_now.Players, LocalId);
            return me >= 0 && _now.Players[me].ReviveSecondsDone > 0f ? $"소생 중 {_now.Players[me].ReviveSecondsDone:0.0} / {_playerData.revive.holdSeconds:0.0}초" : null;
        }

        string Message()
        {
            if (!_received || !_gate.Open) return "전투를 준비하는 중...";
            foreach (var player in _players.Values)
            {
                var state = player.State;
                if (player.Id != LocalId && state.Bound) return $"P{player.Id} 가 붙잡혔습니다. 팔을 쏘거나 베어 구하세요.";
                if (player.Id == LocalId || !state.Downed || _now.Phase == LanPhase.Failed) continue; // 나는 띠(DownNotice)
                var progress = state.ReviveSecondsDone > 0f ? $"소생 중 {state.ReviveSecondsDone:0.0} / {_playerData.revive.holdSeconds:0.0}초" : $"남은 시간 {state.ReviveSecondsLeft:0.0}초";
                return $"P{player.Id} 가 쓰러졌습니다. 옆에서 E 를 누르고 있으세요. {progress}";
            }
            switch (_now.Phase)
            {
                case LanPhase.Waiting: return "아레나로 들어가면 시작합니다.";
                case LanPhase.StartDelay: return $"{_now.PhaseSecondsLeft:0.0}초 뒤 시작";
                case LanPhase.Objective: return $"문 앞에서 E: 문 열기. 남은 시간 {_now.PhaseSecondsLeft:0.0}초";
                case LanPhase.Cleared: return _now.Room == 2 ? "출구가 열렸습니다. 둘 다 다리 끝 승강기에 타세요." : "문이 열렸습니다. 다음 방으로 가세요.";
                case LanPhase.Complete: return _now.Room == 2 ? "2스테이지로 내려갑니다." : "성공" + Again();
                case LanPhase.Failed: return "실패: " + _now.FailReason + Again();
                default: return "";
            }
        }

        string Again() => !Lan ? "\n잠시 뒤 로비로 돌아갑니다." : LanSession.IsHost ? "\nF5 다시 시작" : "\n방을 만든 사람이 다시 시작할 수 있습니다.";
    }

    /// <summary>
    /// LanWorld 의 내 입력: 키·마우스를 LanInput 으로 바꾸고 30회/초(누르면 바로) 보낼 때를 알려 줌.
    /// 막힌 동안은 읽지 않아 누름이 쌓이지 않고, 막힌 동안 누르고 있던 이동·발사·E 는 막힘이 풀린 뒤 한 번 뗄 때까지 무시합니다
    /// (로딩 직후·소생 직후·구조 취소 뒤·포커스 복귀 직후 저절로 움직이거나 쏘거나 소생을 이어 가지 않게).
    /// </summary>
    sealed class LanInputReader
    {
        const float Interval = 1f / 30f;

        [Flags]
        enum Hold { None = 0, Move = 1, Fire = 2, Interact = 4, All = Move | Fire | Interact }

        internal LanInput Input;

        readonly PlayerBalance _data;
        float _timer;
        Hold _latched = Hold.All;
        bool _bound;
        int _escape; // 붙잡힌 동안 마지막으로 누른 쪽 (-1 = A, 1 = D, 0 = 아직)

        /// <summary>붙잡힌 동안 다음에 누를 키.</summary>
        internal string NextEscape => _escape == 0 ? "A 또는 D" : _escape < 0 ? "D" : "A";

        internal LanInputReader(PlayerBalance data)
        {
            _data = data;
            Input.WeaponSlot = 1;
        }

        /// <param name="body">화면에 보이는 내 위치 (조준 기준: 탄 이벤트도 같은 지연으로 재생돼 화면 위 커서와 맞음)</param>
        /// <param name="blocked">키·마우스를 읽지 않음</param>
        /// <param name="bound">포획형에게 붙잡힘: 이동 키는 탈출용 A·D 만, 공격·재장전·대시·교체는 읽지 않음</param>
        /// <returns>지금 보낼 차례 (Sequence 를 올림)</returns>
        internal bool Read(Camera view, Vector3 body, bool blocked, bool bound, bool connected, float deltaTime)
        {
            var keys = Keyboard.current;
            var mouse = Mouse.current;
            var pressed = false;
            var move = Vector2.zero;
            Input.Fire = Input.Interact = false;
            _latched = blocked ? Hold.All : _latched & Held(keys, mouse);
            if (bound != _bound) _escape = 0;
            _bound = bound;
            if (!blocked && bound && keys != null)
            {
                bool left = keys.aKey.wasPressedThisFrame || keys.leftArrowKey.wasPressedThisFrame, right = keys.dKey.wasPressedThisFrame || keys.rightArrowKey.wasPressedThisFrame;
                if (left || right) { _escape = left ? -1 : 1; pressed = true; }
                var held = _escape < 0 ? keys.aKey.isPressed || keys.leftArrowKey.isPressed : keys.dKey.isPressed || keys.rightArrowKey.isPressed;
                if (_escape != 0 && held) move.x = _escape;
                if (keys.qKey.wasPressedThisFrame) { Input.UltimateCount++; pressed = true; }
            }
            else if (!blocked && keys != null)
            {
                static float Axis(bool plus, bool minus) => (plus ? 1f : 0f) - (minus ? 1f : 0f);
                if ((_latched & Hold.Move) == 0)
                    move = new Vector2(Axis(keys.dKey.isPressed || keys.rightArrowKey.isPressed, keys.aKey.isPressed || keys.leftArrowKey.isPressed),
                        Axis(keys.wKey.isPressed || keys.upArrowKey.isPressed, keys.sKey.isPressed || keys.downArrowKey.isPressed));
                Input.Interact = (_latched & Hold.Interact) == 0 && keys.eKey.isPressed;
                if (keys.rKey.wasPressedThisFrame) { Input.ReloadCount++; pressed = true; }
                if (keys.leftShiftKey.wasPressedThisFrame) { Input.DashCount++; pressed = true; }
                if (keys.qKey.wasPressedThisFrame) { Input.UltimateCount++; pressed = true; }
                foreach (var weapon in _data.weapons)
                    if (weapon.slot >= 1 && weapon.slot <= 9 && keys[Key.Digit1 + (weapon.slot - 1)].wasPressedThisFrame) { Input.WeaponSlot = (byte)weapon.slot; pressed = true; }
            }
            if (!blocked && mouse != null)
            {
                if (!bound && (_latched & Hold.Fire) == 0)
                {
                    Input.Fire = mouse.leftButton.isPressed;
                    if (mouse.leftButton.wasPressedThisFrame) { Input.FireCount++; pressed = true; }
                }
                Point(view, mouse.position.ReadValue(), body); // 흔들림 보정은 BattleMath.AimPoint 가 함
            }
            var camera = view.transform;
            var forward = BattleMath.Flat(camera.forward).normalized;
            var side = BattleMath.Flat(camera.right).normalized;
            var direction = Vector3.ClampMagnitude(side * move.x + forward * move.y, 1f);
            Input.MoveX = direction.x;
            Input.MoveZ = direction.z;

            _timer += deltaTime;
            if (!connected || (!pressed && _timer < Interval)) return false;
            _timer = 0f;
            Input.Sequence++;
            return true;
        }

        static Hold Held(Keyboard keys, Mouse mouse)
        {
            var held = Hold.None;
            if (keys != null)
            {
                if (keys.wKey.isPressed || keys.aKey.isPressed || keys.sKey.isPressed || keys.dKey.isPressed
                    || keys.upArrowKey.isPressed || keys.leftArrowKey.isPressed || keys.downArrowKey.isPressed || keys.rightArrowKey.isPressed) held |= Hold.Move;
                if (keys.eKey.isPressed) held |= Hold.Interact;
            }
            if (mouse != null && mouse.leftButton.isPressed) held |= Hold.Fire;
            return held;
        }

        // 총은 보이는 탄이 나는 총구 높이에서 마우스가 가리키는 곳을 총구 선이 지나게(GunAim), 칼은 몸 가운데가 그쪽을 봄
        void Point(Camera view, Vector2 pointer, Vector3 body)
        {
            var gun = !(_data.InSlot(Input.WeaponSlot) ?? _data.weapons[0]).IsBlade;
            if (!BattleMath.AimPoint(view, pointer, body.y + (gun ? GunAim.MuzzleHeight : LanPlayer.ShotHeight) - LanPlayer.Height * 0.5f, out var aim)) return;
            var look = BattleMath.Flat(aim - body);
            if (look.sqrMagnitude > 0.01f) Input.AimYaw = gun ? GunAim.Yaw(look) : Quaternion.LookRotation(look).eulerAngles.y;
        }
    }

    /// <summary>
    /// LanWorld 의 탄 모습: 받은 발사 이벤트대로 총구에서 나와 판정 탄도에 합류하고(ShotTrail), 재생 시각(SnapshotPlayback)과 같은 속도로 날아가
    /// 서버가 끝낸 탄(ShotEnd)은 그 스텝을 재생할 때, 사거리 끝 탄은 사거리에서 지웁니다. 발사 스텝에 서버가 이미 옮긴 거리도 처음에 따라잡습니다.
    /// </summary>
    sealed class ShotTracers
    {
        sealed class Tracer
        {
            public uint Id;
            public Vector3 Position, Direction, Offset; // Position: 판정 탄도. Offset·Join: 보이는 탄만 총구에서 합류 (ShotTrail)
            public float Speed, Left, Travelled, Join;
            public bool FromMonster;
            public GameObject Orb; // 몬스터 탄 모습 (OrbPool). 없으면 단색 구
            public LineRenderer Trail; // 플레이어 탄 선 (BulletTrails). 없으면 단색 구
        }

        readonly List<Tracer> _tracers = new List<Tracer>();
        readonly Stack<Tracer> _spare = new Stack<Tracer>(); // 산탄마다 새로 만들지 않음
        readonly Mesh _ball;
        readonly Material _playerShot, _monsterShot;
        readonly OrbPool _orbs;
        readonly BulletTrails _trails;

        internal ShotTracers(Transform parent, Mesh ball)
        {
            _ball = ball;
            _playerShot = new Material(BattleAssets.Get.ball) { color = new Color(1f, 0.85f, 0.3f) };
            _monsterShot = new Material(BattleAssets.Get.ball) { color = new Color(1f, 0.2f, 0.15f) };
            _orbs = new OrbPool(parent, BattleAssets.Get.monsterOrb);
            _trails = new BulletTrails(parent, BattleAssets.Get.gunTrail);
        }

        internal void Visible(bool on)
        {
            _orbs.Visible(on);
            _trails.Visible(on);
        }

        internal int Count => _tracers.Count;

        /// <summary>날고 있는 탄을 모두 지움 (승강기 출발).</summary>
        internal void Clear()
        {
            for (int i = _tracers.Count - 1; i >= 0; i--) Remove(i);
        }

        internal void Dispose()
        {
            UnityEngine.Object.Destroy(_playerShot);
            UnityEngine.Object.Destroy(_monsterShot);
            _orbs.Dispose();
            _trails.Dispose();
        }

        /// <param name="since">발사 스텝 시작부터 지금 재생 시각까지의 서버 시간</param>
        internal void Add(in LanShot shot, Vector3? muzzle, float since, float timeScale)
        {
            var fromMonster = shot.PlayerId == 0;
            for (int i = 0; i < shot.Yaws.Length; i++)
            {
                var direction = BattleMath.Forward(shot.Yaws[i]);
                var wall = muzzle.HasValue ? BattleMath.ClearDistance(shot.Origin, direction, float.PositiveInfinity) : 0f; // 몬스터 탄은 합류 없음
                var (offset, join) = ShotTrail.Start(shot.Origin, direction, muzzle, wall);
                var tracer = _spare.Count > 0 ? _spare.Pop() : new Tracer();
                tracer.Id = shot.FirstId + (uint)i;
                tracer.Position = shot.Origin;
                tracer.Direction = direction;
                tracer.Offset = offset;
                tracer.Join = join;
                tracer.Speed = shot.Speed;
                tracer.Left = shot.Range;
                tracer.Travelled = 0f;
                tracer.FromMonster = fromMonster;
                tracer.Orb = fromMonster ? _orbs.Take(shot.Origin, direction) : null;
                tracer.Trail = fromMonster ? null : _trails.Take();
                _tracers.Add(tracer);
            }
            Advance(_tracers.Count - shot.Yaws.Length, Mathf.Max(0f, since), timeScale);
        }

        /// <summary>서버가 끝낸 탄 (맞음·벽·가드). 그 자리에서 지움.</summary>
        /// <param name="show">튀는 불꽃·탄흔을 보일지 (늦게 온 이벤트면 탄만 지움)</param>
        internal void End(in LanShotEnd end, bool show = true)
        {
            for (int i = 0; i < _tracers.Count; i++)
            {
                var tracer = _tracers[i];
                if (tracer.Id != end.ShotId) continue;
                if (show && end.Guarded) BattleFx.Spark(end.Position, -tracer.Direction);
                // ShotEnd 에 벽 여부가 없어 끝점 앞뒤만 맵 콜라이더 확인: 몬스터 명중(캐릭터 레이어)·허공은 탄흔 없음
                else if (show && !tracer.FromMonster) BattleFx.GunHit(end.Position - tracer.Direction * BattleFx.WallProbe, tracer.Direction, BattleFx.WallProbe * 2f, tracer.Offset);
                Remove(i);
                return;
            }
        }

        /// <param name="seconds">이번 프레임에 흐른 재생 시간 (서버 초)</param>
        internal void Move(float seconds, float timeScale) => Advance(0, seconds, timeScale);

        void Advance(int first, float seconds, float timeScale)
        {
            for (int i = _tracers.Count - 1; i >= first; i--)
            {
                var tracer = _tracers[i];
                var step = tracer.Speed * seconds * (tracer.FromMonster ? timeScale : 1f);
                tracer.Position += tracer.Direction * step;
                tracer.Travelled += step;
                tracer.Left -= step;
                if (tracer.Left <= 0f)
                {
                    Remove(i);
                    continue;
                }
                var at = ShotTrail.At(tracer.Position, tracer.Direction, tracer.Offset, tracer.Travelled, tracer.Join);
                if (tracer.Orb) tracer.Orb.transform.position = at;
                else if (tracer.Trail) _trails.Show(tracer.Trail, tracer.Position, tracer.Direction, tracer.Offset, tracer.Travelled, tracer.Join);
                else Ball(_ball, at, tracer.FromMonster ? 0.3f : 0.12f, tracer.FromMonster ? _monsterShot : _playerShot);
            }
        }

        void Remove(int index)
        {
            var tracer = _tracers[index];
            _orbs.Give(tracer.Orb);
            _trails.Give(tracer.Trail);
            tracer.Orb = null;
            tracer.Trail = null;
            _tracers.RemoveAt(index);
            _spare.Push(tracer);
        }

        internal static void Ball(Mesh mesh, Vector3 at, float size, Material material) =>
            Graphics.DrawMesh(mesh, Matrix4x4.TRS(at, Quaternion.identity, Vector3.one * size), material, 0);
    }

    /// <summary>LanWorld 의 몬스터 모습: 스냅샷대로 만들고 옮기며, 목록에서 빠지면 죽음 연출. 매 프레임 새 컬렉션을 만들지 않습니다.</summary>
    sealed class MonsterViews
    {
        readonly Dictionary<uint, LanMonsterView> _views = new Dictionary<uint, LanMonsterView>();
        readonly Dictionary<uint, LanMonsterState> _before = new Dictionary<uint, LanMonsterState>();
        readonly HashSet<uint> _alive = new HashSet<uint>();
        readonly List<uint> _gone = new List<uint>();
        readonly MonsterBalance _data;
        readonly Transform _parent;
        readonly GWShadowPool _shadows;

        internal MonsterViews(MonsterBalance data, Transform parent, GWShadowPool shadows)
        {
            _data = data;
            _parent = parent;
            _shadows = shadows;
        }

        internal bool TryGet(uint id, out LanMonsterView view) => _views.TryGetValue(id, out view);

        internal void Show(in LanSnapshot from, in LanSnapshot to, float t, float seconds, float timeScale)
        {
            _before.Clear();
            foreach (var state in from.Monsters) _before[state.Id] = state;
            _alive.Clear();
            var held = Held(from.Players, to.Players, t);
            foreach (var state in to.Monsters)
            {
                _alive.Add(state.Id);
                if (!_views.TryGetValue(state.Id, out var view)) _views[state.Id] = view = new LanMonsterView(state, _data, _parent, _shadows);
                var threat = state.Position;
                var nearest = float.PositiveInfinity;
                foreach (var player in to.Players)
                {
                    var distance = (player.Position - state.Position).sqrMagnitude;
                    if (distance >= nearest) continue;
                    nearest = distance;
                    threat = player.Position;
                }
                view.Show(_before.TryGetValue(state.Id, out var previous) ? previous : state, state, t, seconds, timeScale, threat, held);
            }
            _gone.Clear();
            foreach (var id in _views.Keys)
                if (!_alive.Contains(id)) _gone.Add(id);
            foreach (var id in _gone)
            {
                _views[id].Die(Killer(from.Players, to.Players, _views[id].Position));
                _views.Remove(id);
            }
        }

        // 붙잡힌 사람의 가슴 위치. 포획 시도는 팀에 하나뿐이라 한 명만 있음
        static Vector3? Held(LanPlayerState[] before, LanPlayerState[] now, float t)
        {
            for (int i = 0; i < now.Length; i++)
            {
                if (!now[i].Bound) continue;
                var at = now[i].Position;
                for (int j = 0; j < before.Length; j++)
                    if (before[j].Id == now[i].Id) at = Vector3.Lerp(before[j].Position, at, t);
                return at + Vector3.up * (LanPlayer.ShotHeight - LanPlayer.Height * 0.5f);
            }
            return null;
        }

        // 죽인 사람 위치: 이번 스냅샷에 처치 수가 오른 사람(둘이면 가까운 쪽), 없으면 가장 가까운 사람. 누가 죽였는지는 스냅샷에 없음
        internal static Vector3 Killer(LanPlayerState[] before, LanPlayerState[] now, Vector3 at)
        {
            var killer = at;
            var best = float.PositiveInfinity;
            var scored = false;
            for (int i = 0; i < now.Length; i++)
            {
                var kills = now[i].Kills;
                for (int j = 0; j < before.Length; j++)
                    if (before[j].Id == now[i].Id) kills -= before[j].Kills;
                var distance = (now[i].Position - at).sqrMagnitude;
                if (scored && kills == 0 || scored == kills > 0 && distance >= best) continue;
                scored = kills > 0;
                best = distance;
                killer = now[i].Position;
            }
            return killer;
        }
    }
}
