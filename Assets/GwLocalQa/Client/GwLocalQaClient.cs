// =====================================================================================================
// LOCAL QA PLAYTEST CLIENT ONLY - sync test inside a visual copy of Stage1, not the production game client.
// Drives the verbatim production N3.Client.Battle.BattleClient (join/start/end) and exchanges QA-only
// GwLocalQa DTOs: sends direction+sequence only, renders server-authoritative positions with
// interpolation. No local movement prediction/integration. Never runs NetworkServer.
// Args: -qaPlayer p1|p2   [-qaSmoke -qaLogDir <dir>]   (smoke is meant for -batchmode -nographics)
// =====================================================================================================
using System;
using System.Collections.Generic;
using System.IO;
using Mirror;
using N3.Client.Battle;
using N3.Protocol.V1;
using UnityEngine;
using UnityEngine.InputSystem;

namespace GwLocalQa.Client
{
    [Serializable]
    public class ClientSmokeReport
    {
        public string role;
        public string playerId;
        public bool pass;
        public List<string> failures = new List<string>();
        public List<string> events = new List<string>();
        public int joinAccepted, joinOther, battleStarted, battleEnded, closed, inputsSent, snapshots;
        public bool captured;
        public uint captureTick;
        public float p1x, p1y, p2x, p2y;
        public bool isActiveAfterClosed = true;
        public bool serverActiveSeenOnClient;
        public bool timedOut;
    }

    public sealed class GwLocalQaClient : MonoBehaviour
    {
        struct Snap { public float T; public Vector2 P1, P2; }

        const float InterpDelay = 0.1f;
        const float SmokeTimeoutSec = 90f;

        readonly ClientSmokeReport _r = new ClientSmokeReport();
        readonly List<Snap> _buffer = new List<Snap>();
        string _playerId, _logDir, _lastError = "";
        bool _isP1, _smoke, _headless, _accepted, _hasSnap, _connectRequested, _finished;
        QaSnapshotMessage _latest;
        uint _seq;
        float _sendAcc, _startedAt, _smokeDoneAt = -1f;
        Vector2 _lastSentDir;

        Camera _cam;
        QaViewConfig _view;
        float _cubeY = 0.5f;
        string _viewError = "";
        Transform _cubeP1, _cubeP2;
        Vector3 _shownP1, _shownP2;

        float Now => Time.realtimeSinceStartup;

        // Editor Play in the real Stage1 scene (GRAFTWAKE project): no command line, so boot as P1 there only.
        const string EditorAutoP1Scene = "Stage1_Casting_Cathedral";
        const string EditorAssetDir = "Assets/GwLocalQa/EditorPlay/";

        static bool EditorAutoP1 =>
#if UNITY_EDITOR
            QaArgs.Get("-qaPlayer") == null && UnityEngine.SceneManagement.SceneManager.GetActiveScene().name == EditorAutoP1Scene;
#else
            false;
#endif

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Boot()
        {
#if UNITY_EDITOR
            if (QaArgs.Get("-qaPlayer") == null && !EditorAutoP1) return; // other editor scenes untouched
#endif
            if (FindAnyObjectByType<GwLocalQaClient>() != null) return;
            var go = new GameObject("GwLocalQaClient");
            DontDestroyOnLoad(go);
            go.AddComponent<GwLocalQaClient>();
        }

        void Start()
        {
            Application.runInBackground = true;
            Application.targetFrameRate = 60;
            _startedAt = Now;
            _smoke = QaArgs.Has("-qaSmoke");
            _logDir = QaArgs.Get("-qaLogDir");
            _headless = Application.isBatchMode;
            _playerId = QaConfig.PlayerIdFromArg(QaArgs.Get("-qaPlayer") ?? (EditorAutoP1 ? "p1" : null));
            _isP1 = _playerId == QaConfig.P1;
            _r.playerId = _playerId;
            _r.role = _isP1 ? "p1" : "p2";
            Log(QaConfig.Banner + (_smoke ? " [SMOKE]" : " [MANUAL]") + " player=" + _playerId);

            if (!_headless)
            {
                Screen.SetResolution(960, 720, FullScreenMode.Windowed);
                BuildArena();
            }
            if (_playerId == null) { _lastError = "missing/invalid -qaPlayer (use p1 or p2)"; Fail(_lastError); if (_smoke) FinishSmoke(); return; }

            BattleClient.JoinResult += OnJoinResult;
            BattleClient.BattleStarted += OnBattleStarted;
            BattleClient.BattleEnded += OnBattleEnded;
            BattleClient.Closed += OnClosed;
            _connectRequested = true;
        }

