using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Mirror;
using N3.Protocol.V1;
using N3.Shared.Network;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace N3.Server
{
    /// <summary>
    /// 전투 서버 본체. 한 프로세스가 여러 방을 맡습니다 (현재 운영 기준 10방 이하, 강제 상한 아님).
    /// 입장 확인 → 전원 접속 시 전투 시작 → 끊김 처리(재접속 대기·횟수) → 결과 보고.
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
        // 같은 방에 동시에 들어온 플레이어가 전투 준비 정보를 한 번만 조회하도록 진행 중인 조회를 공유합니다.
        readonly Dictionary<string, Task<(SetupStatus Status, BattleSetup Setup)>> _pendingSetups = new();
        readonly Dictionary<int, (BattleRoom Room, string PlayerId)> _byConnection = new();

        // 임시 이동 규칙 (스테이지·캐릭터 데이터 확정 전). 스냅샷은 초당 20회
        const float MoveSpeed = 6f;
        const float SnapshotInterval = 0.05f;
        // 입력 메시지 상한. 클라이언트는 초당 20회 보내므로 넉넉히 두 배. 넘는 입력은 버립니다.
        const int InputMaxBytes = 64;
        const int InputsPerSecond = 40;
        readonly Dictionary<int, (float WindowStart, int Count)> _inputRate = new();
        float _snapshotTimer;

        public static void Run(ServerSettings settings)
        {
            var manager = BattleNetwork.CreateManager<ServerNetworkManager, ServerBattleAuthenticator>(settings.Port);
            var server = manager.gameObject.AddComponent<BattleServer>();
            server._settings = settings;
            server._api = new MainServerApi(settings);
            server.Tickets = new BattleTicketVerifier(settings.TicketPublicKeys);
            Instance = server;
            manager.StartServer();
            NetworkServer.RegisterHandler<PlayerInputPacket>((connection, packet) => server.OnInput(connection, packet.Data));
            Debug.Log($"[BattleServer] 시작: {settings}");
        }

        void OnDestroy()
        {
            _api?.Dispose();
            if (Instance == this) Instance = null;
        }

        /// <summary>입장 처리 (입장권 확인 뒤). 수락하면 연결을 방에 등록합니다.</summary>
        public async Task<JoinBattleResult> JoinAsync(NetworkConnectionToClient connection, string roomId, string playerId)
        {
            if (!_rooms.TryGetValue(roomId, out var room))
            {
                if (!_pendingSetups.TryGetValue(roomId, out var pending))
                {
                    pending = _api.FetchSetupAsync(roomId);
                    _pendingSetups[roomId] = pending;
                }
                var (status, setup) = await pending;
                _pendingSetups.Remove(roomId);
                if (status == SetupStatus.NotFound) return JoinBattleResult.RoomNotFound;
                if (status == SetupStatus.Failed) return JoinBattleResult.ServerError;
                // 2인 전용: 명단이 2명이 아니면 방을 만들지 않습니다 (메인 서버 오류 방어)
                if (!BattleRoom.IsValidRoster(setup))
                {
                    Debug.LogError($"[BattleServer] 방 {roomId}: 참가자 명단이 2인 방이 아닙니다 ({setup.PlayerIds.Count}명). 입장을 거절합니다.");
                    return JoinBattleResult.ServerError;
                }
                // 기다리는 동안 같은 방의 다른 입장이 먼저 방을 만들었을 수 있습니다.
                if (!_rooms.TryGetValue(roomId, out room)) room = CreateRoom(setup);
            }
            if (!NetworkServer.connections.ContainsKey(connection.connectionId)) return JoinBattleResult.ServerError;

            if (room.State == BattleRoomState.Finished) return JoinBattleResult.BattleFinished;
            if (!room.Players.TryGetValue(playerId, out var slot)) return JoinBattleResult.NotAParticipant;
            if (slot.Left) return JoinBattleResult.Left;
            if (slot.Connected) return JoinBattleResult.AlreadyConnected;

            if (slot.EverConnected)
            {
                slot.Reconnects++;
                Debug.Log($"[BattleServer] 재접속: 방 {room.RoomId}, {slot.PlayerId} ({slot.Reconnects}/{_settings.ReconnectLimit})");
            }
            slot.Connection = connection;
            slot.EverConnected = true;
            _byConnection[connection.connectionId] = (room, slot.PlayerId);
            return JoinBattleResult.Accepted;
        }

        /// <summary>입장 수락 응답을 보낸 뒤 호출합니다. 전원이 모이면 전투를 시작하고, 진행 중이면 재접속한 플레이어에게 다시 보냅니다.</summary>
        public void OnJoined(NetworkConnectionToClient connection)
        {
            if (!_byConnection.TryGetValue(connection.connectionId, out var entry)) return;
            var room = entry.Room;
            if (room.State == BattleRoomState.InBattle)
            {
                connection.Send(new BattleStartPacket { Data = BattleNetwork.Pack(room.CreateBattleStart()) });
            }
            else if (room.State == BattleRoomState.WaitingPlayers && room.AllConnected)
            {
                room.State = BattleRoomState.InBattle;
                var packet = new BattleStartPacket { Data = BattleNetwork.Pack(room.CreateBattleStart()) };
                foreach (var each in room.Connections) each.Send(packet);
                Debug.Log($"[BattleServer] 전투 시작: 방 {room.RoomId}, 참가자 {string.Join(", ", room.Players.Keys)}");
            }
        }

        public void OnDisconnected(NetworkConnectionToClient connection)
        {
            _inputRate.Remove(connection.connectionId);
            if (!_byConnection.Remove(connection.connectionId, out var entry)) return;
            var room = entry.Room;
            var slot = room.Players[entry.PlayerId];
            slot.Connection = null;
            if (room.State == BattleRoomState.Finished) return;
            if (slot.Reconnects >= _settings.ReconnectLimit)
            {
                MarkLeft(room, slot, "재접속 횟수 초과");
                return;
            }
            slot.DisconnectedAt = Time.realtimeSinceStartup;
            Debug.Log($"[BattleServer] 연결 끊김: 방 {room.RoomId}, {slot.PlayerId}. {_settings.ReconnectWaitSeconds}초 동안 재접속을 기다립니다.");
        }

        /// <summary>이동 입력: 전투 중인 방의 자기 슬롯에만 반영합니다. 잘못된 값은 무시합니다.</summary>
        void OnInput(NetworkConnectionToClient connection, byte[] data)
        {
            if (!_byConnection.TryGetValue(connection.connectionId, out var entry)) return;
            if (entry.Room.State != BattleRoomState.InBattle) return;
            if (data == null || data.Length > InputMaxBytes || !AllowInput(connection.connectionId)) return;
            PlayerInput input;
            try { input = PlayerInput.Parser.ParseFrom(data); }
            catch (Google.Protobuf.InvalidProtocolBufferException) { return; }
            var move = new Vector2(input.MoveX, input.MoveZ);
            // NaN·무한대는 버립니다 (무한대는 ClampMagnitude 뒤 NaN이 되어 위치가 깨짐)
            if (!float.IsFinite(move.x) || !float.IsFinite(move.y)) return;
            entry.Room.Players[entry.PlayerId].Move = Vector2.ClampMagnitude(move, 1f);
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
            var now = Time.realtimeSinceStartup;
            var snapshotDue = (_snapshotTimer += Time.deltaTime) >= SnapshotInterval;
            if (snapshotDue) _snapshotTimer = 0f;
            foreach (var room in _rooms.Values)
            {
                if (room.State != BattleRoomState.InBattle) continue;
                room.Simulate(Time.deltaTime, MoveSpeed);
                if (!snapshotDue) continue;
                var packet = new BattleSnapshotPacket { Data = BattleNetwork.Pack(room.CreateSnapshot()) };
                foreach (var each in room.Connections) each.Send(packet, Channels.Unreliable);
            }

            foreach (var room in _rooms.Values.ToList())
            {
                if (room.State == BattleRoomState.Finished) continue;
                foreach (var slot in room.Players.Values)
                {
                    if (slot.EverConnected && !slot.Connected && !slot.Left
                        && now - slot.DisconnectedAt >= _settings.ReconnectWaitSeconds)
                    {
                        MarkLeft(room, slot, "재접속 대기 시간 초과");
                    }
                }
            }
        }

        // 이탈 시 승패 처리는 기획 확정 전이라 기록만 합니다 (설계 5.4). 모두 이탈하면 결과 보고 없이 방을 닫습니다.
        void MarkLeft(BattleRoom room, BattleRoom.PlayerSlot slot, string reason)
        {
            slot.Left = true;
            Debug.Log($"[BattleServer] 이탈 처리: 방 {room.RoomId}, {slot.PlayerId} ({reason})");
            if (room.AllLeft)
            {
                Debug.Log($"[BattleServer] 모든 참가자가 이탈해 방 {room.RoomId}을 닫습니다. 결과는 보고하지 않습니다 (이탈 시 승패 규칙 미정).");
                CloseRoom(room);
            }
        }

        /// <summary>전투 종료: 클라이언트에 알리고 메인 서버에 결과를 보고한 뒤 방을 닫습니다. 전투 계산 코드가 호출합니다.</summary>
        public async Task FinishAsync(BattleRoom room, IReadOnlyList<string> winnerIds)
        {
            if (room.State == BattleRoomState.Finished) return;
            room.State = BattleRoomState.Finished;
            var end = new BattleEnd();
            end.WinnerIds.AddRange(winnerIds);
            var packet = new BattleEndPacket { Data = BattleNetwork.Pack(end) };
            foreach (var connection in room.Connections) connection.Send(packet);

            var reported = await _api.ReportResultAsync(room.RoomId, winnerIds);
            Debug.Log($"[BattleServer] 전투 종료: 방 {room.RoomId}, 승자 {string.Join(", ", winnerIds)}, 결과 보고 {(reported ? "완료" : "실패")}");
            CloseRoom(room);
        }

        BattleRoom CreateRoom(BattleSetup setup)
        {
            var scene = SceneManager.CreateScene("Battle_" + setup.RoomId, new CreateSceneParameters(LocalPhysicsMode.Physics3D));
            var room = new BattleRoom(setup, scene);
            _rooms[room.RoomId] = room;
            Debug.Log($"[BattleServer] 방 생성: {room.RoomId}, 참가자 {string.Join(", ", setup.PlayerIds)}, 진행 중인 방 {_rooms.Count}개");
            if (_rooms.Count > _settings.RoomWarn)
            {
                Debug.LogWarning($"[BattleServer] 진행 중인 방이 {_rooms.Count}개로 운영 기준 {_settings.RoomWarn}개를 넘었습니다.");
            }
            return room;
        }

        void CloseRoom(BattleRoom room)
        {
            room.State = BattleRoomState.Finished;
            foreach (var slot in room.Players.Values)
            {
                if (!slot.Connected) continue;
                _byConnection.Remove(slot.Connection.connectionId);
                slot.Connection.Disconnect();
                slot.Connection = null;
            }
            _rooms.Remove(room.RoomId);
            if (room.Scene.IsValid()) SceneManager.UnloadSceneAsync(room.Scene);
            Debug.Log($"[BattleServer] 방 닫음: {room.RoomId}, 진행 중인 방 {_rooms.Count}개");
        }
    }
}
