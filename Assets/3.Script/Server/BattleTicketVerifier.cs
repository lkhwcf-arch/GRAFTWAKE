using System;
using System.Collections.Generic;
using Google.Protobuf;
using Mirror.BouncyCastle.Crypto.Parameters;
using Mirror.BouncyCastle.Crypto.Signers;
using N3.Protocol.V1;

namespace N3.Server
{
    /// <summary>
    /// 전투 입장권 확인 (N3_Server proto/n3/v1/ticket.proto). 메인 서버 공개키로 서명을 확인한 뒤 용도·만료·1회용을 봅니다.
    /// 공개키만 가지므로 이 서버가 털려도 입장권을 만들 수 없습니다. Ed25519는 Mirror에 포함된 BouncyCastle을 씁니다.
    /// 메인 서버 스레드(Mirror 핸들러)에서만 호출합니다.
    /// </summary>
    public sealed class BattleTicketVerifier
    {
        public const string Audience = "n3-battle";
        // 서버 사이 시계 차이 허용
        const long ClockSkewMs = 30_000;
        // 발급~만료 간격 상한. 메인 서버는 60초로 발급합니다
        const long MaxLifetimeMs = 5 * 60_000;
        const int SignatureBytes = 64;

        readonly Dictionary<string, Ed25519PublicKeyParameters> _keys = new();
        // 사용한 입장권 ticket_id → 기억할 시각 (만료 + 시계 차이). 지나면 지웁니다
        readonly Dictionary<string, long> _used = new();
        readonly Func<long> _now;

        public BattleTicketVerifier(IReadOnlyDictionary<string, byte[]> publicKeys, Func<long> now = null)
        {
            foreach (var pair in publicKeys) _keys[pair.Key] = new Ed25519PublicKeyParameters(pair.Value, 0);
            _now = now ?? (() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        }

        /// <summary>맞으면 payload(방, 플레이어)를 돌려줍니다. 틀리면 reason에 이유 (로그용, 클라이언트에는 보내지 않음).</summary>
        public bool TryVerify(BattleTicket ticket, out BattleTicketPayload payload, out string reason)
        {
            payload = null;
            if (ticket == null || ticket.Payload.IsEmpty) return Fail("입장권 없음", out reason);
            if (!_keys.TryGetValue(ticket.KeyId, out var key)) return Fail("알 수 없는 key_id", out reason);
            if (ticket.Signature.Length != SignatureBytes) return Fail("서명 길이가 틀림", out reason);

            var bytes = ticket.Payload.ToByteArray();
            var signer = new Ed25519Signer();
            signer.Init(false, key);
            signer.BlockUpdate(bytes, 0, bytes.Length);
            if (!signer.VerifySignature(ticket.Signature.ToByteArray())) return Fail("서명이 틀림", out reason);

            // 서명이 맞은 뒤에만 내용을 읽습니다
            BattleTicketPayload parsed;
            try { parsed = BattleTicketPayload.Parser.ParseFrom(bytes); }
            catch (InvalidProtocolBufferException) { return Fail("payload 형식이 틀림", out reason); }

            if (parsed.Audience != Audience) return Fail("용도(audience)가 다름", out reason);
            if (string.IsNullOrEmpty(parsed.RoomId) || string.IsNullOrEmpty(parsed.PlayerId) || string.IsNullOrEmpty(parsed.TicketId))
                return Fail("필수 값이 비어 있음", out reason);
            if (parsed.ExpiresAtMs - parsed.IssuedAtMs > MaxLifetimeMs) return Fail("유효 기간이 너무 김", out reason);

            var now = _now();
            if (now > parsed.ExpiresAtMs + ClockSkewMs) return Fail("만료됨", out reason);
            if (now < parsed.IssuedAtMs - ClockSkewMs) return Fail("발급 시각이 미래", out reason);

            Prune(now);
            if (_used.ContainsKey(parsed.TicketId)) return Fail("이미 사용한 입장권", out reason);
            _used[parsed.TicketId] = parsed.ExpiresAtMs + ClockSkewMs;

            payload = parsed;
            reason = null;
            return true;
        }

        void Prune(long now)
        {
            if (_used.Count == 0) return;
            List<string> expired = null;
            foreach (var pair in _used)
                if (pair.Value < now) (expired ??= new List<string>()).Add(pair.Key);
            if (expired != null) foreach (var id in expired) _used.Remove(id);
        }

        static bool Fail(string why, out string reason)
        {
            reason = why;
            return false;
        }
    }
}