        void OnDestroy()
        {
            BattleClient.JoinResult -= OnJoinResult;
            BattleClient.BattleStarted -= OnBattleStarted;
            BattleClient.BattleEnded -= OnBattleEnded;
            BattleClient.Closed -= OnClosed;
            NetworkClient.UnregisterHandler<QaSnapshotMessage>();
        }

        // ------------------------------------------------------------------------------- session
        void TryConnect()
        {
            _connectRequested = false;
            if (BattleClient.IsActive) { _lastError = "previous session still closing; retry after Closed"; return; }
            ResetSession();
            // Mirror's NetworkClient.Shutdown (on every stop) clears handlers, so register now and again on Accepted.
            RegisterHandlers();
            try { BattleClient.Connect(QaConfig.RoomId, _playerId); Event("Connect " + _playerId); _lastError = ""; }
            catch (Exception e) { _lastError = "Connect failed: " + e.Message; Fail(_lastError); }
        }

        void RegisterHandlers() => NetworkClient.ReplaceHandler<QaSnapshotMessage>(OnSnapshot);

        void ResetSession()
        {
            _accepted = false; _hasSnap = false; _seq = 0; _sendAcc = 0f; _lastSentDir = Vector2.zero;
            _latest = default; _buffer.Clear();
        }

        void OnJoinResult(JoinBattleResult result)
        {
            Event("JoinResult " + result);
            if (result != JoinBattleResult.Accepted) { _r.joinOther++; _lastError = "join rejected: " + result; return; }
            _r.joinAccepted++;
            _accepted = true;
            RegisterHandlers(); // before the server's start/snapshot messages are dispatched
        }

        void OnBattleStarted(BattleStart start) { _r.battleStarted++; Event("BattleStarted players=" + string.Join(",", start.PlayerIds)); }

        void OnBattleEnded(BattleEnd end)
        {
            _r.battleEnded++;
            Event("BattleEnded winners=" + string.Join(",", end.WinnerIds));
            if (_smoke && !(end.WinnerIds.Count == 1 && end.WinnerIds[0] == QaConfig.P1)) Fail("unexpected winners " + end);
        }

        void OnClosed(string reason)
        {
            _r.closed++;
            _r.isActiveAfterClosed = BattleClient.IsActive;
            Event($"Closed: {reason} (IsActive={BattleClient.IsActive})");
            ResetSession(); // drop stale pending input/snapshots
            NetworkClient.UnregisterHandler<QaSnapshotMessage>();
            if (_smoke && _smokeDoneAt < 0f) _smokeDoneAt = Now;
        }

        void OnSnapshot(QaSnapshotMessage s)
        {
            if (!BattleClient.IsActive || BattleClient.IsClosing) return;
            if (_hasSnap && s.Tick < _latest.Tick) _buffer.Clear(); // new battle
            _latest = s; _hasSnap = true; _r.snapshots++;
            _buffer.Add(new Snap { T = Now, P1 = s.P1, P2 = s.P2 });
            if (_buffer.Count > 32) _buffer.RemoveAt(0);
            if (_smoke && s.Tick == QaConfig.SmokeFreezeTick && !_r.captured)
            {
                _r.captured = true; _r.captureTick = s.Tick;
                _r.p1x = s.P1.x; _r.p1y = s.P1.y; _r.p2x = s.P2.x; _r.p2y = s.P2.y;
                Event($"captured tick {s.Tick} P1=({s.P1.x:R},{s.P1.y:R}) P2=({s.P2.x:R},{s.P2.y:R})");
            }
        }

        bool InputAllowed =>
            BattleClient.IsActive && !BattleClient.IsClosing && _accepted && BattleClient.IsBattleActive
            && NetworkClient.isConnected && _hasSnap && _latest.Active && _latest.ConnectedMask == 3;

