#if UNITY_EDITOR || N3_SMOKE
using System;
using System.Threading.Tasks;
using N3.Client.Auth;
using N3.Client.Battle;
using N3.Client.Flow;
using N3.Client.Lobby;
using N3.Client.UI;
using N3.Protocol.V1;
using N3.Shared.Config;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace N3.Client.Testing
{
    /// <summary>
    /// 개발용 자동 확인 (실제 클라이언트 경로 그대로): 로그인 → 방 STARTED 대기 → SceneFlow.EnterBattle(접속 → BattleStart 맵 확인 → 맵에 맞는 전투 씬 → 준비 완료 알림) → BattleWorld·첫 스냅샷(전투 시작) 확인 → 종료.
    /// 실행: GRAFTWAKE.exe -batchmode -nographics -n3Smoke -n3SmokeId dev_p1 -n3SmokeRole host -logFile smoke_p1.log
    ///       GRAFTWAKE.exe -batchmode -nographics -n3Smoke -n3SmokeId dev_p2 -n3SmokeRole guest -logFile smoke_p2.log
    /// host: 제목 smoke 방을 만들고 상대가 준비하면 시작, guest: smoke 방에 들어가 준비. 역할이 없으면 이미 시작된 방을 기다립니다.
    /// -n3SmokeHold N: 전투에 들어간 뒤 N초 동안 유지합니다 (그 사이 전투 서버를 재시작해 재접속·같은 씬 유지를 확인).
    /// -n3SmokeMinutes N: -n3SmokeBattle 과 함께. 같은 프로세스로 N분이 지날 때까지 결과 → 로비 → 방 → 전투를 반복하며 판마다 로비에서 메모리·객체 수를 남깁니다.
    /// 맵 로드 실패 경로: 한쪽에 -n3SmokeBadMap(받은 맵을 망가뜨려 해시 불일치로 실패를 보냄), 다른 쪽에 -n3SmokeExpectLoadFail.
    ///   둘 다 전투가 시작되지 않고 서버 BattleEnd("맵 로드 실패: ...")를 받고 닫히면 성공입니다.
    /// 비밀번호는 명령줄에 남지 않도록 환경 변수 N3_SMOKE_PASSWORD로 받습니다.
    /// 배포용 빌드에는 들어가지 않습니다. 메뉴 N3 > 빌드 > 자동 테스트용 클라이언트(또는 명령줄 -n3TestBuild true)로 만든 빌드에서만 동작합니다.
    /// 종료 코드: 0 성공, 1 실패. cloud 빌드에서는 동작하지 않습니다.
    /// </summary>
    static class ClientSmokeRun
    {
        const float TimeoutSeconds = 60f;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Boot()
        {
            if (Application.isEditor) return;
            var args = Environment.GetCommandLineArgs();
            if (Array.IndexOf(args, "-n3Smoke") < 0) return;
            if (AppBuild.Info.NetworkProfile == NetworkProfiles.Cloud)
            {
                Debug.LogError("[Smoke] cloud 빌드에서는 사용할 수 없습니다.");
                return;
            }
            Application.runInBackground = true; // 명시적 QA 실행은 창 포커스 없이도 두 프로세스를 유지
            _ = Run(Arg(args, "-n3SmokeId"), Environment.GetEnvironmentVariable("N3_SMOKE_PASSWORD") ?? "");
        }

        static string Arg(string[] args, string name)
        {
            var i = Array.IndexOf(args, name);
            return i >= 0 && i + 1 < args.Length ? args[i + 1] : "";
        }

        static async Task Run(string id, string password)
        {
            var started = Time.realtimeSinceStartup;
            bool TimedOut() => Time.realtimeSinceStartup - started > TimeoutSeconds;
            try
            {
                var args = Environment.GetCommandLineArgs();
                var starts = 0;
                string closed = null;
                BattleClient.BattleStarted += _ => starts++;
                BattleClient.Closed += reason => closed ??= reason;
                var badMap = Array.IndexOf(args, "-n3SmokeBadMap") >= 0;
                var expectLoadFail = badMap || Array.IndexOf(args, "-n3SmokeExpectLoadFail") >= 0;
                if (Array.IndexOf(args, "-n3SmokeUi") >= 0)
                {
                    // 시연 녹화: 실제 화면을 눌러 방 시작까지 (전투 진입은 RoomPanel 이 함)
                    var entered = await UiSmoke.Enter(id, password, Arg(args, "-n3SmokeRole"));
                    if (!entered.ok) { Finish(false, entered.message); return; }
                    started = Time.realtimeSinceStartup;
                }
                else
                {
                    if (Array.IndexOf(Environment.GetCommandLineArgs(), "-n3SmokeRegister") >= 0)
                        await AuthApi.RegisterAsync(id, password); // 로컬 QA 계정. 이미 있으면 아래의 실제 로그인으로 확인
                    var login = await AuthApi.LoginAsync(id, password);
                    if (!login.Ok) { Finish(false, "로그인 실패: " + login.Message); return; }
                    Debug.Log($"[Smoke] 로그인: {PlayerSession.PlayerId}");

                    var role = Arg(Environment.GetCommandLineArgs(), "-n3SmokeRole");
                    if (role == "host" && !await Host(TimedOut)) return;
                    if (role == "guest" && !await Guest(TimedOut)) return;

                    Room room = null;
                    while (!TimedOut())
                    {
                        var mine = await RoomApi.Mine();
                        // 404: 아직 방이 없음 (방이 만들어질 때까지 로비에서 기다리는 것과 같음). 요청이 접속 유지 신호도 됩니다
                        if (!mine.Ok && mine.Status != 404) { Finish(false, $"방 조회 실패({mine.Status}): {mine.Error}"); return; }
                        if (mine.Ok && mine.Value.State == RoomState.Started) { room = mine.Value; break; }
                        await Task.Delay(1000);
                    }
                    if (room == null) { Finish(false, "방이 STARTED가 되지 않음"); return; }
                    Debug.Log($"[Smoke] 방 STARTED: {room.RoomId}");

                    // 실제 화면 흐름 그대로: SceneFlow가 접속 → BattleStart → 맵에 맞는 전투 씬 → BattleWorld
                    BattleClient.CorruptMapForSmoke = badMap;
                    SceneFlow.EnterBattle(room.RoomId);
                }

                if (expectLoadFail)
                {
                    // 맵 로드 실패 경로: 전투가 시작되면 안 되고, 서버 BattleEnd(맵 로드 실패)를 받고 닫혀야 성공
                    while (closed == null)
                    {
                        if (TimedOut()) { Finish(false, "맵 로드 실패 종료 시간 초과 (" + BattleClient.Status + ")"); return; }
                        if (BattleClient.LatestSnapshot != null) { Finish(false, "맵 로드 실패를 기대했지만 전투가 시작됨"); return; }
                        await Task.Yield();
                    }
                    var endReason = BattleClient.LatestBattleEnd?.Reason;
                    if (string.IsNullOrEmpty(endReason) || !endReason.StartsWith("맵 로드 실패"))
                    {
                        Finish(false, "서버 BattleEnd(맵 로드 실패) 없이 닫힘: " + closed);
                        return;
                    }
                    if (badMap && UnityEngine.Object.FindAnyObjectByType<BattleWorld>() != null)
                    {
                        Finish(false, "망가진 맵인데 전투 씬을 만듦");
                        return;
                    }
                    Finish(true, $"맵 로드 실패 경로: BattleEnd \"{endReason}\", 연결 종료 \"{closed}\"");
                    return;
                }

                while (closed == null && UnityEngine.Object.FindAnyObjectByType<BattleWorld>() == null)
                {
                    if (TimedOut()) { Finish(false, "전투 씬 준비 시간 초과 (" + BattleClient.Status + ")"); return; }
                    await Task.Yield();
                }
                if (closed != null) { Finish(false, "연결 종료: " + closed); return; }

                // 서버는 두 사람 모두 준비(BattleReady)를 보내야 전투를 시작하므로, 첫 스냅샷이 오면 시작된 것
                while (closed == null && BattleClient.LatestSnapshot == null)
                {
                    if (TimedOut()) { Finish(false, "전투 시작(첫 스냅샷) 시간 초과 (" + BattleClient.Status + ")"); return; }
                    await Task.Yield();
                }
                if (closed != null) { Finish(false, "연결 종료: " + closed); return; }

                var start = BattleClient.LatestBattleStart;
                var map = BattleClient.LatestMap;
                var scene = SceneManager.GetActiveScene().path;
                var summary = $"맵 수신(해시 확인)·전투 씬 {scene}: 방 #{start.RoomNo}, mapId {map.MapId}, {start.MapData.Length}바이트, 참가자 {string.Join(", ", start.PlayerIds)}";

                var battleMode = Arg(args, "-n3SmokeBattle");
                if (!string.IsNullOrEmpty(battleMode))
                {
                    var outcome = await BattleSmoke.Run(battleMode);
                    Debug.Log($"[Smoke] 결과 화면 확인: {outcome.message}");
                    if (outcome.ok && float.TryParse(Arg(args, "-n3SmokeMinutes"), out var minutes) && minutes > 0f)
                        outcome = await Repeat(battleMode, Arg(args, "-n3SmokeRole"), minutes * 60f);
                    if (outcome.ok && float.TryParse(Arg(args, "-n3SmokeResultHold"), out var show) && show > 0f)
                        await Task.Delay(TimeSpan.FromSeconds(Mathf.Min(show, 60f)));
                    Finish(outcome.ok, outcome.message);
                    return;
                }

                // -n3SmokeHold N: N초 동안 전투를 유지합니다 (그 사이 전투 서버 재시작 → 재접속 확인용)
                if (float.TryParse(Arg(Environment.GetCommandLineArgs(), "-n3SmokeHold"), out var hold) && hold > 0)
                {
                    Debug.Log($"[Smoke] 전투 유지 {hold}초");
                    var until = Time.realtimeSinceStartup + hold;
                    while (Time.realtimeSinceStartup < until && closed == null) await Task.Yield();
                    if (closed != null) { Finish(false, $"유지 중 연결 종료: {closed} (BattleStart {starts}회)"); return; }
                    if (!BattleClient.IsBattleActive || SceneManager.GetActiveScene().path != scene)
                    {
                        Finish(false, $"유지 뒤 상태 이상: 전투 {BattleClient.IsBattleActive}, 씬 {SceneManager.GetActiveScene().path}");
                        return;
                    }
                    summary += $", 유지 {hold}초 동안 BattleStart {starts}회 (같은 씬 유지)";
                }
                Finish(true, summary);
            }
            catch (Exception e)
            {
                Finish(false, "예외: " + e);
            }
        }

        /// <summary>결과 화면의 [돌아가기]부터 실제 화면으로 다음 판을 이어 감. 봇이 진 판은 기록만 하고 계속 (안정성 확인이 목적).</summary>
        static async Task<(bool ok, string message)> Repeat(string mode, string role, float seconds)
        {
            var battles = 1;
            var lost = 0;
            var battleFps = 0f;
            while (true)
            {
                var result = await UiSmoke.Wait<ResultPanel>(10f);
                if (!result) return (false, $"{battles}판: 결과 화면 없음");
                await Task.Delay(1000);
                UiSmoke.Press(Panels.Child<Button>(result, "ReturnButton"));
                if (!await UiSmoke.Wait<LobbyPanel>(30f)) return (false, $"{battles}판 뒤 로비 없음");
                await Task.Delay(3000); // 이전 씬 정리가 끝난 뒤
                GC.Collect();
                GC.WaitForPendingFinalizers();
                GC.Collect();
                static int Count<T>() where T : UnityEngine.Object => Resources.FindObjectsOfTypeAll<T>().Length;
                Debug.Log($"[Smoke] 반복 {battles}판 로비: {Time.realtimeSinceStartup:0}초, 관리 힙 {GC.GetTotalMemory(false) / 1048576f:0.0}MB, Unity 할당 {UnityEngine.Profiling.Profiler.GetTotalAllocatedMemoryLong() / 1048576f:0.0}MB, " +
                          $"GameObject {Count<GameObject>()}, Material {Count<Material>()}, Mesh {Count<Mesh>()}, Texture {Count<Texture>()}, 전투 FPS {battleFps:0.0}");
                if (Time.realtimeSinceStartup >= seconds) return (true, $"반복 {battles}판 (패배 {lost}), {Time.realtimeSinceStartup / 60f:0.0}분");

                var entered = await UiSmoke.EnterRoom(role);
                if (!entered.ok) return (false, $"{battles + 1}판 방 입장 실패: {entered.message}");
                var until = Time.realtimeSinceStartup + TimeoutSeconds;
                while (!UnityEngine.Object.FindAnyObjectByType<BattleWorld>() || BattleClient.LatestSnapshot == null || BattleClient.FinalResult != null)
                {
                    if (Time.realtimeSinceStartup > until) return (false, $"{battles + 1}판 전투 시작 시간 초과 ({BattleClient.Status})");
                    await Task.Yield();
                }
                battles++;
                var frame = Time.frameCount;
                var since = Time.realtimeSinceStartup;
                var outcome = await BattleSmoke.Run(mode);
                battleFps = (Time.frameCount - frame) / (Time.realtimeSinceStartup - since);
                Debug.Log($"[Smoke] 반복 {battles}판 결과: {outcome.message}");
                if (outcome.ok) continue;
                if (!outcome.message.StartsWith("기대한 승패와 다름")) return (false, $"{battles}판: {outcome.message}");
                lost++;
            }
        }

        const string SmokeTitle = "smoke";

        /// <summary>방장: 방을 만들고, 상대가 들어와 준비하면 시작합니다 (로비 화면과 같은 API 순서).</summary>
        static async Task<bool> Host(Func<bool> timedOut)
        {
            var created = await RoomApi.Create(SmokeTitle);
            if (!created.Ok) { Finish(false, $"방 만들기 실패({created.Status}): {created.Error}"); return false; }
            Debug.Log($"[Smoke] 방 만듦: {created.Value.RoomId} #{created.Value.RoomNo}");
            while (!timedOut())
            {
                var mine = await RoomApi.Mine();
                if (!mine.Ok) { Finish(false, $"방 조회 실패({mine.Status}): {mine.Error}"); return false; }
                if (mine.Value.CanStart)
                {
                    var start = await RoomApi.Start();
                    if (!start.Ok)
                    {
                        // 503: 메인 서버가 전투 서버에 전투 정보를 전달하지 못함 (방은 WAITING으로 돌아감)
                        Finish(false, $"방 시작 실패({start.Status}): {start.Error}", leaveRoom: true);
                        return false;
                    }
                    Debug.Log($"[Smoke] 방 시작 요청 성공: {start.Value.RoomId} ({start.Value.State})");
                    return true;
                }
                await Task.Delay(500);
            }
            Finish(false, "상대가 들어와 준비하지 않음", leaveRoom: true);
            return false;
        }

        /// <summary>참가자: 제목이 smoke인 대기 방에 들어가 준비합니다.</summary>
        static async Task<bool> Guest(Func<bool> timedOut)
        {
            while (!timedOut())
            {
                var list = await RoomApi.List();
                if (!list.Ok) { Finish(false, $"방 목록 실패({list.Status}): {list.Error}"); return false; }
                foreach (var r in list.Value.Rooms)
                {
                    if (r.Title != SmokeTitle) continue;
                    var joined = await RoomApi.Join(r.RoomId);
                    if (!joined.Ok) continue;
                    var ready = await RoomApi.SetReady(true);
                    if (!ready.Ok) { Finish(false, $"준비 실패({ready.Status}): {ready.Error}", leaveRoom: true); return false; }
                    Debug.Log($"[Smoke] 방 들어감·준비: {r.RoomId} #{r.RoomNo}");
                    return true;
                }
                await Task.Delay(500);
            }
            Finish(false, "들어갈 smoke 방이 없음");
            return false;
        }

        static void Finish(bool ok, string message, bool leaveRoom = false)
        {
            if (ok) Debug.Log("[Smoke] 성공 - " + message);
            else Debug.LogError("[Smoke] 실패 - " + message);
            if (BattleClient.IsActive) BattleClient.Disconnect();
            if (leaveRoom) _ = LeaveAndQuit(ok);
            else Application.Quit(ok ? 0 : 1);
        }

        static async Task LeaveAndQuit(bool ok)
        {
            await RoomApi.Leave();
            Application.Quit(ok ? 0 : 1);
        }
    }
}
#endif
