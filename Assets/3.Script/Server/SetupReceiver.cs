using System;
using System.IO;
using System.Net;
using System.Text;
using System.Threading.Tasks;
using Google.Protobuf;
using N3.Protocol.V1;
using UnityEngine;

namespace N3.Server
{
    /// <summary>
    /// 메인 서버가 방 시작 때 전투 정보를 밀어 넣는 내부 HTTP 입구: POST /battles/setup (본문 BattleSetup, 응답 BattleSetupAck).
    /// 외부에 열지 않습니다 (Docker 네트워크 안에서 메인 서버만 부름). 헤더 x-internal-key 가 INTERNAL_API_KEY 와 같아야 합니다.
    ///
    /// 응답
    /// - 200 BattleSetupAck: 확인을 마치고 방을 준비함 (같은 내용 재전송도 200)
    /// - 400: 본문이 BattleSetup이 아니거나 확인 실패 (해시 불일치, 명단, 시드, 맵 읽기)
    /// - 401: 내부 키 없음/다름, 404: 다른 경로, 405: POST 아님, 409: 같은 방이 다른 내용으로 이미 진행 중, 413: 본문이 너무 큼
    /// - 500: 처리 중 예외, 503: 서버 종료 중
    /// 실제 확인·방 생성은 Unity 메인 스레드(BattleServer)에서 합니다.
    /// </summary>
    public sealed class SetupReceiver : IDisposable
    {
        public const string Path = "/battles/setup";
        const string ContentType = "application/x-protobuf";
        const int MaxBodyBytes = BattleSetupCheck.MaxMapBytes * 2 + 64 * 1024; // 첫 맵 + 스테이지 맵 묶음 + 플레이어·몬스터 정의

        readonly HttpListener _listener;
        readonly BattleServer _server;
        readonly byte[] _key;

        SetupReceiver(HttpListener listener, BattleServer server, string key)
        {
            _listener = listener;
            _server = server;
            _key = Encoding.UTF8.GetBytes(key);
        }

        /// <summary>시작에 실패하면 null (전투 서버는 계속 동작하고, 메인 서버에서 가져오는 예비 경로만 씁니다).</summary>
        public static SetupReceiver Start(ServerSettings settings, BattleServer server)
        {
            var prefix = $"http://{settings.SetupHost}:{settings.SetupPort}/";
            var listener = new HttpListener();
            listener.Prefixes.Add(prefix);
            try
            {
                listener.Start();
            }
            catch (Exception e) when (e is HttpListenerException || e is PlatformNotSupportedException || e is InvalidOperationException)
            {
                Debug.LogError($"[SetupReceiver] {prefix} 을 열 수 없습니다: {e.Message}. 밀어 넣기를 받을 수 없어 메인 서버 방 시작이 503이 됩니다 " +
                               "(Windows에서 직접 실행하면 BATTLE_SETUP_HOST=localhost).");
                listener.Close();
                return null;
            }
            var receiver = new SetupReceiver(listener, server, settings.InternalApiKey);
            _ = receiver.AcceptLoop();
            Debug.Log($"[SetupReceiver] 전투 정보 받는 곳: {prefix.TrimEnd('/')}{Path}");
            return receiver;
        }

        async Task AcceptLoop()
        {
            while (_listener.IsListening)
            {
                HttpListenerContext context;
                try
                {
                    context = await _listener.GetContextAsync();
                }
                catch (Exception e) when (e is HttpListenerException || e is ObjectDisposedException || e is InvalidOperationException)
                {
                    break; // 종료
                }
                _ = HandleAsync(context);
            }
        }

