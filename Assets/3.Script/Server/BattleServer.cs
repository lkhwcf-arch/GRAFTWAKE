using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Threading.Tasks;
using Mirror;
using N3.Protocol.V1;
using N3.Shared.Maps;
using N3.Shared.Network;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace N3.Server
{
    /// <summary>
    /// 전투 서버 본체. 한 프로세스가 여러 방을 맡습니다 (현재 운영 기준 10방 이하, 강제 상한 아님).
    /// 전투 정보 받기(메인 서버가 밀어 넣음, 예비로 가져옴) → 입장 확인 → 전원 접속 시 BattleStart → 전원 맵·씬 준비(BattleReady) 시 전투 시작
    /// → 끊기면 바로 이탈 처리(재접속 없음) → 결과 보고. 준비 실패·응답 없음이면 "맵 로드 실패"로 방을 닫습니다 (결과 보고 없음).
    /// 설계: N3_Server/docs/BATTLE_SERVER_DESIGN.md 3.3, 5장
    /// </summary>
    public sealed class BattleServer : MonoBehaviour
    {
        public static BattleServer Instance { get; private set; }

        ServerSettings _settings;
        MainServerApi _api;
        /// <summary>입장권 확인 (메인 서버 공개키)</summary>
        public BattleTicketVerifier Tickets { get; private set; }
        readonly Dictionary<string, BattleRoom> _rooms = new();
        readonly Dictionary<string, BattlePresenceSchedule> _presence = new();
        bool _presenceApiWarningLogged;
        // 같은 방에 동시에 들어온 플레이어가 전투 준비 정보를 한 번만 조회하도록 진행 중인 조회를 공유합니다.
        readonly Dictionary<string, Task<(SetupStatus Status, BattleSetup Setup)>> _pendingSetups = new();
        readonly Dictionary<int, (BattleRoom Room, string PlayerId)> _byConnection = new();
        SetupReceiver _receiver;
        // 다른 스레드(내부 HTTP)에서 온 작업을 Unity 메인 스레드에서 실행합니다 (Update에서 처리)
        readonly ConcurrentQueue<Action> _mainThread = new();

        // 판정은 BattleNetwork.SimulationHz 고정 스텝(ServerBattle), 스냅샷은 초당 20회
        const float SnapshotInterval = 0.05f;
        // 입력 메시지 상한. 클라이언트는 초당 30회 + 버튼을 누른 순간 보내므로 넉넉히 두 배. 넘는 입력은 버립니다 (누름은 횟수라 다음 입력에 실려 옴).
        internal const int InputMaxBytes = 64;
        const int InputsPerSecond = 60;
        // 성공·실패 화면을 보여 줄 시간. 이 동안 스냅샷을 더 보낸 뒤 BattleEnd·결과 보고
        const float ResultHoldSeconds = 3f;
        // 스냅샷 바이트 배열을 Mirror 메시지에 넣을 때 붙는 길이 머리 (넉넉히)
        const int PacketOverheadBytes = 8;
        // 맵·씬 준비 응답(BattleReady) 상한과 제한 시간. 클라이언트는 실패 시 5초 동안 다시 시도하므로 씬 로드 시간을 더해 넉넉히 둡니다.
        const int ReadyMaxBytes = 1024;
        const float ReadyTimeoutSeconds = 30f;
        const int ReadyReasonMaxLength = 200;
        // 승강기 연출이 끝난 뒤 새 씬을 알림. 클라이언트는 스냅샷 지연(약 0.1초)만큼 늦게 출발함 (LanHost 와 같은 여유)
        const float RideHoldSeconds = StageTwoLayout.RideSeconds + 0.3f;
        // 방을 만든 뒤 참가자 전원이 접속하기까지의 제한 시간. 넘기면 방을 무산 처리합니다.
        // 이 제한이 없으면 한 명이 들어오지 않을 때 남은 사람이 메인 서버 BATTLE_TIMEOUT_MS(1시간)까지 기다립니다
        // (전투 서버가 prepared 생존 신호를 계속 보내 메인 서버도 방을 정리하지 않음).
        const float JoinTimeoutSeconds = 60f;
        // BattleEnd를 보낸 뒤 연결을 끊기까지 (메시지가 전송될 시간)
        const int EndCloseDelayMs = 1000;
        readonly Dictionary<int, (float WindowStart, int Count)> _inputRate = new();
        float _snapshotTimer;
        // 서버 빌드의 씬 목록은 Content/n3.v1.BuildScenes/server.json
        readonly StageLoader _stages = new(StartStage, scene => SceneManager.UnloadSceneAsync(scene));

        void Awake() => SceneManager.sceneLoaded += OnSceneLoaded;

        void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            ServerStage.StopPreviews(scene); // Start 전에 멈춰야 바닥이 움직이지 않음
            _stages.Loaded(scene);
        }

        public static void Run(ServerSettings settings)
        {
            var manager = BattleNetwork.CreateManager<ServerNetworkManager, ServerBattleAuthenticator>(settings.Port);
            var server = manager.gameObject.AddComponent<BattleServer>();
            server._settings = settings;
            server._api = new MainServerApi(settings);
            server.Tickets = new BattleTicketVerifier(settings.TicketPublicKeys);
            server._receiver = SetupReceiver.Start(settings, server);
            Instance = server;
            manager.StartServer();
            NetworkServer.RegisterHandler<PlayerInputPacket>((connection, packet) => server.OnInput(connection, packet.Data));
            NetworkServer.RegisterHandler<BattleReadyPacket>((connection, packet) => server.OnReady(connection, packet.Data));
            Debug.Log($"[BattleServer] 시작: {settings}");
        }

        void OnDestroy()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            foreach (var schedule in _presence.Values) schedule.Stop();
            _presence.Clear();
            _receiver?.Dispose();
            _api?.Dispose();
            if (Instance == this) Instance = null;
        }

        /// <summary>다른 스레드에서 호출: 작업을 메인 스레드에서 실행하고 결과를 돌려받습니다.</summary>
        public Task<T> RunOnMainThread<T>(Func<T> work)
        {
            var done = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
            _mainThread.Enqueue(() =>
            {
                try { done.SetResult(work()); }
                catch (Exception e) { done.SetException(e); }
            });
            return done.Task;
        }

        public readonly struct SetupResult
        {
            public readonly int Status;
            public readonly string Message;
            public readonly BattleSetupAck Ack;

            SetupResult(int status, string message, BattleSetupAck ack) { Status = status; Message = message; Ack = ack; }

            public static SetupResult Ok(BattleSetup setup)
            {
                var ack = new BattleSetupAck { RoomId = setup.RoomId, MapSha256 = BattleSetupCheck.Sha256(setup.MapData) };
                ack.StageMapSha256.AddRange(setup.Stage.Maps.Select(m => BattleSetupCheck.Sha256(m.MapData)));
                return new SetupResult(200, null, ack);
            }
            public static SetupResult Fail(int status, string message) => new(status, message, null);
        }

        /// <summary>
        /// 메인 서버가 밀어 넣은 전투 정보 (메인 스레드). 확인을 마치면 방을 만들고 ack를 돌려줍니다.
        /// - 같은 방을 같은 내용으로 다시 받음(응답 유실 후 재전송): 그대로 200
        /// - 같은 방을 다른 내용으로 받음: 아직 아무도 안 들어왔으면 새 내용으로 바꿈(방장이 실패 뒤 다시 시작), 아니면 409
        /// </summary>
        public SetupResult AcceptSetup(BattleSetup setup)
        {
            if (this == null) return SetupResult.Fail(503, "server is shutting down");
            if (!BattleSetupCheck.TryVerify(setup, null, out var map, out var error))
            {
                Debug.LogError($"[BattleServer] 전투 정보 거절 (400): 방 {setup.RoomId} #{setup.RoomNo}, {error}");
                return SetupResult.Fail(400, error);
            }
            if (_rooms.TryGetValue(setup.RoomId, out var existing))
            {
                if (BattleSetupCheck.SameContent(existing.Setup, setup))
                {
                    Debug.Log($"[BattleServer] 전투 정보 재전송 (같은 내용): 방 {setup.RoomId} #{setup.RoomNo}");
                    return SetupResult.Ok(setup);
                }
                if (!existing.NobodyJoined)
                {
                    Debug.LogError($"[BattleServer] 전투 정보 거절 (409): 방 {setup.RoomId}가 다른 내용으로 이미 진행 중입니다.");
                    return SetupResult.Fail(409, "room already in progress with different setup");
                }
                Debug.Log($"[BattleServer] 전투 정보 교체: 방 {setup.RoomId} (아무도 입장하지 않음, 메인 서버가 다시 시작함)");
                CloseRoom(existing);
            }
            CreateRoom(setup, map, "밀어 넣기");
            return SetupResult.Ok(setup);
        }

        /// <summary>입장 처리 (입장권 확인 뒤). 수락하면 연결을 방에 등록합니다.</summary>
        public async Task<JoinBattleResult> JoinAsync(NetworkConnectionToClient connection, string roomId, string playerId)
        {
            if (!_rooms.TryGetValue(roomId, out var room))
            {
                // 예비 경로: 밀어 넣기를 받지 못한 방 (전투 서버 재시작, 메인 서버에 BATTLE_SERVER_URL 이 없음)
                Debug.LogWarning($"[BattleServer] 방 {roomId}의 전투 정보가 없어 메인 서버에서 가져옵니다.");
                if (!_pendingSetups.TryGetValue(roomId, out var pending))
                {
                    pending = FetchVerifiedSetupAsync(roomId);
                    _pendingSetups[roomId] = pending;
                }
                var (status, setup) = await pending;
                _pendingSetups.Remove(roomId);
                if (status == SetupStatus.NotFound) return JoinBattleResult.RoomNotFound;
                if (status == SetupStatus.Failed) return JoinBattleResult.ServerError;
                // 기다리는 동안 밀어 넣기나 같은 방의 다른 입장이 먼저 방을 만들었을 수 있습니다.
                if (!_rooms.TryGetValue(roomId, out room))
                {
                    BattleSetupCheck.TryVerify(setup, roomId, out var map, out _);
                    room = CreateRoom(setup, map, "가져오기");
                }
            }
            if (!NetworkServer.connections.ContainsKey(connection.connectionId)) return JoinBattleResult.ServerError;

            if (room.State == BattleRoomState.Finished) return JoinBattleResult.BattleFinished;
            if (!room.Players.TryGetValue(playerId, out var slot)) return JoinBattleResult.NotAParticipant;
            if (slot.Left) return JoinBattleResult.Left;
            if (slot.Connected) return JoinBattleResult.AlreadyConnected;

            slot.Connection = connection;
            _byConnection[connection.connectionId] = (room, slot.PlayerId);
            return JoinBattleResult.Accepted;
        }

        /// <summary>메인 서버에서 가져와 확인합니다. 확인에 실패하면(전달 중 손상 등) 한 번 더 가져오고, 그래도 틀리면 Failed.</summary>
        async Task<(SetupStatus Status, BattleSetup Setup)> FetchVerifiedSetupAsync(string roomId)
        {
            for (var attempt = 1; ; attempt++)
            {
                var (status, setup) = await _api.FetchSetupAsync(roomId);
                if (status != SetupStatus.Ok) return (status, null);
                if (BattleSetupCheck.TryVerify(setup, roomId, out _, out var error)) return (status, setup);
                Debug.LogError($"[BattleServer] 가져온 전투 정보 확인 실패 ({attempt}/2): 방 {roomId}, {error}");
                if (attempt >= 2) return (SetupStatus.Failed, null);
            }
        }

        /// <summary>
        /// 입장 수락 응답을 보낸 뒤 호출합니다. 전원이 모이면 BattleStart를 보내고 맵·씬 준비(BattleReady)를 기다립니다.
        /// </summary>
        public void OnJoined(NetworkConnectionToClient connection)
        {
            if (!_byConnection.TryGetValue(connection.connectionId, out var entry)) return;
            var room = entry.Room;
            if (room.State == BattleRoomState.WaitingPlayers && room.AllConnected)
            {
                room.State = BattleRoomState.Loading;
                room.LoadingSince = Time.realtimeSinceStartup;
                var packet = new BattleStartPacket { Data = BattleNetwork.Pack(room.CreateBattleStart()) };
                foreach (var each in room.Connections) each.Send(packet);
                Debug.Log($"[BattleServer] 전투 준비: 방 {room.RoomId}, 참가자 {string.Join(", ", room.Players.Keys)}. 맵·씬 준비 응답을 기다립니다 (최대 {ReadyTimeoutSeconds}초).");
            }
        }

        /// <summary>
        /// 맵·씬 준비 결과 (클라이언트 → 서버). 준비 중인 방에서 모두 ok면 전투를 시작하고, 하나라도 실패면 방을 닫습니다.
        /// 전투 중에 온 ok는 무시, 실패는 같은 방식으로 방을 닫습니다.
        /// </summary>
        void OnReady(NetworkConnectionToClient connection, byte[] data)
        {
            if (!_byConnection.TryGetValue(connection.connectionId, out var entry)) return;
            var room = entry.Room;
            if (room.State != BattleRoomState.Loading && room.State != BattleRoomState.InBattle) return;
            if (data == null || data.Length > ReadyMaxBytes) return;
            BattleReady ready;
            try { ready = BattleReady.Parser.ParseFrom(data); }
            catch (Google.Protobuf.InvalidProtocolBufferException) { return; }

            var slot = room.Players[entry.PlayerId];
            if (!ready.Ok)
            {
                var reason = ready.Reason.Length > ReadyReasonMaxLength ? ready.Reason.Substring(0, ReadyReasonMaxLength) : ready.Reason;
                FailLoading(room, $"{slot.PlayerId}: {(string.IsNullOrWhiteSpace(reason) ? "사유 없음" : reason)}");
                return;
            }
            slot.Ready = true;
            if (room.State == BattleRoomState.InBattle) return;
            Debug.Log($"[BattleServer] 맵·씬 준비 완료: 방 {room.RoomId}, {slot.PlayerId}");
            if (!room.AllReady) return;
            room.State = BattleRoomState.InBattle;
            Debug.Log($"[BattleServer] 전투 시작: 방 {room.RoomId}, 참가자 {string.Join(", ", room.Players.Keys)} " +
                      $"(모두 준비, {Time.realtimeSinceStartup - room.LoadingSince:0.0}초)");
        }

        /// <summary>
        /// 맵 로드 실패: 로그를 남기고 모두에게 BattleEnd(사유)를 보낸 뒤 메인 서버에 무산을 알리고 방을 닫습니다.
        /// 협동 게임이라 전적은 남기지 않습니다. BattleEnd를 받은 클라이언트는 로비로 돌아갑니다.
        /// </summary>
        void FailLoading(BattleRoom room, string reason)
        {
            if (room.State == BattleRoomState.Finished) return;
            var stage = room.State == BattleRoomState.InBattle ? "전투 중" : "전투 시작 전";
            room.State = BattleRoomState.Finished;
            Debug.LogWarning($"[BattleServer] 맵 로드 실패: 방 {room.RoomId} #{room.RoomNo}, 맵 {room.Map.MapId}, {stage}, 사유 {reason}. " +
                             "메인 서버에 무산을 알리고 방을 닫습니다 (전적 없음, 협동 게임).");
            var packet = new BattleEndPacket { Data = BattleNetwork.Pack(new BattleEnd { Reason = "맵 로드 실패: " + reason }) };
            foreach (var each in room.Connections) each.Send(packet);
            AbortRoom(room, BattleAbortReason.LoadFailed, reason, EndCloseDelayMs); // 최소 1초: BattleEnd가 전송될 시간
        }

        /// <summary>
        /// 결과 없이 끝난 전투: 메인 서버에 무산을 알려 메인 서버의 방도 지우게 한 뒤 방을 닫습니다.
        /// 결과 보고와 같이 메인 서버가 응답하면 바로, 응답이 없으면 1초씩 3회 시도한 뒤 닫습니다. 최소 minDelayMs는 기다립니다.
        /// </summary>
        async void AbortRoom(BattleRoom room, BattleAbortReason reason, string detail, int minDelayMs)
        {
            room.State = BattleRoomState.Finished;
            var report = _api.ReportAbortAsync(room.RoomId, reason, detail);
            if (minDelayMs > 0) await Task.Delay(minDelayMs); // 메인 스레드에서 이어짐
            var reported = await report;
            Debug.Log($"[BattleServer] 전투 무산 보고 {(reported ? "완료" : "실패(메인 서버 방은 1시간 뒤 정리)")}: 방 {room.RoomId}, {reason}");
            if (this != null && _rooms.TryGetValue(room.RoomId, out var current) && ReferenceEquals(current, room)) CloseRoom(room);
        }

        /// <summary>메인 서버가 정리한 방은 무산 보고 없이 클라이언트에 종료만 알립니다.</summary>
        async void CloseExpiredRoom(BattleRoom room, string reason)
        {
            if (room.State == BattleRoomState.Finished) return;
            var stage = room.State == BattleRoomState.InBattle ? "전투 중" : "전투 시작 전";
            room.State = BattleRoomState.Finished;
            if (_presence.TryGetValue(room.RoomId, out var schedule)) schedule.Stop();
            Debug.LogWarning($"[BattleServer] 메인 서버에서 방이 정리되어 전투를 닫습니다: 방 {room.RoomId} #{room.RoomNo}, 단계 {stage}, 사유 {reason}");
            var packet = new BattleEndPacket { Data = BattleNetwork.Pack(new BattleEnd { Reason = "서버 연결이 끊겨 전투가 종료되었습니다" }) };
            foreach (var each in room.Connections) each.Send(packet);
            await Task.Delay(EndCloseDelayMs);
            if (this != null && _rooms.TryGetValue(room.RoomId, out var current) && ReferenceEquals(current, room)) CloseRoom(room);
        }

        public void OnDisconnected(NetworkConnectionToClient connection)
        {
            _inputRate.Remove(connection.connectionId);
            if (!_byConnection.Remove(connection.connectionId, out var entry)) return;
            var room = entry.Room;
            var slot = room.Players[entry.PlayerId];
            slot.Connection = null;
            // 판정이 끝난 방은 결과 보고(UpdateResult)가 닫음: 마지막 장면을 보다 끊겨도 승자에서 빼거나 무산으로 바꾸지 않음
            // (씬 전환 중에는 전투가 이어지므로 바로 이탈 처리)
            if (room.State == BattleRoomState.Finished || (room.Battle?.Finished == true && room.StageChange == null && !room.ReachedNextStage)) return;
            MarkLeft(room, slot, "연결 끊김");
        }

        /// <summary>
        /// 입력: 전투 중인 방의 자기 플레이어(연결로 확인한 참가자)에만 반영합니다. 잘못된 값은 무시합니다.
        /// 값 검사를 통과한 입력만 seq 순서 확인(PlayerSlot.TryAcceptInputSeq)에 넘깁니다. 잘못된 입력의 높은 seq가 이후 정상 입력을 막지 않게 하기 위함입니다.
        /// 이동 길이 제한·무기 칸 확인·공격 간격·탄·스태미나 등 실행 가능 여부는 판정(ServerPlayer)이 정합니다.
        /// </summary>
        void OnInput(NetworkConnectionToClient connection, byte[] data)
        {
            if (!_byConnection.TryGetValue(connection.connectionId, out var entry)) return;
            if (entry.Room.State != BattleRoomState.InBattle) return;
            if (data == null || data.Length > InputMaxBytes || !AllowInput(connection.connectionId)) return;
            PlayerInput input;
            try { input = PlayerInput.Parser.ParseFrom(data); }
            catch (Google.Protobuf.InvalidProtocolBufferException) { return; }
            // NaN·무한대는 버립니다 (무한대는 ClampMagnitude 뒤 NaN이 되어 위치가 깨짐)
            if (!float.IsFinite(input.MoveX) || !float.IsFinite(input.MoveZ) || !float.IsFinite(input.AimYaw)) return;
            var slot = entry.Room.Players[entry.PlayerId];
            if (!slot.TryAcceptInputSeq(input.HasSeq, input.Seq)) return; // 늦게 온 것·중복·순서 모드 뒤 seq 없음
            entry.Room.Battle?.Find(slot.PlayerId)?.Receive(input);
        }

        /// <summary>연결별 1초 창에 InputsPerSecond 개까지 허용합니다.</summary>
        bool AllowInput(int connectionId)
        {
            var now = Time.realtimeSinceStartup;
            var (start, count) = _inputRate.TryGetValue(connectionId, out var rate) ? rate : (now, 0);
            if (now - start >= 1f) (start, count) = (now, 0);
            _inputRate[connectionId] = (start, count + 1);
            return count < InputsPerSecond;
        }

        void Update()
        {
            while (_mainThread.TryDequeue(out var work)) work();

            var now = Time.realtimeSinceStartup;
            _stages.Update(now);
            var snapshotDue = (_snapshotTimer += Time.deltaTime) >= SnapshotInterval;
            if (snapshotDue) _snapshotTimer = 0f;
            foreach (var room in _rooms.Values.ToList()) // 결과 보고·실패 처리가 방을 닫을 수 있음
            {
                if (room.State != BattleRoomState.InBattle) continue;
                if (room.Battle == null && !TryBegin(room)) continue;
                if (room.StageChange != null)
                {
                    UpdateStageChange(room, now, snapshotDue);
                    continue;
                }
                room.Advance(Time.deltaTime); // 고정 스텝, 스냅샷 전송 주기와 별개
                while (room.Battle.TryTakeEvents(out var events))
                {
                    var eventPacket = new BattleEventsPacket { Data = BattleNetwork.Pack(events) };
                    foreach (var each in room.Connections) each.Send(eventPacket);
                }
                if (room.ReachedNextStage) StartStageChange(room, now);
                else if (room.Battle.Finished && UpdateResult(room, now)) continue;
                if (snapshotDue) SendSnapshot(room);
            }

            foreach (var room in _rooms.Values.ToList())
            {
                if (room.State == BattleRoomState.Finished) continue;
                UpdatePresence(room, now);
                if (room.State == BattleRoomState.Loading && now - room.LoadingSince >= ReadyTimeoutSeconds)
                {
                    var waiting = room.Players.Values.Where(slot => !slot.Ready).Select(slot => slot.PlayerId);
                    FailLoading(room, $"준비 응답 없음 ({ReadyTimeoutSeconds}초): {string.Join(", ", waiting)}");
                    continue;
                }
                if (room.State == BattleRoomState.WaitingPlayers && now - room.CreatedAt >= JoinTimeoutSeconds)
                {
                    var missing = room.Players.Values.Where(slot => !slot.Connected).Select(slot => slot.PlayerId);
                    CancelWaiting(room, $"참가자 입장 시간 초과 ({JoinTimeoutSeconds}초): {string.Join(", ", missing)}");
                }
            }
        }

        static void SendSnapshot(BattleRoom room)
        {
            var data = BattleNetwork.Pack(room.CreateSnapshot());
            // 몬스터가 많아 비신뢰 패킷 하나를 넘으면 신뢰 채널 (Mirror는 비신뢰 메시지를 쪼개지 않음)
            var channel = data.Length + PacketOverheadBytes > NetworkMessages.MaxContentSize(Channels.Unreliable) ? Channels.Reliable : Channels.Unreliable;
            var packet = new BattleSnapshotPacket { Data = data };
            foreach (var each in room.Connections) each.Send(packet, channel);
        }

        /// <summary>1-2 를 끝내고 모두 승강기에 탐: 메인 서버에 다음 스테이지 맵을 요청합니다. 클라이언트는 같은 때 스냅샷(방 2, Complete)을 보고 승강기 연출을 시작합니다.</summary>
        void StartStageChange(BattleRoom room, float now)
        {
            var next = room.Stage.NextStageId;
            Debug.Log($"[BattleServer] 씬 전환 시작: 방 {room.RoomId}, {room.Stage.StageId} → {next}, 메인 서버에서 맵을 받습니다.");
            foreach (var slot in room.Players.Values) slot.Ready = false;
            room.StageChange = new StageChange { Since = now, Fetch = _api.FetchStageAsync(room.RoomId, next) };
        }

        /// <summary>
        /// 씬 전환 진행 (매 프레임): 맵 받기 → 서버가 새 씬 불러오기 → 승강기 연출이 끝나면 새 BattleStart → 모두 준비(BattleReady)되고 서버 씬도 열리면 이어서 판정.
        /// 하나라도 실패하면 전투 시작 때와 같이 맵 로드 실패로 방을 닫습니다.
        /// </summary>
        internal void UpdateStageChange(BattleRoom room, float now, bool snapshotDue)
        {
            var change = room.StageChange;
            if (!change.Loading && change.Fetch.IsCompleted)
            {
                if (change.Fetch.Status != TaskStatus.RanToCompletion || change.Fetch.Result.Status != SetupStatus.Ok)
                {
                    FailLoading(room, "다음 스테이지 맵을 받지 못함: " + room.Stage.NextStageId);
                    return;
                }
                room.Stage = change.Fetch.Result.Stage;
                change.Loading = true;
                change.OldScene = room.Scene; // 승강기를 타는 동안은 이전 씬의 자리를 계속 보냄
                room.Scene = default;
                var path = BattleScene.For(MapDefinition.Parser.ParseFrom(room.Stage.Maps[0].MapData));
                _stages.Request(room, path);
                Debug.Log($"[BattleServer] 다음 스테이지 맵 받음: 방 {room.RoomId}, {room.Stage.StageId} [{string.Join(", ", room.Stage.Maps.Select(m => m.MapId))}], 다음 {(room.Stage.NextStageId.Length > 0 ? room.Stage.NextStageId : "없음")}, 씬 {path}");
            }
            if (change.SentAt == null)
            {
                if (snapshotDue) SendSnapshot(room);
                if (!change.Loading || now - change.Since < RideHoldSeconds) return;
                change.SentAt = now;
                var packet = new BattleStartPacket { Data = BattleNetwork.Pack(room.CreateStageStart()) };
                foreach (var each in room.Connections) each.Send(packet);
                return;
            }
            if (room.StageFailed)
            {
                FailLoading(room, "서버가 다음 스테이지 씬을 불러오지 못함: " + room.Stage.StageId);
                return;
            }
            var waiting = room.Players.Values.Where(slot => slot.Connected && !slot.Ready).Select(slot => slot.PlayerId).ToList();
            if (waiting.Count > 0)
            {
                if (now - change.SentAt.Value >= ReadyTimeoutSeconds) FailLoading(room, $"다음 스테이지 준비 응답 없음 ({ReadyTimeoutSeconds}초): {string.Join(", ", waiting)}");
                return;
            }
            if (!room.Scene.IsValid() || !room.Scene.isLoaded) return; // 제한 시간은 StageLoader 가 셈
            try
            {
                room.EnterStageTwo();
            }
            catch (Exception e)
            {
                Debug.LogException(e);
                FailLoading(room, "서버 다음 스테이지 준비 실패: " + e.Message);
                return;
            }
            _stages.Discard(change.OldScene);
            room.StageChange = null;
            Debug.Log($"[BattleServer] 씬 전환 완료: 방 {room.RoomId}, {room.Stage.StageId}, 씬 {room.Scene.path} ({now - change.Since:0.0}초)");
        }

        /// <summary>
        /// 모두 준비된 방의 판정을 만듭니다. 방 씬을 아직 불러오는 중이면 false(다음 프레임에 다시), 씬이 없거나 필요한 물체가 없으면 맵 로드 실패로 방을 닫습니다.
        /// </summary>
        bool TryBegin(BattleRoom room)
        {
            if (room.StageFailed)
            {
                FailLoading(room, "서버가 전투 씬을 불러오지 못함: " + BattleScene.For(room.Map));
                return false;
            }
            if (!room.Scene.IsValid() || !room.Scene.isLoaded) return false; // 아직 불러오는 중 (StageLoader)
            try
            {
                room.Begin();
            }
            catch (Exception e)
            {
                Debug.LogException(e);
                FailLoading(room, "서버 전투 씬 준비 실패: " + e.Message);
                return false;
            }
            Debug.Log($"[BattleServer] 판정 시작: 방 {room.RoomId}, 씬 {room.Scene.path}");
            return true;
        }

        /// <summary>
        /// 판정이 끝난 방: ResultHoldSeconds 동안 결과 스냅샷을 더 보낸 뒤 결과를 보고하고 닫습니다. 닫기 시작했으면 true.
        /// Update가 매 프레임 room.Battle.Finished인 방에 부릅니다. 판정(성공 Complete / 실패 Failed)은 ServerBattle이 서버에서만 내립니다.
        /// 클라이언트가 결과를 알리게 하면 조작할 수 있어서입니다.
        /// true를 돌려주면 Update는 이 방의 스냅샷 전송을 건너뜁니다 (닫히는 중인 방에 더 보내지 않음).
        /// </summary>
        bool UpdateResult(BattleRoom room, float now)
        {
            // 판정이 난 첫 프레임에만 시각을 기록합니다. 판정 로그는 한 번만 남고, 3초는 처음 판정된 때부터 셉니다
            if (room.FinishedAt == null)
            {
                room.FinishedAt = now;
                Debug.Log($"[BattleServer] 판정 끝: 방 {room.RoomId}, {room.Battle.Phase} {room.Battle.FailReason}, {room.Battle.Now:0.0}초, 팀 처치 {room.Battle.TeamKills}");
            }
            // 바로 닫으면 마지막 장면(쓰러짐·마지막 처치)이 클라이언트에 닿기 전에 결과 화면으로 넘어가므로, 3초 동안 스냅샷·이벤트를 계속 보냅니다
            if (now - room.FinishedAt.Value < ResultHoldSeconds) return false;
            // 협동 게임: 성공이면 남아 있는 참가자 모두 승자, 실패면 승자 없음.
            // 중간에 이탈(Left)한 사람은 클리어 보상을 받지 않도록 뺍니다.
            // 실패도 무산(ReportAbortAsync) 대신 빈 승자로 결과를 보고합니다 (internal.proto: winner_ids가 비면 무승부).
            // 무산은 맵 로드 실패·전원 이탈처럼 전투가 성립하지 않은 경우에만 씁니다.
            var winners = room.Battle.Phase == BattlePhase.Complete
                ? room.Players.Values.Where(slot => !slot.Left).Select(slot => slot.PlayerId).ToList()
                : new List<string>();
            // 기다리지 않습니다: 메인 서버 응답(최대 약 3초)을 Update에서 기다리면 다른 방 계산이 멈춥니다.
            // 두 번 불리는 것은 FinishAsync 첫 줄의 State 확인과, InBattle이 아닌 방을 건너뛰는 Update가 막습니다
            _ = FinishAsync(room, winners);
            return true;
        }

        async void UpdatePresence(BattleRoom room, float now)
        {
            if (!_presence.TryGetValue(room.RoomId, out var schedule)) return;
            var phase = room.State == BattleRoomState.InBattle ? BattlePresencePhase.Running : BattlePresencePhase.Prepared;
            if (!schedule.TryBegin(now, phase)) return;
            HttpStatusCode code = 0;
            var error = ErrorCode.Unspecified;
            try
            {
                (code, error) = await _api.ReportPresenceAsync(room.RoomId, phase);
            }
            catch (Exception e)
            {
                Debug.LogException(e);
            }
            finally
            {
                schedule.Complete(this == null ? now : Time.realtimeSinceStartup);
            }
            if (this == null || !_rooms.TryGetValue(room.RoomId, out var current) || !ReferenceEquals(current, room)
                || room.State == BattleRoomState.Finished) return;
            if (code == HttpStatusCode.NotFound)
            {
                if (error == ErrorCode.BattleNotFound)
                    CloseExpiredRoom(room, "메인 서버에서 방이 만료되거나 종료됨");
                else
                {
                    schedule.Stop();
                    if (!_presenceApiWarningLogged)
                    {
                        _presenceApiWarningLogged = true;
                        Debug.LogWarning("[BattleServer] 메인 서버에 생존 신호 API가 없습니다 (버전 불일치). 생존 신호를 보내지 않고 전투는 계속합니다.");
                    }
                }
                return;
            }
            if (code != HttpStatusCode.NoContent)
                Debug.LogWarning($"[BattleServer] 상태 보고 재시도 예정: 방 {room.RoomId}, {phase}, HTTP {(int)code}");
        }

        // 이탈은 기록만 합니다. 모두 이탈하면 "전투 미완료"로 남기고 메인 서버에 무산을 알린 뒤 방을 닫습니다.
        // 협동 게임이라 승패·무승부 전적을 쌓지 않습니다. 각 플레이어의 이탈 사유는 위 "이탈 처리" 로그에 있습니다.
        void MarkLeft(BattleRoom room, BattleRoom.PlayerSlot slot, string reason)
        {
            slot.Left = true;
            room.Battle?.RemovePlayer(slot.PlayerId); // 남은 사람은 계속
            Debug.Log($"[BattleServer] 이탈 처리: 방 {room.RoomId}, {slot.PlayerId} ({reason})");
            // 같은 프레임에 앞사람 이탈로 이미 닫기 시작한 방(CancelWaiting)이면 무산 보고를 두 번 보내지 않습니다
            if (room.State == BattleRoomState.Finished) return;
            if (room.AllLeft)
            {
                var stage = room.State == BattleRoomState.InBattle ? "전투 중" : "전투 시작 전";
                Debug.LogWarning($"[BattleServer] 전투 미완료(전원 이탈): 방 {room.RoomId} #{room.RoomNo}, 맵 {room.Map.MapId}, {stage}, " +
                                 $"참가자 {string.Join(", ", room.Players.Keys)}. 메인 서버에 무산을 알리고 방을 닫습니다 (협동 게임, 전적 없음).");
                AbortRoom(room, BattleAbortReason.AllLeft, $"{stage}, 참가자 {string.Join(", ", room.Players.Keys)}", 0);
            }
            else if (room.Battle == null) // 전투 시작 전 (입장·준비·서버 씬 불러오는 중)
            {
                // 이탈한 사람은 다시 들어올 수 없으므로(JoinBattleResult.Left) 이 방은 전원이 모일 수 없습니다. 기다리지 않고 닫습니다.
                CancelWaiting(room, $"{slot.PlayerId} 이탈 ({reason})");
            }
        }

        /// <summary>
        /// 전투 시작 전(WaitingPlayers·Loading)에 전원이 모일 수 없게 된 방: 접속해 있는 사람에게 BattleEnd(사유)를 보내고
        /// 메인 서버에 무산을 알린 뒤 닫습니다. 사유가 있는 BattleEnd를 받은 클라이언트는 로비로 돌아갑니다.
        /// 무산 사유는 internal.proto에 "입장 안 함"이 따로 없어 AllLeft(전투 미성립)로 보내고, 자세한 이유는 detail에 남깁니다.
        /// </summary>
        void CancelWaiting(BattleRoom room, string reason)
        {
            if (room.State == BattleRoomState.Finished) return;
            room.State = BattleRoomState.Finished;
            Debug.LogWarning($"[BattleServer] 전투 취소(전원 미입장): 방 {room.RoomId} #{room.RoomNo}, 맵 {room.Map.MapId}, 사유 {reason}. " +
                             "메인 서버에 무산을 알리고 방을 닫습니다 (전적 없음, 협동 게임).");
            var packet = new BattleEndPacket { Data = BattleNetwork.Pack(new BattleEnd { Reason = "함께할 플레이어가 입장하지 않아 전투가 취소되었습니다" }) };
            foreach (var each in room.Connections) each.Send(packet);
            AbortRoom(room, BattleAbortReason.AllLeft, "전투 시작 전 " + reason, EndCloseDelayMs); // 최소 1초: BattleEnd가 전송될 시간
        }

        /// <summary>
        /// 전투 종료: 클라이언트에 알리고 메인 서버에 결과를 보고합니다. 메인 서버가 응답하면 방을 해제하고,
        /// 응답이 없으면 1초씩 3회(약 3초) 시도한 뒤 실패로 기록하고 해제합니다.
        /// 호출하는 곳: UpdateResult (판정 끝 + ResultHoldSeconds 뒤). 보내는 API: MainServerApi.ReportResultAsync → POST internal/battles/result
        /// </summary>
        public async Task FinishAsync(BattleRoom room, IReadOnlyList<string> winnerIds)
        {
            // 같은 방을 두 번 끝내지 않습니다 (결과 보고 중복 방지). 무산·만료 경로도 같은 State를 쓰므로 그쪽과도 겹치지 않습니다
            if (room.State == BattleRoomState.Finished) return;
            room.State = BattleRoomState.Finished;
            // 결과 화면은 클라이언트가 BattleEnd(승자 목록)를 받아 띄웁니다. 메인 서버 보고보다 먼저 보내 결과 화면이 늦지 않게 합니다
            var end = new BattleEnd();
            end.WinnerIds.AddRange(winnerIds);
            var packet = new BattleEndPacket { Data = BattleNetwork.Pack(end) };
            foreach (var connection in room.Connections) connection.Send(packet);

            // 보고와 1초 대기를 동시에 시작합니다. 메인 서버가 몇 ms 만에 답하면 BattleEnd가 클라이언트에 닿기 전에 연결이 끊겨
            // 결과 화면이 안 뜨던 문제가 있어서, 보고가 빨리 끝나도 최소 EndCloseDelayMs는 연결을 유지합니다
            var report = _api.ReportResultAsync(room.RoomId, winnerIds);
            await Task.Delay(EndCloseDelayMs); // 보고가 몇 ms 만에 끝나도 BattleEnd가 전송된 뒤에 끊음
            var reported = await report;
            Debug.Log($"[BattleServer] 전투 종료: 방 {room.RoomId}, 승자 {string.Join(", ", winnerIds)}, 결과 보고 {(reported ? "완료" : "실패(방은 해제, 메인 서버 방은 1시간 뒤 정리)")}");
            // await 동안 서버가 꺼졌거나(this == null) 같은 방 아이디로 새 방이 만들어졌을 수 있어, 이 방이 그대로일 때만 닫습니다 (AbortRoom과 같은 방식)
            if (this != null && _rooms.TryGetValue(room.RoomId, out var current) && ReferenceEquals(current, room)) CloseRoom(room);
        }

        BattleRoom CreateRoom(BattleSetup setup, MapDefinition map, string source)
        {
            // 방마다 전투 씬 사본을 물리 분리(LocalPhysicsMode)로 따로 불러와 그 콜라이더로 판정합니다. 다 불러오면 TryBegin이 판정을 만듭니다
            var room = new BattleRoom(setup, map) { CreatedAt = Time.realtimeSinceStartup };
            _stages.Request(room, BattleScene.For(map));
            _rooms[room.RoomId] = room;
            _presence[room.RoomId] = new BattlePresenceSchedule();
            Debug.Log($"[BattleServer] 방 생성({source}): {room.RoomId} #{setup.RoomNo}, 참가자 {string.Join(", ", setup.PlayerIds)}, " +
                      $"시드 {setup.Seed}, 맵 {map.MapId} ({setup.MapData.Length}바이트, sha256 {Hex(setup.MapSha256, 8)}…), " +
                      $"스테이지 {setup.Stage.StageId} [{string.Join(", ", setup.Stage.Maps.Select(m => m.MapId))}], " +
                      $"플레이어 {setup.PlayerInfo?.SourceRevision ?? "없음"}, 몬스터 {setup.MonsterInfo?.SourceRevision ?? "없음"}, 진행 중인 방 {_rooms.Count}개");
            if (_rooms.Count > _settings.RoomWarn)
            {
                Debug.LogWarning($"[BattleServer] 진행 중인 방이 {_rooms.Count}개로 운영 기준 {_settings.RoomWarn}개를 넘었습니다.");
            }
            return room;
        }

        /// <summary>전투 씬을 비동기로 추가로 불러오기 시작합니다 (서버 프레임이 멈추지 않게). 씬이 빌드에 없으면 false.</summary>
        static bool StartStage(string path)
        {
            var parameters = new LoadSceneParameters(LoadSceneMode.Additive, LocalPhysicsMode.Physics3D);
#if UNITY_EDITOR
            var operation = UnityEditor.SceneManagement.EditorSceneManager.LoadSceneAsyncInPlayMode(path, parameters);
#else
            var operation = SceneManager.LoadSceneAsync(path, parameters);
#endif
            if (operation == null) Debug.LogError($"[BattleServer] 전투 씬을 불러올 수 없습니다: {path} (서버 빌드 씬 목록 확인)");
            return operation != null;
        }

        internal static string Hex(Google.Protobuf.ByteString bytes, int count) =>
            string.Concat(bytes.Take(count).Select(b => b.ToString("x2")));

        void CloseRoom(BattleRoom room)
        {
            if (_presence.Remove(room.RoomId, out var schedule)) schedule.Stop();
            room.State = BattleRoomState.Finished;
            foreach (var slot in room.Players.Values)
            {
                if (!slot.Connected) continue;
                _byConnection.Remove(slot.Connection.connectionId);
                slot.Connection.Disconnect();
                slot.Connection = null;
            }
            _rooms.Remove(room.RoomId);
            if (room.StageChange != null) _stages.Discard(room.StageChange.OldScene);
            _stages.Close(room);
            Debug.Log($"[BattleServer] 방 닫음: {room.RoomId}, 진행 중인 방 {_rooms.Count}개");
        }
    }
}
