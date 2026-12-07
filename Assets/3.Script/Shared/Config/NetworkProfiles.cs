using System;
using System.Collections.Generic;
using System.IO;
using N3.Protocol.V1;
using N3.Shared.Content;

namespace N3.Shared.Config
{
    /// <summary>
    /// 클라이언트 접속 설정(NetworkProfile)을 읽고 검사합니다.
    /// 원본: Content/n3.v1.NetworkProfile/&lt;이름&gt;.json. 어떤 이름을 쓸지는 빌드 정보(AppBuild)가 정합니다.
    /// 빌드 스크립트도 같은 검사를 써서 잘못된 설정으로 빌드되지 않게 합니다.
    /// </summary>
    public static class NetworkProfiles
    {
        public const string Local = "local";
        public const string Cloud = "cloud";
        /// <summary>다른 작업자가 개발자 PC의 로컬 Docker로 접속하는 팀 테스트용</summary>
        public const string Team = "team";
        public static readonly string[] Names = { Local, Team, Cloud };

        /// <summary>이 빌드가 접속할 서버 설정</summary>
        public static NetworkProfile LoadActive() => Load(AppBuild.Info.NetworkProfile);

        public static NetworkProfile Load(string name)
        {
            if (Array.IndexOf(Names, name) < 0)
            {
                throw new InvalidDataException($"접속 설정 이름은 {string.Join(", ", Names)} 중 하나입니다: '{name}'");
            }
            var profile = ContentStore.Load<NetworkProfile>(name);
            var errors = Validate(name, profile);
            if (errors.Count > 0)
            {
                throw new InvalidDataException($"접속 설정 '{name}'이 올바르지 않습니다.\n" + string.Join("\n", errors));
            }
            return profile;
        }

        public static List<string> Validate(string name, NetworkProfile profile)
        {
            var errors = new List<string>();
            if (!Uri.TryCreate(profile.MainServerUrl, UriKind.Absolute, out var uri)
                || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
            {
                errors.Add($"mainServerUrl이 http(s) 주소가 아닙니다: '{profile.MainServerUrl}'");
            }
            else if (name == Cloud && uri.Scheme != Uri.UriSchemeHttps)
            {
                errors.Add("cloud의 mainServerUrl은 https:// 주소여야 합니다.");
            }
            if (string.IsNullOrWhiteSpace(profile.BattleServerHost))
            {
                errors.Add("battleServerHost가 비어 있습니다.");
            }
            if (profile.BattleServerPort == 0 || profile.BattleServerPort > 65535)
            {
                errors.Add($"battleServerPort는 1~65535여야 합니다: {profile.BattleServerPort}");
            }
            return errors;
        }
    }
}
