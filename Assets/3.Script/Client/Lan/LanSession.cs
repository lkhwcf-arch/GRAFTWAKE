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
    /// 로그인 화면 왼쪽 위 버튼으로 열고 로그인은 필요 없습니다. 실행 인자 "-lan host" / "-lan 방의 IP" 로 바로 시작할 수도 있습니다.
    /// 전투 중: F5 다시 시작(방을 만든 사람), F10 나가기.
    /// shortcut: 로비·전투 서버와 이어지지 않는 임시 접속, 서버가 전투를 판정하게 되면 이 폴더(Client/Lan)를 지움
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

        internal static int PlayerId(NetworkConnectionToClient connection) => connection == NetworkServer.localConnection ? 1 : 2;

        sealed class Manager : NetworkManager
        {
            public override void OnStartServer()
            {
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
                connection.Send(new LanLoad { PlayerId = (byte)PlayerId(connection) });
            }

            public override void OnServerDisconnect(NetworkConnectionToClient connection)
            {
                Debug.Log($"[LAN] P{PlayerId(connection)} 나감");
                Ready.Remove(PlayerId(connection));
                base.OnServerDisconnect(connection);
            }

            public override void OnStartClient()
            {
                NetworkClient.RegisterHandler<LanLoad>(message => _instance.LoadBattle(message.PlayerId));
                NetworkClient.RegisterHandler<LanSnapshot>(snapshot => { if (_instance._world) _instance._world.Receive(snapshot); });
                NetworkClient.RegisterHandler<LanEvents>(events => { if (_instance._world) _instance._world.Receive(events); });
            }
        }

        readonly Dictionary<int, uint> _lastInput = new Dictionary<int, uint>();
        Manager _manager;
        LanDiscovery _discovery;
        LanWorld _world;
        LanHost _host;
        int _load;        // 마지막으로 시작한 씬 불러오기. 도중에 다시 시작하면 앞의 것은 버림
        bool _joined;     // 방이 받아 준 적 있음
        bool _open;
        string _address = "", _notice = "";

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Boot()
        {
            if (AppBuild.Info.NetworkProfile == NetworkProfiles.Cloud) return;
            Ready.Clear();
            _instance = new GameObject("N3 LAN").AddComponent<LanSession>();
            DontDestroyOnLoad(_instance.gameObject);
            var args = Environment.GetCommandLineArgs();
            var i = Array.IndexOf(args, "-lan");
            if (i < 0 || i + 1 >= args.Length || Application.isEditor) return;
            if (args[i + 1] == "host") _instance.Host();
            else _instance.Join(args[i + 1], Port);
        }

        void Awake() => _discovery = gameObject.AddComponent<LanDiscovery>();

        static bool InLogin => SceneManager.GetActiveScene().path == SceneFlow.LoginScene;

        // ── 방 ──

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
            _notice = "";
            _joined = false;
            Ready.Clear();
            _lastInput.Clear();
            _discovery.StopDiscovery();
            return _manager = manager;
        }

        internal void Host()
        {
            if (IsActive || BattleClient.IsActive) return;
            try
            {
                Create().StartHost();
            }
            catch (SocketException e)
            {
                Leave($"방을 만들지 못했습니다. 이 PC 에서 이미 방을 열어 둔 게임이 있는지 확인하세요. ({e.Message})");
                return;
            }
            try
            {
                _discovery.Advertise(Port);
            }
            catch (SocketException e)
            {
                Debug.LogWarning("[LAN] 방 찾기에 응답할 수 없습니다. 상대가 IP 로 들어와야 합니다: " + e.Message);
            }
        }

        internal void Join(string address, ushort port)
        {
            if (IsActive || BattleClient.IsActive) return;
            var manager = Create();
            ((KcpTransport)manager.transport).port = port;
            manager.networkAddress = address.Trim();
            manager.StartClient();
        }

        /// <summary>두 PC 모두 전투 씬을 다시 불러와 처음부터 합니다.</summary>
        internal void Restart()
        {
            if (!IsHost) return;
            Ready.Clear();
            foreach (var connection in NetworkServer.connections.Values) connection.Send(new LanLoad { PlayerId = (byte)PlayerId(connection) });
        }

        internal async void Leave(string notice)
        {
            _notice = notice;
            _open = true;
            _load++;
            _discovery.StopDiscovery();
            if (_manager != null)
            {
                if (NetworkServer.active) _manager.StopHost();
                else _manager.StopClient();
                Destroy(_manager.gameObject);
                _manager = null;
            }
            if (InLogin) return;
            try
            {
                await SceneFlow.Load(SceneFlow.LoginScene);
            }
            catch (Exception e)
            {
                Debug.LogException(e);
            }
        }

        async void LoadBattle(int playerId)
        {
            _joined = true;
            LocalPlayerId = playerId;
            var load = ++_load;
            try
            {
                await SceneFlow.Load(SceneFlow.DefaultBattleScene);
                if (load != _load || !IsActive) return;
                _host = IsHost ? new GameObject("N3 LanHost").AddComponent<LanHost>() : null;
                _world = new GameObject("N3 LanWorld").AddComponent<LanWorld>();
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
            if (!IsActive) return;
            // 상대가 나갔거나 접속에 실패하면 Mirror 가 연결을 닫음
            if (!NetworkClient.active)
            {
                Leave(_joined ? "방과 연결이 끊겼습니다." : "방에 들어가지 못했습니다. 주소, 방화벽, 방이 꽉 찼는지(2명) 확인하세요.");
                return;
            }
            var keys = Keyboard.current;
            if (keys == null || !Application.isFocused) return;
            if (keys.f10Key.wasPressedThisFrame) Leave("");
            else if (keys.f5Key.wasPressedThisFrame) Restart();
        }

        // ── 임시 화면 ──

        void OnGUI()
        {
            if (!InLogin || BattleClient.IsActive) return;
            var scale = Mathf.Max(1f, Screen.height / 720f);
            GUI.matrix = Matrix4x4.Scale(new Vector3(scale, scale, 1f));
            GUILayout.BeginArea(new Rect(10f, 10f, 300f, 320f));
            if (IsActive)
            {
                GUILayout.Box(NetworkClient.isConnected ? "전투 씬을 불러오는 중..." : $"{_manager.networkAddress} 에 접속하는 중...");
                if (GUILayout.Button("취소")) Leave("");
            }
            else if (GUILayout.Button(_open ? "같은 공유기에서 2인 전투 (닫기)" : "같은 공유기에서 2인 전투"))
            {
                _open = !_open;
                if (!_open) _discovery.StopDiscovery();
            }
            if (_open && !IsActive) Panel();
            GUILayout.EndArea();
        }

        void Panel()
        {
            GUILayout.BeginVertical(GUI.skin.box);
            if (_notice.Length > 0) GUILayout.Label(_notice);
            if (GUILayout.Button("방 만들기 (1P)"))
            {
                Host();
            }
            GUILayout.Label("찾은 방 (2P 로 들어가기)");
            if (!_discovery.Searching && Event.current.type == EventType.Layout) _discovery.Search();
            var found = _discovery.Found.ToList();
            foreach (var room in found)
                if (GUILayout.Button(room.address)) Join(room.address, room.port);
            if (found.Count == 0) GUILayout.Label("찾는 중... 안 보이면 방을 만든 PC 의 IP 를 넣으세요.");
            GUILayout.BeginHorizontal();
            _address = GUILayout.TextField(_address, 45, GUILayout.Width(180f));
            if (GUILayout.Button("IP 로 들어가기") && _address.Trim().Length > 0) Join(_address, Port);
            GUILayout.EndHorizontal();
            GUILayout.EndVertical();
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
    public struct LanFound : NetworkMessage { public ushort Port; }

    /// <summary>같은 공유기 안의 방 찾기 (UDP 47777 브로드캐스트).</summary>
    sealed class LanDiscovery : NetworkDiscoveryBase<LanFind, LanFound>
    {
        const float KeepSeconds = 8f; // 3초마다 물어봄

        readonly Dictionary<string, (ushort port, float seen)> _found = new Dictionary<string, (ushort, float)>();
        ushort _port;

        internal bool Searching => clientUdpClient != null;
        internal IEnumerable<(string address, ushort port)> Found =>
            _found.Where(f => Time.unscaledTime - f.Value.seen < KeepSeconds).Select(f => (f.Key, f.Value.port));

        void Awake() => secretHandshake = 0x4752414654_4C414E; // 다른 Mirror 게임과 구분

        internal void Advertise(ushort port)
        {
            _port = port;
            AdvertiseServer();
        }

        internal void Search()
        {
            _found.Clear();
            StartDiscovery();
        }

        protected override LanFound ProcessRequest(LanFind request, IPEndPoint endpoint) => new LanFound { Port = _port };
        protected override void ProcessResponse(LanFound response, IPEndPoint endpoint) => _found[endpoint.Address.ToString()] = (response.Port, Time.unscaledTime);
    }
}
