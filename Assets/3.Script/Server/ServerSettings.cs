using System;
using System.Collections.Generic;
using N3.Shared.Network;

namespace N3.Server
{
    /// <summary>
    /// 전투 서버 설정. 설정 파일 없이 환경 변수만 읽습니다 (Docker 컨테이너 환경 변수).
    /// 이름은 N3_Server docker-compose와 같습니다. 설계: N3_Server/docs/BATTLE_SERVER_DESIGN.md 4.3
    /// </summary>
    public sealed class ServerSettings
    {
        public string MainServerUrl { get; private set; }
        public string InternalApiKey { get; private set; }
        public ushort Port { get; private set; } = BattleNetwork.DefaultPort;
        public int RoomWarn { get; private set; } = 10;

        // 끊김 임시 규칙 (기획 확정 전). 설계 5.4
        public float ReconnectWaitSeconds { get; } = 5f;
        public int ReconnectLimit { get; } = 3;

        /// <summary>환경 변수를 읽습니다. 필수 값이 없거나 형식이 틀리면 모든 문제를 모아 예외를 냅니다.</summary>
        public static ServerSettings FromEnvironment() => From(Environment.GetEnvironmentVariable);

        public static ServerSettings From(Func<string, string> read)
        {
            var errors = new List<string>();
            var settings = new ServerSettings
            {
                MainServerUrl = read("MAIN_SERVER_URL")?.TrimEnd('/'),
                InternalApiKey = read("INTERNAL_API_KEY"),
            };
            if (!Uri.TryCreate(settings.MainServerUrl, UriKind.Absolute, out var uri)
                || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
            {
                errors.Add($"MAIN_SERVER_URL이 http(s) 주소가 아닙니다: '{settings.MainServerUrl}'");
            }
            // 값은 로그에 남기지 않습니다.
            if (string.IsNullOrEmpty(settings.InternalApiKey)) errors.Add("INTERNAL_API_KEY가 비어 있습니다.");

            var port = read("BATTLE_PORT");
            if (!string.IsNullOrEmpty(port))
            {
                if (ushort.TryParse(port, out var value) && value > 0) settings.Port = value;
                else errors.Add($"BATTLE_PORT는 1~65535여야 합니다: '{port}'");
            }
            var warn = read("BATTLE_ROOM_WARN");
            if (!string.IsNullOrEmpty(warn))
            {
                if (int.TryParse(warn, out var value) && value > 0) settings.RoomWarn = value;
                else errors.Add($"BATTLE_ROOM_WARN은 1 이상의 정수여야 합니다: '{warn}'");
            }

            if (errors.Count > 0) throw new InvalidOperationException("전투 서버 설정 오류\n" + string.Join("\n", errors));
            return settings;
        }

        public override string ToString() =>
            $"메인 서버 {MainServerUrl}, 포트 {Port}/udp, 방 경고 기준 {RoomWarn}, 재접속 대기 {ReconnectWaitSeconds}초·{ReconnectLimit}회";
    }
}
