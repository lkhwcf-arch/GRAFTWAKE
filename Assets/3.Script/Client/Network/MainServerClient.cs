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
    /// 클라이언트 → 메인 서버 어댑터. Protobuf 메시지를 HTTP POST로 보내고 응답을 Protobuf로 돌려줍니다.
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

        public static async Task<TResponse> PostAsync<TResponse>(string path, IMessage request)
            where TResponse : IMessage<TResponse>, new()
        {
            var content = new ByteArrayContent(request.ToByteArray());
            content.Headers.ContentType = new MediaTypeHeaderValue("application/x-protobuf");
            try
            {
                using var response = await Http.PostAsync(path, content);
                if (!response.IsSuccessStatusCode) throw new MainServerException((int)response.StatusCode);
                var body = await response.Content.ReadAsByteArrayAsync();
                return new MessageParser<TResponse>(() => new TResponse()).ParseFrom(body);
            }
            catch (Exception e) when (e is HttpRequestException || e is TaskCanceledException)
            {
                throw new MainServerException(0, e);
            }
        }
    }
}