        // ------------------------------------------------------------------------------- frame
        void Update()
        {
            if (_finished) return;
            if (NetworkServer.active) _r.serverActiveSeenOnClient = true;
            if (_connectRequested) TryConnect();

            if (!_smoke && Application.isFocused && Keyboard.current != null && Keyboard.current.escapeKey.wasPressedThisFrame)
            { Application.Quit(0); return; }

            _sendAcc += Time.unscaledDeltaTime;
            if (_sendAcc >= QaConfig.TickInterval)
            {
                _sendAcc = Mathf.Min(_sendAcc - QaConfig.TickInterval, QaConfig.TickInterval);
                if (InputAllowed) SendDir(_smoke ? ScriptedDir(_latest.Tick) : ReadKeyboardDir());
            }

            if (!_headless) Render();
            if (_smoke) SmokeUpdate();
        }

        void OnApplicationFocus(bool focused)
        {
            if (!focused && !_smoke && InputAllowed && _lastSentDir != Vector2.zero) SendDir(Vector2.zero); // no sticking keys
        }

        void SendDir(Vector2 dir)
        {
            NetworkClient.Send(new QaInputMessage { Sequence = ++_seq, Direction = dir });
            _lastSentDir = dir;
            _r.inputsSent++;
        }

        Vector2 ReadKeyboardDir()
        {
            var kb = Keyboard.current;
            if (kb == null || !Application.isFocused || _cam == null) return Vector2.zero;
            float x = (kb.dKey.isPressed ? 1f : 0f) - (kb.aKey.isPressed ? 1f : 0f);
            float y = (kb.wKey.isPressed ? 1f : 0f) - (kb.sKey.isPressed ? 1f : 0f);
            if (x == 0f && y == 0f) return Vector2.zero;
            var f = Vector3.ProjectOnPlane(_cam.transform.forward, Vector3.up).normalized;
            var r = Vector3.ProjectOnPlane(_cam.transform.right, Vector3.up).normalized;
            var w = r * x + f * y;
            return new Vector2(w.x, w.z).normalized;
        }

        // Deterministic smoke windows keyed on the latest authoritative server tick.
        Vector2 ScriptedDir(uint tick)
        {
            if (_isP1) return tick >= 10 && tick < 60 ? Vector2.right : tick >= 60 && tick < 110 ? Vector2.up : Vector2.zero;
            return tick >= 20 && tick < 90 ? Vector2.left : tick >= 90 && tick < 140 ? Vector2.down : Vector2.zero;
        }

        // ------------------------------------------------------------------------------- view
        // Geometry and lighting come from the real Stage1 scene copy; we only add the QA camera + 2 cubes.
        void BuildArena()
        {
            if (GameObject.Find(QaViewConfig.MapRootName) == null) ViewFail("Stage1 map root '" + QaViewConfig.MapRootName + "' missing from scene");

            var json = Resources.Load<TextAsset>(QaViewConfig.ResourceName);
            var mat = Resources.Load<Material>(QaViewConfig.MaterialResourceName);
#if UNITY_EDITOR
            // GRAFTWAKE editor: assets kept outside Resources so they never ship in product builds.
            if (json == null) json = UnityEditor.AssetDatabase.LoadAssetAtPath<TextAsset>(EditorAssetDir + QaViewConfig.ResourceName + ".json");
            if (mat == null) mat = UnityEditor.AssetDatabase.LoadAssetAtPath<Material>(EditorAssetDir + QaViewConfig.MaterialResourceName + ".mat");
            if (EditorAutoP1)
            {
                // Same objects the builder disables in the derivative scene; play-mode only, scene file untouched.
                foreach (var n in new[] { "GW_Test_PlayerSizeCubes", "GW_Test_QuarterViewCameras" }) { var g = GameObject.Find(n); if (g != null) g.SetActive(false); }
                foreach (var c in Camera.allCameras) c.enabled = false;
            }
#endif
            if (json == null) { ViewFail("Resources/" + QaViewConfig.ResourceName + " missing"); return; }
            if (mat == null) { ViewFail("Resources/" + QaViewConfig.MaterialResourceName + " material missing"); return; }
            try { _view = JsonUtility.FromJson<QaViewConfig>(json.text); } catch (Exception e) { ViewFail("view config parse failed: " + e.Message); return; }
            if (_view == null || _view.distance <= 0f) { ViewFail("view config invalid"); return; }
            _cubeY = _view.cubeY;

            var camGo = new GameObject("QA Camera") { tag = "MainCamera" };
            _cam = camGo.AddComponent<Camera>();
            camGo.transform.rotation = Quaternion.Euler(_view.cameraEuler);
            _cam.orthographic = _view.orthographic;
            _cam.fieldOfView = _view.fieldOfView;
            _cam.orthographicSize = _view.orthographicSize;
            if (_view.farClip > _view.nearClip && _view.nearClip > 0f) { _cam.nearClipPlane = _view.nearClip; _cam.farClipPlane = _view.farClip; }

            _cubeP1 = Cube("QA P1", mat, new Color(0.2f, 0.85f, 0.3f), _view.cubeScale);
            _cubeP2 = Cube("QA P2", mat, new Color(0.25f, 0.45f, 1f), _view.cubeScale);
            _shownP1 = ToWorld(QaConfig.StartPos(QaConfig.P1));
            _shownP2 = ToWorld(QaConfig.StartPos(QaConfig.P2));
            Log($"view: camera {_view.sourceCamera} euler {_view.cameraEuler} fov {_view.fieldOfView} dist {_view.distance:F3}; cube y {_cubeY} scale {_view.cubeScale}; map renderers {_view.mapRendererCount}");
        }

