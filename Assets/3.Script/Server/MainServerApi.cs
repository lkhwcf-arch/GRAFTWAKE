using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Threading;
using System.Threading.Tasks;
using Google.Protobuf;
using N3.Protocol.V1;
using UnityEngine;

namespace N3.Server
{
    public enum SetupStatus { Ok, NotFound, Failed }

    /// <summary>방별 생존 신호 전송 간격과 중복 요청을 관리합니다. 시간은 소유자가 주입합니다.</summary>
    public sealed class BattlePresenceSchedule
    {
        const double IntervalSeconds = 2;
        double _nextAt;
        bool _sending, _stopped;
        BattlePresencePhase _lastAttempt;

        public bool TryBegin(double now, BattlePresencePhase phase)
        {
            if (_stopped || _sending || (phase == _lastAttempt && now < _nextAt)) return false;
            _sending = true;
            _lastAttempt = phase;
            return true;
        }

        public void Complete(double now)
        {
            _sending = false;
            _nextAt = now + IntervalSeconds;
        }

        public void Stop() => _stopped = true;
    }

    /// <summary>
    /// 메인 서버 내부 API(/internal/battles/*) 호출. 본문은 Protobuf, 헤더 x-internal-key.
    /// 응답 코드별 동작은 설계 5.2를 따릅니다.
    /// UnityWebRequest 대신 HttpClient를 씁니다: 컨테이너 안의 http://server:3001(메인 서버 내부 포트) 호출이 Unity의 HTTP 차단 설정과 무관하게 동작합니다.
    /// </summary>
    public sealed class MainServerApi : IDisposable
    {
        const string ContentType = "application/x-protobuf";
        static readonly int[] SetupRetryDelaysMs = { 500, 1000 };
        // 전투 결과: 한 번에 1초씩 최대 3회(약 3초) 기다리고, 그래도 응답이 없으면 포기합니다 (방은 호출한 쪽이 해제).
        public const int ResultAttempts = 3;
        static readonly TimeSpan ResultAttemptTimeout = TimeSpan.FromSeconds(1);

        readonly HttpClient _http;

        public MainServerApi(ServerSettings settings)
        {
            _http = new HttpClient { BaseAddress = new Uri(settings.MainServerUrl + "/"), Timeout = TimeSpan.FromSeconds(10) };
            _http.DefaultRequestHeaders.Add("x-internal-key", settings.InternalApiKey);
        }

        /// <summary>방 준비·실제 게임 진행 상태를 보고합니다. 1초 제한, 다음 Tick 주기에 재시도합니다.</summary>
        public async Task<(HttpStatusCode Code, ErrorCode Error)> ReportPresenceAsync(string roomId, BattlePresencePhase phase)
        {
            try
            {
                var (code, body) = await PostAsync("internal/battles/presence",
                    new BattlePresence { RoomId = roomId, Phase = phase }, TimeSpan.FromSeconds(1));
                var error = ErrorCode.Unspecified;
                if (body != null && body.Length > 0)
                {
                    try { error = ErrorResponse.Parser.ParseFrom(body).Code; }
                    catch (InvalidProtocolBufferException) { /* 읽을 수 없는 404는 구버전 호환으로 처리합니다. */ }
                }
                return (code, error);
            }
            catch (Exception e)
            {
                // 본문 읽기·종료 중 Dispose 등도 생존 신호 루프를 영구 중단시키지 않습니다.
                Debug.LogWarning($"[MainServerApi] 전투 생존 신호 실패: 방 {roomId}, {e.Message}");
                return (0, ErrorCode.Unspecified);
            }
        }

        /// <summary>
        /// 예비 경로: 밀어 넣기를 받지 못한 방(전투 서버 재시작 등)의 전투 정보를 가져옵니다. 연결 실패·5xx·읽을 수 없는 응답은 짧게 재시도합니다.
        /// 내용 확인(해시·명단·시드)은 호출하는 쪽(BattleServer)이 BattleSetupCheck로 합니다.
        /// </summary>
        public Task<(SetupStatus Status, BattleSetup Setup)> FetchSetupAsync(string roomId) =>
            FetchAsync("internal/battles/setup", new BattleSetupRequest { RoomId = roomId }, BattleSetup.Parser, null, "전투 준비 정보", roomId);

        /// <summary>
        /// 씬 전환: 다음 스테이지의 맵 전부(예: stage_02_01 ~ stage_02_마지막)를 가져옵니다. stageId 는 지금 스테이지의 StageMaps.NextStageId (비어 있으면 마지막 스테이지라 부르지 않음).
        /// 해시·map_id 확인(BattleSetupCheck.FindStageError)까지 마친 것만 Ok 로 돌려주고, 손상됐으면 연결 실패와 같이 다시 가져옵니다.
        /// </summary>
        public Task<(SetupStatus Status, StageMaps Stage)> FetchStageAsync(string roomId, string stageId) =>
            FetchAsync("internal/battles/stage", new BattleStageRequest { RoomId = roomId, StageId = stageId }, StageMaps.Parser,
                stage => stage.StageId != stageId ? $"요청한 스테이지({stageId})와 다름 ({stage.StageId})" : BattleSetupCheck.FindStageError(stage),
                $"스테이지 {stageId} 맵", roomId);

