using System;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using UnityEngine;
using Object = UnityEngine.Object;

namespace N3.Server
{
    /// <summary>
    /// 전투 서버 로그 앞에 한국 시간(KST, UTC+9)을 붙입니다. 예: [2026-12-11 17:05:01.123 KST] [BattleServer] 방 생성 …
    /// 컨테이너에 시간대 데이터가 없어도 되도록 UTC에 9시간을 더해 계산합니다. 서버 시작 때 한 번 Install 합니다.
    ///
    /// 로그 파일: 표준 출력(docker logs)과 별도로 LOG_DIR(기본 logs, Docker에서는 /app/logs)에
    /// battle-YYYY-MM-DD.log(한국 날짜)로 남기고, LOG_RETENTION_DAYS(기본 3)일이 지난 파일은 시작 시와 1시간마다 지웁니다.
    /// 메인 서버(N3_Server src/log/files.ts)와 같은 규칙입니다. LOG_DIR을 빈 값으로 두면 파일에 쓰지 않습니다.
    /// </summary>
    public sealed class KstLogHandler : ILogHandler
    {
        const string Prefix = "battle";
        static readonly TimeSpan KstOffset = TimeSpan.FromHours(9);
        static readonly Regex FileName = new Regex($"^{Prefix}-(\\d{{4}}-\\d{{2}}-\\d{{2}})\\.log$");

        readonly ILogHandler _inner;
        readonly string _dir;
        readonly int _retentionDays;
        readonly object _lock = new object(); // 밀어 넣기 수신(HttpListener)은 다른 스레드에서도 로그를 씁니다
        StreamWriter _writer;
        string _writerDate;
        DateTime _nextClean;
        bool _fileFailed;

        KstLogHandler(ILogHandler inner, string dir, int retentionDays)
        {
            _inner = inner;
            _dir = dir;
            _retentionDays = retentionDays;
        }

        public static void Install()
        {
            if (Debug.unityLogger.logHandler is KstLogHandler) return;
            var dir = Environment.GetEnvironmentVariable("LOG_DIR");
            dir = dir == null ? "logs" : dir.Trim();
            var days = int.TryParse(Environment.GetEnvironmentVariable("LOG_RETENTION_DAYS"), out var d) && d >= 1 ? d : 3;
            var handler = new KstLogHandler(Debug.unityLogger.logHandler, dir, days);
            Debug.unityLogger.logHandler = handler;
            if (dir.Length > 0) Debug.Log($"[Log] 로그 파일: {Path.GetFullPath(dir)}/{Prefix}-YYYY-MM-DD.log (한국 날짜), {days}일 보관");
        }

        static DateTime KstNow() => DateTime.UtcNow + KstOffset;

        public static string Now() => KstNow().ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture) + " KST";

        public void LogFormat(LogType logType, Object context, string format, params object[] args)
        {
            // 인자가 없으면 format 을 문자열 그대로 씁니다 ({ } 가 든 메시지가 깨지지 않게)
            var message = args == null || args.Length == 0 ? format : string.Format(format, args);
            var line = $"[{Now()}] {message}";
            _inner.LogFormat(logType, context, "{0}", line);
            WriteFile(logType == LogType.Log ? line : $"{line} ({logType})");
        }

        public void LogException(Exception exception, Object context)
        {
            var line = $"[{Now()}] 예외: {exception.GetType().Name}: {exception.Message}";
            _inner.LogFormat(LogType.Error, context, "{0}", line);
            _inner.LogException(exception, context);
            WriteFile(line + "\n" + exception);
        }

        void WriteFile(string line)
        {
            if (_dir.Length == 0) return;
            lock (_lock)
            {
                try
                {
                    var now = KstNow();
                    var date = now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                    if (_writer == null || date != _writerDate)
                    {
                        _writer?.Dispose();
                        Directory.CreateDirectory(_dir);
                        _writer = new StreamWriter(new FileStream(Path.Combine(_dir, $"{Prefix}-{date}.log"), FileMode.Append, FileAccess.Write, FileShare.ReadWrite), new UTF8Encoding(false)) { AutoFlush = true };
                        _writerDate = date;
                    }
                    _writer.WriteLine(line);
                    _fileFailed = false;
                    if (now >= _nextClean)
                    {
                        _nextClean = now.AddHours(1);
                        Clean(now);
                    }
                }
                catch (Exception e)
                {
                    // 파일 쓰기가 안 돼도 서버는 계속 돕니다 (표준 출력 로그는 남음). 실패는 한 번만 알립니다
                    if (!_fileFailed) _inner.LogFormat(LogType.Warning, null, "{0}", $"[{Now()}] [Log] 로그 파일 쓰기 실패: {e.Message}");
                    _fileFailed = true;
                    _writer?.Dispose();
                    _writer = null;
                }
            }
        }

        /// <summary>오늘(KST) 기준 보관 일수 전 날짜 이하의 파일을 지웁니다. 예: 3일 보관, 12-11이면 12-08 이전 삭제.</summary>
        void Clean(DateTime kstNow)
        {
            var cutoff = kstNow.AddDays(-_retentionDays).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            foreach (var path in Directory.GetFiles(_dir, Prefix + "-*.log"))
            {
                var name = Path.GetFileName(path);
                var match = FileName.Match(name);
                if (!match.Success || string.CompareOrdinal(match.Groups[1].Value, cutoff) > 0) continue;
                try
                {
                    File.Delete(path);
                    var note = $"[{Now()}] [Log] 보관 기간({_retentionDays}일) 지난 로그 파일 삭제: {name}";
                    _inner.LogFormat(LogType.Log, null, "{0}", note);
                    _writer?.WriteLine(note);
                }
                catch (Exception)
                {
                    // 다음 정리 때 다시 시도
                }
            }
        }
    }
}
