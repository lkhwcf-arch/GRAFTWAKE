using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using kcp2k;
using Mirror;
using Mirror.Discovery;
using N3.Client.Battle;
using N3.Client.Flow;
using N3.Shared.Config;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;

namespace N3.Client.Lan
{
    /// <summary>
    /// 같은 공유기(LAN)에서 서버 없이 두 명이 하는 전투의 접속. 한 명이 방을 만들고(1P, 판정) 다른 한 명이 찾거나 IP 로 들어갑니다(2P).
    /// LAN 을 고른 때만(LanRooms.Enabled) 로비·방 화면이 LanRooms 를 거쳐 씁니다:방 만들기 → 상대가 로비 목록에서 보고 들어와 준비 → 방장이 시작 → 두 PC 모두 전투 씬.
    /// 전투 중: F5 다시 시작(방을 만든 사람), F10 로비로 나가기.
    /// shortcut: 메인·전투 서버와 이어지지 않는 임시 접속, 서버가 전투를 판정하게 되면 이 폴더(Client/Lan)를 지움
    /// </summary>
    public sealed class LanSession : MonoBehaviour
    {
        internal const int MaxPlayers = 2;
        const ushort Port = 7778;  // 전투 서버(7777)를 켜 둔 PC 에서도 되게 다른 번호
        const int TimeoutMs = 15000; // 전투 씬을 불러오는 동안 끊기지 않게 기본값(10초)보다 길게

        static LanSession _instance;

        /// <summary>LAN 방에 있거나 들어가는 중.</summary>
        public static bool IsActive => _instance != null && _instance._manager != null;
        internal static bool IsHost => IsActive && NetworkServer.active;
        /// <summary>전투 씬 준비가 끝난 플레이어 번호 (방을 만든 PC 에서만).</summary>
        internal static readonly HashSet<int> Ready = new HashSet<int>();
        /// <summary>이 PC 의 플레이어 번호.</summary>
        internal static int LocalPlayerId { get; private set; }

        /// <summary>대기방 상태. 방을 만든 PC 가 원본을 가지고, 들어온 PC 에는 마지막으로 받은 값이 있음.</summary>
        internal static LanRoom Room => _instance._room;
        /// <summary>방이 나를 받아 줌.</summary>
        internal static bool Joined => IsActive && _instance._joined;

        internal static int PlayerId(NetworkConnectionToClient connection) => connection == NetworkServer.localConnection ? 1 : 2;

        sealed class Manager : NetworkManager
        {
            public override void OnStartServer()
            {
                NetworkServer.RegisterHandler<LanHello>((connection, hello) => _instance.Welcome(connection, hello));
                NetworkServer.RegisterHandler<LanSetReady>((connection, message) =>
                {
                    if (PlayerId(connection) == 1 || _instance._room.Started) return;
                    _instance._room.GuestReady = message.Ready;
                    _instance.SendRoom();
                });
                NetworkServer.RegisterHandler<LanReady>((connection, _) =>
                {
                    _instance._lastInput[PlayerId(connection)] = 0;
                    Ready.Add(PlayerId(connection));
                });
                NetworkServer.RegisterHandler<LanInput>((connection, input) =>
                {
                    var id = PlayerId(connection);
                    if (!Ready.Contains(id) || _instance._lastInput.TryGetValue(id, out var last) && unchecked((int)(input.Sequence - last)) <= 0) return; // 늦게 온 입력
                    _instance._lastInput[id] = input.Sequence;
                    if (_instance._host) _instance._host.Receive(id, input);
                });
            }

            public override void OnServerConnect(NetworkConnectionToClient connection)
            {
                Debug.Log($"[LAN] P{PlayerId(connection)} 접속");
            }

            public override void OnServerDisconnect(NetworkConnectionToClient connection)
            {
                Debug.Log($"[LAN] P{PlayerId(connection)} 나감");
                Ready.Remove(PlayerId(connection));
                if (PlayerId(connection) != 1)
                {
                    _instance._room.Guest = "";
                    _instance._room.GuestReady = false;
                }
                base.OnServerDisconnect(connection);
            }