        void ViewFail(string m) { _viewError = (_viewError.Length > 0 ? _viewError + "; " : "") + m; Debug.LogError("[GwLocalQa.Client] VIEW FAIL " + m); }

        static Transform Cube(string name, Material shared, Color color, Vector3 scale)
        {
            var g = GameObject.CreatePrimitive(PrimitiveType.Cube);
            g.name = name;
            Destroy(g.GetComponent<Collider>());
            var m = new Material(shared) { name = name };
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", color);
            m.color = color;
            g.GetComponent<Renderer>().sharedMaterial = m;
            g.transform.localScale = scale;
            return g.transform;
        }

        Vector3 ToWorld(Vector2 p) => new Vector3(p.x, _cubeY, p.y);

        void Render()
        {
            if (_buffer.Count > 0)
            {
                // Interpolate between received authoritative snapshots, rendered InterpDelay in the past.
                float t = Now - InterpDelay;
                Snap a = _buffer[0], b = a;
                if (t >= _buffer[_buffer.Count - 1].T) a = b = _buffer[_buffer.Count - 1];
                else
                    for (int i = 0; i < _buffer.Count - 1; i++)
                        if (_buffer[i].T <= t && _buffer[i + 1].T > t) { a = _buffer[i]; b = _buffer[i + 1]; break; }
                float k = b.T > a.T ? Mathf.Clamp01((t - a.T) / (b.T - a.T)) : 1f;
                _shownP1 = ToWorld(Vector2.Lerp(a.P1, b.P1, k));
                _shownP2 = ToWorld(Vector2.Lerp(a.P2, b.P2, k));
            }
            if (_cam == null || _cubeP1 == null) return;
            _cubeP1.position = _shownP1;
            _cubeP2.position = _shownP2;
            var own = _isP1 ? _shownP1 : _shownP2;
            _cam.transform.position = own - _cam.transform.forward * _view.distance; // inherited Stage1 view, centred on own cube
        }

