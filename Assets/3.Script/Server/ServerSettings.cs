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
        /// <summary>입장권 확인 공개키 (key_id → Ed25519 공개키 32바이트). BATTLE_TICKET_PUBLIC_KEYS="id:base64[,id:base64]"</summary>
        public IReadOnlyDictionary<string, byte[]> TicketPublicKeys { get; private set; } = new Dictionary<string, byte[]>();
        public ushort Port { get; private set; } = BattleNetwork.DefaultPort;
        /// <summary>메인 서버가 전투 정보를 밀어 넣는 내부 HTTP 포트 (BATTLE_SETUP_PORT, 기본 7780). 외부에 열지 않습니다</summary>
        public ushort SetupPort { get; private set; } = 7780;
        /// <summary>내부 HTTP 를 받을 주소 (BATTLE_SETUP_HOST, 기본 + = 모든 주소). Windows 에서 직접 실행하면 localhost</summary>
        public string SetupHost { get; private set; } = "+";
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
            settings.TicketPublicKeys = ParsePublicKeys(read("BATTLE_TICKET_PUBLIC_KEYS"), errors);

            var port = read("BATTLE_PORT");
            if (!string.IsNullOrEmpty(port))
            {
                if (ushort.TryParse(port, out var value) && value > 0) settings.Port = value;
                else errors.Add($"BATTLE_PORT는 1~65535여야 합니다: '{port}'");
            }
            var setupPort = read("BATTLE_SETUP_PORT");
            if (!string.IsNullOrEmpty(setupPort))
            {
                if (ushort.TryParse(setupPort, out var value) && value > 0) settings.SetupPort = value;
                else errors.Add($"BATTLE_SETUP_PORT는 1~65535여야 합니다: '{setupPort}'");
            }
            var setupHost = read("BATTLE_SETUP_HOST");
            if (!string.IsNullOrWhiteSpace(setupHost)) settings.SetupHost = setupHost.Trim();
            var warn = read("BATTLE_ROOM_WARN");
            if (!string.IsNullOrEmpty(warn))
            {
                if (int.TryParse(warn, out var value) && value > 0) settings.RoomWarn = value;
                else errors.Add($"BATTLE_ROOM_WARN은 1 이상의 정수여야 합니다: '{warn}'");
            }

            if (errors.Count > 0) throw new InvalidOperationException("전투 서버 설정 오류\n" + string.Join("\n", errors));
            return settings;
        }

        static Dictionary<string, byte[]> ParsePublicKeys(string value, List<string> errors)
        {
            var keys = new Dictionary<string, byte[]>();
            if (string.IsNullOrWhiteSpace(value))
            {
                errors.Add("BATTLE_TICKET_PUBLIC_KEYS가 비어 있습니다 (N3_Server: npm run keys:battle-ticket).");
                return keys;
            }
            foreach (var entry in value.Split(','))
            {
                var parts = entry.Trim().Split(':');
                byte[] key = null;
                if (parts.Length == 2 && parts[0].Length > 0)
                {
                    try { key = Convert.FromBase64String(parts[1]); }
                    catch (FormatException) { }
                }
                if (key == null || key.Length != 32) errors.Add($"BATTLE_TICKET_PUBLIC_KEYS 항목 형식이 틀립니다 (<key_id>:<32바이트 base64>): '{parts[0]}'");
                else keys[parts[0]] = key;
            }
            return keys;
        }

        public override string ToString() =>
            $"메인 서버 {MainServerUrl}, 입장권 키 {string.Join("/", TicketPublicKeys.Keys)}, 포트 {Port}/udp, 전투 정보 받는 포트 {SetupHost}:{SetupPort}/tcp, 방 경고 기준 {RoomWarn}, 재접속 대기 {ReconnectWaitSeconds}초·{ReconnectLimit}회";
    }
}