            public override void OnClientConnect()
            {
                base.OnClientConnect();
                if (!IsHost) NetworkClient.Send(new LanHello { Name = _instance._name });
            }

            public override void OnStartClient()
            {
                NetworkClient.RegisterHandler<LanRoom>(room => _instance.Receive(room));
                NetworkClient.RegisterHandler<LanLoad>(message => _instance.LoadBattle(message.PlayerId, message.Stage));
                NetworkClient.RegisterHandler<LanSnapshot>(snapshot => { if (_instance._world) _instance._world.Receive(snapshot); });
                NetworkClient.RegisterHandler<LanEvents>(events => { if (_instance._world) _instance._world.Receive(events); });
            }
        }

        readonly Dictionary<int, uint> _lastInput = new Dictionary<int, uint>();
        Manager _manager;
        LanDiscovery _discovery;
        LanWorld _world;
        LanHost _host;
        byte _stage = 1;  // 방장: 지금 스테이지
        int _load;        // 마지막으로 시작한 씬 불러오기. 도중에 다시 시작하면 앞의 것은 버림
        bool _joined;     // 방이 받아 준 적 있음
        LanRoom _room;
        string _name = "", _addresses = "";

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Boot()
        {
            if (AppBuild.Info.NetworkProfile == NetworkProfiles.Cloud) return;
            Ready.Clear();
            _instance = new GameObject("N3 LAN").AddComponent<LanSession>();
            DontDestroyOnLoad(_instance.gameObject);
        }

        void Awake() => _discovery = gameObject.AddComponent<LanDiscovery>();

        // 매 프레임 묻습니다: 씬 경로는 부를 때마다 새 문자열이라 씬이 바뀔 때만 읽음
        static bool InLobby
        {
            get
            {
                var scene = SceneManager.GetActiveScene();
                if (scene == _seen) return _inLobby;
                _seen = scene;
                return _inLobby = scene.path == SceneFlow.LobbyScene;
            }
        }
        static Scene _seen;
        static bool _inLobby;

        // ── 방 ──

        /// <summary>지금까지 찾은 방. 부르면 찾기도 시작합니다 (로비가 2초마다 부름).</summary>
        internal static List<LanDiscovery.Entry> FindRooms()
        {
            if (_instance == null) return new List<LanDiscovery.Entry>();
            if (!IsActive && !_instance._discovery.Searching) _instance._discovery.Search();
            return _instance._discovery.Found.ToList();
        }

        Manager Create()
        {
            // 비활성 상태에서 구성한 뒤 켜야 Awake 가 설정된 값으로 실행됨
            var holder = new GameObject("N3 LAN NetworkManager");
            holder.SetActive(false);
            var transport = holder.AddComponent<KcpTransport>();
            transport.port = Port;
            transport.Timeout = TimeoutMs;
            var manager = holder.AddComponent<Manager>();
            manager.transport = transport;
            manager.autoCreatePlayer = false;
            manager.maxConnections = MaxPlayers;
            holder.SetActive(true);
            _joined = false;
            _room = default;
            _stage = 1;
            Ready.Clear();
            _lastInput.Clear();
            _discovery.StopDiscovery();
            return _manager = manager;
        }

        /// <summary>방을 만들고 상대를 기다립니다. 이 PC 에서 이미 방을 열어 둔 게임이 있으면 false.</summary>
        internal static bool Host(string title, string name)
        {
            if (_instance == null || IsActive || BattleClient.IsActive) return false;
            return _instance.Open(new LanRoom { No = (byte)UnityEngine.Random.Range(1, 100), Title = title, Host = name, Guest = "" });
        }