        async Task HandleAsync(HttpListenerContext context)
        {
            var request = context.Request;
            var remote = request.RemoteEndPoint?.Address?.ToString() ?? "?";
            try
            {
                if (request.Url.AbsolutePath != Path)
                {
                    Error(context, 404, ErrorCode.NotFound, "not found");
                    return;
                }
                if (request.HttpMethod != "POST")
                {
                    Error(context, 405, ErrorCode.BadRequest, "method not allowed");
                    return;
                }
                if (!KeyMatches(request.Headers["x-internal-key"]))
                {
                    // 키 값은 남기지 않습니다
                    Debug.LogWarning($"[SetupReceiver] 내부 키가 없거나 다른 요청을 거절했습니다 (401, {remote}).");
                    Error(context, 401, ErrorCode.Unauthorized, "unauthorized");
                    return;
                }
                if (request.ContentLength64 > MaxBodyBytes)
                {
                    Debug.LogWarning($"[SetupReceiver] 응답 413 (거절): 본문이 너무 큽니다 ({remote}).");
                    Error(context, 413, ErrorCode.BadRequest, "body too large");
                    return;
                }
                var body = await ReadBodyAsync(request.InputStream);
                if (body == null)
                {
                    Debug.LogWarning($"[SetupReceiver] 응답 413 (거절): 본문이 너무 큽니다 ({remote}).");
                    Error(context, 413, ErrorCode.BadRequest, "body too large");
                    return;
                }

                BattleSetup setup;
                try
                {
                    setup = BattleSetup.Parser.ParseFrom(body);
                }
                catch (InvalidProtocolBufferException)
                {
                    Debug.LogWarning($"[SetupReceiver] BattleSetup으로 읽을 수 없는 본문을 거절했습니다 (400, {body.Length}바이트).");
                    Error(context, 400, ErrorCode.BadRequest, "invalid BattleSetup");
                    return;
                }

                var result = await _server.RunOnMainThread(() => _server.AcceptSetup(setup));
                if (result.Ack != null)
                {
                    Send(context, 200, result.Ack);
                    Debug.Log($"[SetupReceiver] 응답 200 (확인 완료): 방 {setup.RoomId} #{setup.RoomNo}, ack sha256 {BattleServer.Hex(result.Ack.MapSha256, 8)}…");
                }
                else
                {
                    Error(context, result.Status, result.Status >= 500 ? ErrorCode.Internal : ErrorCode.BadRequest, result.Message);
                    Debug.LogWarning($"[SetupReceiver] 응답 {result.Status} (거절): 방 {setup.RoomId} #{setup.RoomNo}, {result.Message}. 메인 서버는 방을 WAITING으로 되돌립니다.");
                }
            }
            catch (Exception e)
            {
                Debug.LogError($"[SetupReceiver] 처리 중 오류 ({remote}): {e}");
                try { Error(context, 500, ErrorCode.Internal, "internal error"); }
                catch (Exception) { /* 이미 응답을 보냈거나 연결이 끊김 */ }
            }
        }

        static async Task<byte[]> ReadBodyAsync(Stream input)
        {
            using var buffer = new MemoryStream();
            var chunk = new byte[16 * 1024];
            int read;
            while ((read = await input.ReadAsync(chunk, 0, chunk.Length)) > 0)
            {
                buffer.Write(chunk, 0, read);
                if (buffer.Length > MaxBodyBytes) return null;
            }
            return buffer.ToArray();
        }

        // 길이·내용을 끝까지 비교합니다 (응답 시간으로 키를 추측하지 못하게)
        bool KeyMatches(string value)
        {
            if (string.IsNullOrEmpty(value)) return false;
            var given = Encoding.UTF8.GetBytes(value);
            var diff = given.Length ^ _key.Length;
            for (var i = 0; i < _key.Length; i++) diff |= _key[i] ^ (i < given.Length ? given[i] : 0);
            return diff == 0;
        }

        static void Error(HttpListenerContext context, int status, ErrorCode code, string message) =>
            Send(context, status, new ErrorResponse { Code = code, Message = message ?? "" });

        static void Send(HttpListenerContext context, int status, IMessage message)
        {
            var bytes = message.ToByteArray();
            var response = context.Response;
            response.StatusCode = status;
            response.ContentType = ContentType;
            response.ContentLength64 = bytes.Length;
            response.OutputStream.Write(bytes, 0, bytes.Length);
            response.Close();
        }

        public void Dispose()
        {
            try { _listener.Stop(); }
            catch (ObjectDisposedException) { }
            _listener.Close();
        }
    }
}
