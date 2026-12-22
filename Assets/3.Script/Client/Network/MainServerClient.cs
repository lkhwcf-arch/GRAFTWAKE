using System;
using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Threading.Tasks;
using Google.Protobuf;
using N3.Shared.Config;
using UnityEngine;

namespace N3.Client.Network
{
    /// <summary>메인 서버 호출이 실패한 종류. 화면 문구는 NetworkText.Of가 이 값으로 고릅니다.</summary>
    public enum MainServerErrorKind
    {
        /// <summary>연결 실패·응답 제한 시간 초과·본문을 받다 끊김 (StatusCode 0)</summary>
        Connection,
        /// <summary>서버가 2xx가 아닌 코드로 답함 (StatusCode에 코드)</summary>
        Http,
        /// <summary>200은 왔지만 본문을 Protobuf로 읽을 수 없음 (서버·클라이언트 proto 버전 불일치 등)</summary>
        InvalidResponse,
    }

    /// <summary>메인 서버 호출 실패. 전송 중 생길 수 있는 예외는 모두 이 하나로 바뀌어 나옵니다.</summary>
    public sealed class MainServerException : Exception
    {
        public MainServerErrorKind Kind { get; }
        /// <summary>HTTP 코드. Http일 때만 0이 아닙니다.</summary>
        public int StatusCode { get; }
        public bool IsConnectionFailure => Kind == MainServerErrorKind.Connection;

        public MainServerException(MainServerErrorKind kind, int statusCode = 0, Exception inner = null)
            : base(kind == MainServerErrorKind.Http ? $"HTTP {statusCode}" : kind.ToString(), inner)
        {
            Kind = kind;
            StatusCode = statusCode;
        }
    }

    /// <summary>
    /// 클라이언트 → 메인 서버 어댑터. Protobuf 메시지를 HTTP(GET·POST)로 보내고 응답을 Protobuf로 돌려줍니다.
    /// 주소는 접속 설정(NetworkProfile.main_server_url). http 주소도 쓰기 위해 UnityWebRequest 대신 HttpClient를 씁니다.
    ///
    /// 전역(static)인 이유: HttpClient는 앱에 하나를 만들어 같이 써야 연결을 재사용합니다 (요청마다 만들면 소켓이 쌓임).
    /// 대신 수명은 직접 끊습니다. 에디터는 Play마다 스크립트를 다시 읽지 않으므로(Enter Play Mode 설정)
    /// Play를 시작할 때 이전 연결·토큰을 버립니다. 그래야 에디터 접속 메뉴(local·team)를 바꾼 뒤 새 주소로 붙습니다.
    /// </summary>
    public static class MainServerClient
    {
        const string ContentType = "application/x-protobuf";
        static HttpClient _http;
        static string _accessToken;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics()
        {
            _http?.Dispose();
            _http = null;
            _accessToken = null;
        }

        static HttpClient Http => _http ??= new HttpClient
        {
            BaseAddress = new Uri(NetworkProfiles.LoadActive().MainServerUrl.TrimEnd('/') + "/"),
            Timeout = TimeSpan.FromSeconds(10),
        };

        /// <summary>로그인으로 받은 액세스 토큰이 있는지 (오프라인 로그인은 없음).</summary>
        public static bool HasAccessToken => !string.IsNullOrEmpty(_accessToken);

        /// <summary>
        /// 이후 모든 요청에 Authorization: Bearer 로 붙일 토큰. null이면 붙이지 않습니다.
        /// 메모리에만 두며 저장하지 않습니다. 로그인(AuthApi)과 로그아웃(PlayerSession.SignOut)만 바꿉니다.
        /// </summary>
        internal static void SetAccessToken(string token) => _accessToken = token;

        /// <summary>POST 후 응답 본문을 TResponse로 읽습니다. request가 null이면 본문 없이 보냅니다.</summary>
        public static async Task<TResponse> PostAsync<TResponse>(string path, IMessage request = null)
            where TResponse : IMessage<TResponse>, new()
            => Parse<TResponse>(await SendAsync(HttpMethod.Post, path, request));

        /// <summary>응답 본문이 없는 POST (예: 204). request가 null이면 본문 없이 보냅니다.</summary>
        public static Task PostAsync(string path, IMessage request = null) => SendAsync(HttpMethod.Post, path, request);

        public static async Task<TResponse> GetAsync<TResponse>(string path)
            where TResponse : IMessage<TResponse>, new()
            => Parse<TResponse>(await SendAsync(HttpMethod.Get, path, null));

        static async Task<byte[]> SendAsync(HttpMethod method, string path, IMessage body)
        {
            using var request = new HttpRequestMessage(method, path) { Content = Body(body) };
            if (HasAccessToken) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _accessToken);
            try
            {
                using var response = await Http.SendAsync(request);
                if (!response.IsSuccessStatusCode)
                    throw new MainServerException(MainServerErrorKind.Http, (int)response.StatusCode);
                return await response.Content.ReadAsByteArrayAsync();
            }
            // 응답 제한 시간 초과는 TaskCanceledException, 본문을 받다 끊기면 IOException입니다.
            catch (Exception e) when (e is HttpRequestException || e is OperationCanceledException || e is IOException)
            {
                throw new MainServerException(MainServerErrorKind.Connection, 0, e);
            }
        }

        static ByteArrayContent Body(IMessage request)
        {
            if (request == null) return null;
            var content = new ByteArrayContent(request.ToByteArray());
            content.Headers.ContentType = new MediaTypeHeaderValue(ContentType);
            return content;
        }

        static T Parse<T>(byte[] body) where T : IMessage<T>, new()
        {
            try
            {
                return Parsers<T>.Instance.ParseFrom(body);
            }
            catch (InvalidProtocolBufferException e)
            {
                throw new MainServerException(MainServerErrorKind.InvalidResponse, 0, e);
            }
        }

        // 메시지 형식마다 읽기 도구를 한 번만 만듭니다 (요청마다 새로 만들지 않음). 상태가 없어 Play 사이에 남아도 됩니다.
        static class Parsers<T> where T : IMessage<T>, new()
        {
            public static readonly MessageParser<T> Instance = new MessageParser<T>(() => new T());
        }
    }
}