        bool Open(LanRoom room)
        {
            try
            {
                Create().StartHost();
            }
            catch (SocketException e)
            {
                Debug.LogWarning("[LAN] 방을 만들지 못했습니다: " + e.Message);
                Leave();
                return false;
            }
            _room = room;
            _joined = true;
            _addresses = LocalAddresses();
            try
            {
                _discovery.Advertise(Port, () => _room);
            }
            catch (SocketException e)
            {
                Debug.LogWarning("[LAN] 방 찾기에 응답할 수 없어 상대의 로비에 이 방이 보이지 않습니다: " + e.Message);
            }
            return true;
        }

        internal static void Join(string address, ushort port, string name)
        {
            if (_instance == null || IsActive || BattleClient.IsActive) return;
            var manager = _instance.Create();
            _instance._name = name;
            ((KcpTransport)manager.transport).port = port;
            manager.networkAddress = address;
            manager.StartClient();
        }

        // 방을 만든 PC: 들어온 사람의 이름을 받고 방 상태를 알림. 이미 시작한 방에는 들어올 수 없음
        void Welcome(NetworkConnectionToClient connection, LanHello hello)
        {
            if (PlayerId(connection) == 1) return;
            if (_room.Started)
            {
                connection.Disconnect();
                return;
            }
            var name = LanRooms.Clean(hello.Name);
            _room.Guest = name.Length > 0 ? name : "P2";
            SendRoom();
        }

        void SendRoom()
        {
            foreach (var connection in NetworkServer.connections.Values)
                if (PlayerId(connection) != 1) connection.Send(_room);
        }

        // 들어온 PC
        void Receive(LanRoom room)
        {
            if (IsHost) return;
            _room = room;
            _joined = true;
        }

        internal static void SetReady(bool ready)
        {
            if (!IsActive || IsHost) return;
            _instance._room.GuestReady = ready; // 화면에 바로 보이게. 원본은 방에서 다시 옴
            NetworkClient.Send(new LanSetReady { Ready = ready });
        }

        /// <summary>방장: 두 PC 모두 전투 씬으로 보냅니다. 상대가 준비하지 않았으면 false.</summary>
        internal static bool StartBattle()
        {
            if (!IsHost || !Room.CanStart) return false;
            _instance._room.Started = true;
            _instance.SendRoom();
            _instance.Restart();
            return true;
        }

        /// <summary>두 PC 모두 전투 씬을 (다시) 불러와 처음부터 합니다.</summary>
        internal void Restart() => Load(1);

        /// <summary>방장: 승강기가 내려간 뒤 두 PC 모두 2스테이지로. 이미 갔으면 아무것도 하지 않음.</summary>
        internal static void ToStageTwo()
        {
            if (IsHost && _instance._stage == 1) _instance.Load(2);
        }

        void Load(byte stage)
        {
            if (!IsHost) return;
            _stage = stage;
            Ready.Clear();
            foreach (var connection in NetworkServer.connections.Values) connection.Send(new LanLoad { PlayerId = (byte)PlayerId(connection), Stage = stage });
        }

        /// <summary>방에서 나갑니다. 대기방이면 로비 화면이 그대로 이어지고, 전투 중이면 로비 씬으로 돌아가 notice 를 보여 줍니다.</summary>
        internal static void Leave(string notice = null)
        {
            if (_instance == null) return;
            var waiting = InLobby && !_instance._room.Started;
            _instance.Close();
            if (!waiting) SceneFlow.ToLobby(notice);
        }

        void Close()
        {
            _load++;
            _room = default;
            _discovery.StopDiscovery();
            if (_manager == null) return;
            if (NetworkServer.active) _manager.StopHost();
            else _manager.StopClient();
            Destroy(_manager.gameObject);
            _manager = null;
        }