        // check: 받은 내용 확인. 문제가 있으면 이유를 돌려주고, 그러면 다시 가져옵니다 (null 이면 확인하지 않음)
        async Task<(SetupStatus Status, T Value)> FetchAsync<T>(string path, IMessage request, MessageParser<T> parser, Func<T, string> check, string label, string roomId)
            where T : class, IMessage<T>
        {
            for (var attempt = 0; ; attempt++)
            {
                var (code, body) = await PostAsync(path, request);
                if (code == HttpStatusCode.OK)
                {
                    string problem;
                    try
                    {
                        var value = parser.ParseFrom(body);
                        problem = check?.Invoke(value);
                        if (problem == null) return (SetupStatus.Ok, value);
                    }
                    catch (InvalidProtocolBufferException e)
                    {
                        problem = e.Message;
                    }
                    // 응답이 잘렸거나 손상됨: 연결 문제와 같이 재시도합니다
                    Debug.LogWarning($"[MainServerApi] {label} 응답을 쓸 수 없습니다: 방 {roomId}, {problem}");
                    if (attempt >= SetupRetryDelaysMs.Length) return (SetupStatus.Failed, null);
                    await Task.Delay(SetupRetryDelaysMs[attempt]);
                    continue;
                }
                if (code == HttpStatusCode.NotFound) return (SetupStatus.NotFound, null);
                if (code == HttpStatusCode.Unauthorized)
                {
                    Debug.LogError("[MainServerApi] 내부 키가 메인 서버와 다릅니다 (401). INTERNAL_API_KEY를 확인하세요.");
                    return (SetupStatus.Failed, null);
                }
                if (!IsRetryable(code) || attempt >= SetupRetryDelaysMs.Length)
                {
                    Debug.LogError($"[MainServerApi] {label} 조회 실패: 방 {roomId}, 응답 {Describe(code)}");
                    return (SetupStatus.Failed, null);
                }
                await Task.Delay(SetupRetryDelaysMs[attempt]);
            }
        }

        /// <summary>
        /// 전투 결과를 보고합니다. 메인 서버가 응답(204·409·404 등)하면 그 결과로 끝내고,
        /// 응답이 없거나 5xx면 1초 제한으로 최대 3회 보냅니다. 같은 결과 재전송은 메인 서버가 204로 처리합니다.
        /// </summary>
        public async Task<bool> ReportResultAsync(string roomId, IEnumerable<string> winnerIds)
        {
            var result = new BattleResult { RoomId = roomId };
            result.WinnerIds.AddRange(winnerIds);
            var code = await PostWithAttemptsAsync("internal/battles/result", result, "전투 결과 보고", roomId);
            if (code == HttpStatusCode.NoContent) return true;
            if (code == HttpStatusCode.Conflict)
            {
                Debug.LogError($"[MainServerApi] 방 {roomId}에 이미 다른 결과가 저장되어 있습니다 (409).");
                return false;
            }
            if (code == HttpStatusCode.NotFound)
            {
                Debug.LogError($"[MainServerApi] 방 {roomId}가 메인 서버에 없습니다 (404, 시작 후 1시간 경과 등).");
                return false;
            }
            Debug.LogError($"[MainServerApi] 전투 결과 보고 실패: 방 {roomId}, 응답 {Describe(code)}");
            return false;
        }

        /// <summary>
        /// 전투 무산(맵 로드 실패, 전원 이탈)을 알려 메인 서버가 방을 지우게 합니다. 전적은 남지 않습니다 (협동 게임).
        /// 결과 보고와 같이 1초 제한으로 최대 3회 보냅니다. 이미 정리된 방도 메인 서버는 204로 답합니다.
        /// </summary>
        public async Task<bool> ReportAbortAsync(string roomId, BattleAbortReason reason, string detail)
        {
            var abort = new BattleAbort { RoomId = roomId, Reason = reason, Detail = detail ?? "" };
            var code = await PostWithAttemptsAsync("internal/battles/abort", abort, "전투 무산 보고", roomId);
            if (code == HttpStatusCode.NoContent) return true;
            Debug.LogError($"[MainServerApi] 전투 무산 보고 실패: 방 {roomId}, 응답 {Describe(code)}");
            return false;
        }

        /// <summary>1초 제한으로 최대 3회 보냅니다. 메인 서버가 응답하면(2xx·4xx) 그 코드로 끝내고, 응답 없음·5xx만 다시 보냅니다.</summary>
        async Task<HttpStatusCode> PostWithAttemptsAsync(string path, IMessage message, string label, string roomId)
        {
            for (var attempt = 1; ; attempt++)
            {
                var (code, _) = await PostAsync(path, message, ResultAttemptTimeout);
                if (!IsRetryable(code)) return code;
                Debug.LogWarning($"[MainServerApi] {label} 응답 없음 ({attempt}/{ResultAttempts}): 방 {roomId}, {Describe(code)}");
                if (attempt >= ResultAttempts) return code;
            }
        }

        // 연결 실패는 상태 코드 0으로 돌려줍니다.
        // timeout: 이 요청만의 응답 제한 (없으면 HttpClient 기본 10초).
        async Task<(HttpStatusCode Code, byte[] Body)> PostAsync(string path, IMessage message, TimeSpan? timeout = null)
        {
            using var cts = timeout is { } t ? new CancellationTokenSource(t) : new CancellationTokenSource();
            try
            {
                using var content = new ByteArrayContent(message.ToByteArray());
                content.Headers.ContentType = new MediaTypeHeaderValue(ContentType);
                using var response = await _http.PostAsync(path, content, cts.Token);
                return (response.StatusCode, await response.Content.ReadAsByteArrayAsync());
            }
            catch (Exception e) when (e is HttpRequestException || e is OperationCanceledException)
            {
                Debug.LogWarning($"[MainServerApi] {path} 연결 실패: {e.Message}");
                return (0, null);
            }
        }

        static bool IsRetryable(HttpStatusCode code) => code == 0 || (int)code >= 500;

        static string Describe(HttpStatusCode code) => code == 0 ? "연결 실패" : ((int)code).ToString();

        public void Dispose() => _http.Dispose();
    }
}