        void OnGUI()
        {
            if (_headless) return;
            GUI.color = Color.yellow;
            GUI.Label(new Rect(10, 6, 940, 22), QaConfig.Banner);
            GUI.Label(new Rect(Screen.width - 150, 6, 140, 22), "Stage1 LOCAL QA");
            GUI.color = Color.white;
            if (_viewError.Length > 0) { GUI.color = new Color(1f, 0.4f, 0.4f); GUI.Label(new Rect(10, 108, 940, 40), "VIEW ERROR: " + _viewError); GUI.color = Color.white; }

            string state = BattleClient.IsClosing ? "closing" : BattleClient.IsActive ? (NetworkClient.isConnected ? "connected" : "connecting") : "disconnected";
            string battle = BattleClient.IsBattleActive ? "ACTIVE" : _r.battleEnded > 0 && !BattleClient.IsActive ? "ENDED" : "waiting";
            GUI.Label(new Rect(10, 28, 940, 22), $"You: {(_isP1 ? "P1 (green)" : "P2 (blue)")}   Connection: {state}   Joined: {_accepted}   Battle: {battle}");
            GUI.Label(new Rect(10, 48, 940, 22), _hasSnap
                ? $"Tick {_latest.Tick}   P1 ({_latest.P1.x:F2}, {_latest.P1.y:F2})   P2 ({_latest.P2.x:F2}, {_latest.P2.y:F2})   connected mask {_latest.ConnectedMask}   server active {_latest.Active}"
                : "No authoritative snapshot yet");
            GUI.Label(new Rect(10, 68, 940, 22), InputAllowed ? "Input: WASD (camera relative)" : "Input: disabled (needs both players + active battle)" + (Keyboard.current == null ? "  [no keyboard device]" : ""));
            if (_lastError.Length > 0) { GUI.color = new Color(1f, 0.5f, 0.5f); GUI.Label(new Rect(10, 88, 940, 22), _lastError); GUI.color = Color.white; }

            float y = Screen.height - 40;
            if (GUI.Button(new Rect(10, y, 110, 28), "Reconnect"))
            {
                if (BattleClient.IsActive) { if (!BattleClient.IsClosing) BattleClient.Disconnect(); _lastError = "closing; press Reconnect again after Closed"; }
                else _connectRequested = true;
            }
            GUI.enabled = BattleClient.IsActive && !BattleClient.IsClosing;
            if (GUI.Button(new Rect(130, y, 110, 28), "Disconnect")) BattleClient.Disconnect();
            GUI.enabled = _isP1 && InputAllowed;
            if (_isP1 && GUI.Button(new Rect(250, y, 130, 28), "End test (P1)")) NetworkClient.Send(new QaEndTestRequest());
            GUI.enabled = true;
            if (GUI.Button(new Rect(390, y, 90, 28), "Exit (Esc)")) Application.Quit(0);

            if (_cam != null && _cubeP1 != null)
            {
                var up = Vector3.up * (_view.cubeScale.y * 0.5f + 0.3f);
                Label3D(_shownP1 + up, "P1");
                Label3D(_shownP2 + up, "P2");
            }
        }

        void Label3D(Vector3 world, string text)
        {
            var s = _cam.WorldToScreenPoint(world);
            if (s.z <= 0f) return;
            GUI.Label(new Rect(s.x - 15, Screen.height - s.y - 20, 40, 20), text);
        }

        // ------------------------------------------------------------------------------- smoke
        void SmokeUpdate()
        {
            if (_smokeDoneAt >= 0f && Now - _smokeDoneAt > 0.5f) { FinishSmoke(); return; }
            if (Now - _startedAt > SmokeTimeoutSec) { _r.timedOut = true; Fail("client smoke timeout"); FinishSmoke(); }
        }

        void FinishSmoke()
        {
            if (_finished) return;
            _finished = true;
            if (BattleClient.IsActive && !BattleClient.IsClosing) BattleClient.Disconnect();
            void Expect(bool ok, string what) { if (!ok) _r.failures.Add(what); }
            Expect(_r.joinAccepted == 1, "joinAccepted expected 1, got " + _r.joinAccepted);
            Expect(_r.battleStarted == 1, "battleStarted expected 1, got " + _r.battleStarted);
            Expect(_r.battleEnded == 1, "battleEnded expected 1, got " + _r.battleEnded);
            Expect(_r.closed == 1, "closed expected 1, got " + _r.closed);
            Expect(!_r.isActiveAfterClosed, "BattleClient.IsActive true after Closed");
            Expect(_r.captured && _r.captureTick == QaConfig.SmokeFreezeTick, "tick " + QaConfig.SmokeFreezeTick + " snapshot not captured");
            Expect(_r.inputsSent > 0, "no inputs sent");
            Expect(_r.joinOther == 0, "non-accepted join results " + _r.joinOther);
            Expect(!_r.serverActiveSeenOnClient, "NetworkServer.active observed in client process");
            _r.pass = _r.failures.Count == 0;
            try
            {
                var dir = string.IsNullOrEmpty(_logDir) ? Application.persistentDataPath : _logDir;
                File.WriteAllText(Path.Combine(dir, _r.role + ".result.json"), JsonUtility.ToJson(_r, true));
            }
            catch (Exception e) { Debug.LogError("[GwLocalQa.Client] report write failed: " + e); _r.pass = false; }
            Log("smoke finished pass=" + _r.pass);
            Application.Quit(_r.pass ? 0 : 1);
        }

        void Event(string e) { _r.events.Add($"{Now - _startedAt:F2} {e}"); Log(e); }
        void Fail(string f) { _r.failures.Add(f); Log("FAIL " + f); }
        static void Log(string m) => Debug.Log("[GwLocalQa.Client] " + m);
    }
}