        async void LoadBattle(int playerId, int stage)
        {
            _room.Started = true;
            LocalPlayerId = playerId;
            var load = ++_load;
            try
            {
                await SceneFlow.Load(stage == 2 ? Stage.StageTwo.ScenePath : SceneFlow.DefaultBattleScene);
                if (load != _load || !IsActive) return;
                if (stage == 2) Stage.StageTwo.Install(SceneManager.GetActiveScene(), playerId);
                _host = IsHost ? new GameObject("N3 LanHost").AddComponent<LanHost>() : null;
                _world = new GameObject("N3 LanWorld").AddComponent<LanWorld>();
                if (!_world.Initialized) throw new InvalidOperationException("전투 화면 초기화 실패 (플레이어·카메라 등 필수 참조, 로그 확인)"); // 준비 완료를 보내지 않음
                NetworkClient.Send(new LanReady());
            }
            catch (Exception e)
            {
                Debug.LogException(e);
                if (load == _load) Leave("전투 씬을 불러오지 못했습니다: " + e.Message);
            }
        }

        void Update()
        {
            useGUILayout = InLobby && !_room.Started && (!IsActive || IsHost) && LanRooms.Enabled; // 로비 임시 화면이 없으면 GUILayout 단계 생략
            if (!IsActive) return;
            // 상대가 나갔거나 접속에 실패하면 Mirror 가 연결을 닫음
            if (!NetworkClient.active)
            {
                Leave(_joined ? "방과 연결이 끊겼습니다." : "방에 들어가지 못했습니다. 주소, 방화벽, 방이 꽉 찼는지(2명) 확인하세요.");
                return;
            }
            if (!_room.Started) return;
            var keys = Keyboard.current;
            if (keys == null || !Application.isFocused) return;
            if (keys.f10Key.wasPressedThisFrame) Leave();
            else if (keys.f5Key.wasPressedThisFrame) Restart();
        }

        // ── 임시 화면: 자동으로 찾지 못할 때 IP 로 찾기 (로비) ──

        void OnGUI()
        {
            if (!useGUILayout) return;
            var scale = Mathf.Max(1f, Screen.height / 720f);
            GUI.matrix = Matrix4x4.Scale(new Vector3(scale, scale, 1f));
            GUILayout.BeginArea(new Rect(Screen.width / scale / 2f + 133f, 40f, 300f, 60f), GUI.skin.box); // 로비 판의 오른쪽 위 빈 곳
            if (IsHost) GUILayout.Label("이 PC 의 IP: " + _addresses);
            else
            {
                GUILayout.Label("방이 안 보이면 방을 만든 PC 의 IP 를 넣으세요");
                _discovery.Address = GUILayout.TextField(_discovery.Address, 15);
            }
            GUILayout.EndArea();
        }

