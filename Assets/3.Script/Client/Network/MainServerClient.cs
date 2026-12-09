using System;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Threading.Tasks;
using Google.Protobuf;
using N3.Shared.Config;

namespace N3.Client.Network
{
    /// <summary>메인 서버 호출 실패. 연결 실패(타임아웃 포함)면 StatusCode가 0입니다. 화면 문구는 AuthText.Of(e).</summary>
    public sealed class MainServerException : Exception
    {
        public int StatusCode { get; }
        public bool IsConnectionFailure => StatusCode == 0;

        public MainServerException(int statusCode, Exception inner = null)
            : base(statusCode == 0 ? "connection failed" : $"HTTP {statusCode}", inner)
        {
            StatusCode = statusCode;
        }
    }

    /// <summary>
    /// 클라이언트 → 메인 서버 어댑터. Protobuf 메시지를 HTTP(GET·POST)로 보내고 응답을 Protobuf로 돌려줍니다.
    /// 주소는 접속 설정(NetworkProfile.main_server_url). http 주소도 쓰기 위해 UnityWebRequest 대신 HttpClient를 씁니다.
    /// </summary>
    public static class MainServerClient
    {
        static HttpClient _http;

        static HttpClient Http => _http ??= new HttpClient
        {
            BaseAddress = new Uri(NetworkProfiles.LoadActive().MainServerUrl.TrimEnd('/') + "/"),
            Timeout = TimeSpan.FromSeconds(10),
        };

        /// <summary>POST 후 응답 본문을 TResponse로 읽습니다.</summary>
        public static async Task<TResponse> PostAsync<TResponse>(string path, IMessage request)
            where TResponse : IMessage<TResponse>, new()
            => Parse<TResponse>(await SendAsync(new HttpRequestMessage(HttpMethod.Post, path) { Content = Body(request) }));

        /// <summary>응답 본문이 없는 POST (예: 204)</summary>
        public static Task PostAsync(string path, IMessage request)
            => SendAsync(new HttpRequestMessage(HttpMethod.Post, path) { Content = Body(request) });

        public static async Task<TResponse> GetAsync<TResponse>(string path)
            where TResponse : IMessage<TResponse>, new()
            => Parse<TResponse>(await SendAsync(new HttpRequestMessage(HttpMethod.Get, path)));

        static async Task<byte[]> SendAsync(HttpRequestMessage request)
        {
            try
            {
                using (request)
                using (var response = await Http.SendAsync(request))
                {
                    if (!response.IsSuccessStatusCode) throw new MainServerException((int)response.StatusCode);
                    return await response.Content.ReadAsByteArrayAsync();
                }
            }
            catch (Exception e) when (e is HttpRequestException || e is TaskCanceledException)
            {
                throw new MainServerException(0, e);
            }
        }

        static ByteArrayContent Body(IMessage request)
        {
            var content = new ByteArrayContent(request.ToByteArray());
            content.Headers.ContentType = new MediaTypeHeaderValue("application/x-protobuf");
            return content;
        }

        static T Parse<T>(byte[] body) where T : IMessage<T>, new() => new MessageParser<T>(() => new T()).ParseFrom(body);
    }
}