        /// <summary>상대에게 알려 줄 이 PC 의 주소. 가상 네트워크(Docker·WSL 등)는 게이트웨이가 없어 빠집니다.</summary>
        internal static string LocalAddresses()
        {
            try
            {
                return string.Join(", ", NetworkInterface.GetAllNetworkInterfaces()
                    .Where(n => n.OperationalStatus == OperationalStatus.Up)
                    .Select(n => n.GetIPProperties())
                    .Where(p => p.GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork && !g.Address.Equals(IPAddress.Any)))
                    .SelectMany(p => p.UnicastAddresses)
                    .Where(a => a.Address.AddressFamily == AddressFamily.InterNetwork)
                    .Select(a => a.Address.ToString()));
            }
            catch (Exception e) when (e is NetworkInformationException || e is NotImplementedException)
            {
                return "확인 못 함";
            }
        }
    }

    public struct LanFind : NetworkMessage { }
    public struct LanFound : NetworkMessage
    {
        public long Id; // 방을 만든 PC 가 여러 주소로 답해도 같은 방임을 알기 위한 값
        public ushort Port;
        public LanRoom Room;
    }

    /// <summary>같은 공유기 안의 방 찾기 (UDP 47777 브로드캐스트).</summary>
    sealed class LanDiscovery : NetworkDiscoveryBase<LanFind, LanFound>
    {
        const float AskSeconds = 2f, KeepSeconds = 6f;

        internal struct Entry
        {
            public long Id;
            public string Address;
            public ushort Port;
            public LanRoom Room;
            public float Seen;
            public bool Open => string.IsNullOrEmpty(Room.Guest);
        }

        readonly Dictionary<long, Entry> _found = new Dictionary<long, Entry>();
        List<IPAddress> _broadcasts;
        Func<LanRoom> _room;
        ushort _port;

        /// <summary>직접 물어볼 방의 IP. 브로드캐스트가 닿지 않는 네트워크에서 씁니다.</summary>
        internal string Address = "";
        internal bool Searching => clientUdpClient != null;
        internal IEnumerable<Entry> Found => _found.Values.Where(f => Time.unscaledTime - f.Seen < KeepSeconds);

        void Awake()
        {
            secretHandshake = 0x4752414654_4C414F; // 다른 Mirror 게임과 구분. LanFind·LanFound 형식을 바꾸면 이 값도 바꿈
            enableActiveDiscovery = false;         // 기본 방식은 랜카드 하나로만 물어봄. 아래 Ask 로 대신함
        }

        internal void Advertise(ushort port, Func<LanRoom> room)
        {
            _port = port;
            _room = room;
            AdvertiseServer();
        }

        internal void Search()
        {
            _found.Clear();
            _broadcasts = Broadcasts();
            StartDiscovery();
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
            // 방이 없는 PC 에 물어보면 Windows 가 다음 수신을 오류로 만드는 동작(SIO_UDP_CONNRESET)을 끔
            clientUdpClient.Client.IOControl(unchecked((int)0x9800000C), new byte[4], null);
#endif
            InvokeRepeating(nameof(Ask), 0f, AskSeconds); // StopDiscovery 가 멈춤
        }

        void Ask()
        {
            byte[] data;
            using (var writer = NetworkWriterPool.Get())
            {
                writer.WriteLong(secretHandshake);
                writer.Write(new LanFind());
                data = writer.ToArray();
            }
            foreach (var address in _broadcasts) Send(address);
            if (IPAddress.TryParse(Address.Trim(), out var typed) && typed.AddressFamily == AddressFamily.InterNetwork) Send(typed);

            void Send(IPAddress address)
            {
                try
                {
                    clientUdpClient.Send(data, data.Length, new IPEndPoint(address, serverBroadcastListenPort));
                }
                catch (SocketException) { } // 연결이 끊긴 랜카드. 나머지로 계속 찾음
            }
        }

        /// <summary>랜카드마다의 브로드캐스트 주소. 255.255.255.255 는 Windows 가 랜카드 하나로만 보냅니다.</summary>
        static List<IPAddress> Broadcasts()
        {
            var result = new List<IPAddress> { IPAddress.Broadcast };
            try
            {
                foreach (var card in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (card.OperationalStatus != OperationalStatus.Up || card.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                    foreach (var unicast in card.GetIPProperties().UnicastAddresses)
                        if (unicast.Address.AddressFamily == AddressFamily.InterNetwork) result.Add(Broadcast(unicast.Address, unicast.IPv4Mask));
                }
            }
            catch (Exception e) when (e is NetworkInformationException || e is NotImplementedException)
            {
                Debug.LogWarning("[LAN] 랜카드 목록을 읽지 못해 기본 주소로만 방을 찾습니다: " + e.Message);
            }
            return result;
        }

        internal static IPAddress Broadcast(IPAddress address, IPAddress mask)
        {
            var bytes = address.GetAddressBytes();
            var maskBytes = mask.GetAddressBytes();
            for (var i = 0; i < bytes.Length; i++) bytes[i] |= (byte)~maskBytes[i];
            return new IPAddress(bytes);
        }

        protected override LanFound ProcessRequest(LanFind request, IPEndPoint endpoint) => new LanFound { Id = ServerId, Port = _port, Room = _room() };

        protected override void ProcessResponse(LanFound response, IPEndPoint endpoint) => _found[response.Id] = new Entry
        {
            Id = response.Id, Address = endpoint.Address.ToString(), Port = response.Port, Room = response.Room, Seen = Time.unscaledTime,
        };
    }
}
