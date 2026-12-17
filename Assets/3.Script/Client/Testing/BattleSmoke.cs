#if UNITY_EDITOR || N3_SMOKE
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using N3.Client.Battle;
using N3.Client.Lan;
using N3.Protocol.V1;
using UnityEngine;
using UnityEngine.UI;
using MonsterKind = N3.Protocol.V1.MonsterKind;

namespace N3.Client.Testing
{
    /// <summary>명시한 로컬 -n3SmokeBattle fail|win 전용. 실제 입력·서버 상태·결과 UI를 확인하며 판정값은 바꾸지 않습니다.</summary>
    static class BattleSmoke
    {
        internal static async Task<(bool ok, string message)> Run(string mode)
        {
            if (mode != "fail" && mode != "win") return (false, "-n3SmokeBattle은 fail 또는 win");
            Application.runInBackground = true;
            var id = BattleClient.PlayerId;
            var view = UnityEngine.Object.FindAnyObjectByType<LanWorld>();
            if (!view) return (false, "전투 화면 없음");
            view.SmokeInput = true;
            var since = Time.realtimeSinceStartup;
            var input = new LanInput { WeaponSlot = 1 };
            float dashAt = 0f, reloadAt = 0f, ultimateAt = 0f, fightingSince = float.PositiveInfinity;
            bool attacked = false, moved = false;
            Vector3? first = null;
            var shots = new List<(Vector3 origin, Vector3 velocity, float born, float life)>(); // 피할 몬스터 탄
            void OnEvents(BattleEvents events)
            {
                foreach (var shot in events.Shots.Where(x => string.IsNullOrEmpty(x.PlayerId)))
                    foreach (var yaw in shot.Yaws)
                        shots.Add((V(shot.Origin), BattleMath.Forward(yaw) * shot.Speed, Time.realtimeSinceStartup, shot.Range / shot.Speed));
            }
            if (mode == "win") BattleClient.EventsReceived += OnEvents;
            var phase = BattlePhase.Unspecified;
            while (BattleClient.FinalResult == null && BattleClient.IsActive && Time.realtimeSinceStartup - since < (mode == "win" ? 720f : 180f))
            {
                var state = BattleClient.LatestSnapshot;
                var me = state?.Players.FirstOrDefault(p => p.PlayerId == id);
                if (me != null && view)
                {
                    var at = V(me.Position);
                    first ??= at;
                    moved |= (at - first.Value).sqrMagnitude > 4f;
                    attacked |= me.AttackCount > 0;
                    var index = BattleClient.LatestBattleStart.PlayerIds.IndexOf(id);
                    var goal = new Vector3(index == 0 ? -3f : 3f, at.y, 0f);
                    var enemies = state.Monsters.Where(m => m.Emerged && m.Hp > 0f).OrderBy(m => (V(m.Position) - at).sqrMagnitude).ToList();
                    var enemy = enemies.FirstOrDefault();
                    var other = state.Players.FirstOrDefault(p => p.PlayerId != id && p.Hp <= 0f);
                    var gap = enemy == null ? float.PositiveInfinity : (V(enemy.Position) - at).magnitude;
                    if (state.Phase != phase)
                    {
                        phase = state.Phase;
                        Debug.Log($"[Smoke] 진행 {phase}: {state.Tick / 30f:0.0}초, 팀 처치 {state.TeamKills}, HP {string.Join("/", state.Players.Select(p => p.Hp))}, 광폭화 {string.Join("/", state.Players.Select(p => p.Rage.ToString("0")))}");
                    }
                    // 쏘기 전에 끊을 수 있게, 바로 앞에 근거리가 없으면 원거리 몬스터부터
                    if (mode == "win" && gap > 4.5f) enemy = enemies.FirstOrDefault(m => m.Kind == MonsterKind.Ranged && (V(m.Position) - at).sqrMagnitude < 15f * 15f) ?? enemy;
                    if (state.Phase == BattlePhase.Cleared)
                    {
                        var lane = index == 0 ? -1f : 1f;
                        goal = at.z > -7f && Mathf.Abs(at.x - lane) > 1f ? new Vector3(lane, at.y, -6f) : new Vector3(lane, at.y, -54.6f); // 문 앞에 선 뒤 곧장
                    }
                    else if (other != null && mode == "win") goal = V(other.Position);
                    else if (mode == "win" && at.z <= 16f && state.Phase == BattlePhase.Waves)
                    {
                        shots.RemoveAll(x => Time.realtimeSinceStartup - x.born > x.life);
                        var mate = state.Players.FirstOrDefault(p => p.PlayerId != id);
                        goal = Safest(at, enemies, shots, mate == null ? at : V(mate.Position), new Vector3(input.MoveX, 0f, input.MoveZ));
                    }
                    if (at.z > 16f) goal = new Vector3(0f, at.y, 14f); // 시작방의 좁은 출입구를 통과한 뒤 양옆으로 이동
                    var direction = goal - at;
                    direction.y = 0f;
                    direction = direction.magnitude > 0.7f ? direction.normalized : Vector3.zero;
                    input.MoveX = direction.x;
                    input.MoveZ = direction.z;
                    if (enemy != null && float.IsPositiveInfinity(fightingSince)) fightingSince = Time.realtimeSinceStartup;
                    input.Fire = enemy != null && (mode == "win" || Time.realtimeSinceStartup - fightingSince < 8f);
                    input.Interact = other != null && mode == "win";
                    if (enemy != null)
                    {
                        var aim = V(enemy.Position) - at;
                        input.AimYaw = Mathf.Atan2(aim.x, aim.z) * Mathf.Rad2Deg;
                    }
                    if (mode == "win" && (other != null ? (V(other.Position) - at).magnitude > 3f : gap < 2.8f) && Time.realtimeSinceStartup >= dashAt)
                    { input.DashCount++; dashAt = Time.realtimeSinceStartup + 1f; }
                    if (mode == "win" && state.UltimateSecondsLeft <= 0f && (other != null || gap < 4f) && Time.realtimeSinceStartup >= ultimateAt)
                    { input.UltimateCount++; ultimateAt = Time.realtimeSinceStartup + 1f; }
                    if ((me.Ammo == 0 || (mode == "win" && me.Ammo < 12 && gap > 8f)) && !me.Reloading && Time.realtimeSinceStartup >= reloadAt)
                    { input.ReloadCount++; reloadAt = Time.realtimeSinceStartup + 1f; }
                    view.DriveSmoke(input);
                }
                await Task.Delay(50);
            }
            BattleClient.EventsReceived -= OnEvents;
            var record = BattleClient.FinalResult;
            if (record == null) return (false, "실제 전투 결과 시간 초과: " + BattleClient.Status);
            var until = Time.realtimeSinceStartup + 8f;
            ResultPanel panel = null;
            while (!panel && Time.realtimeSinceStartup < until)
            { panel = UnityEngine.Object.FindAnyObjectByType<ResultPanel>(); await Task.Delay(50); }
            if (!panel) return (false, "BattleEnd 이후 ResultPanel 없음");
            string Label(string name) => N3.Client.UI.Panels.Child<Text>(panel, name).text;
            for (int i = 0; i < Math.Min(2, record.Players.Length); i++)
            {
                var prefix = i == 0 ? "Host" : "Mate";
                if (Label(prefix + "Name") != record.Players[i].Id || Label(prefix + "KillCount") != (record.Players[i].Kills?.ToString() ?? "—") ||
                    Label(prefix + "RescueCount") != "동료 구조 —") return (false, "결과 UI의 플레이어 기록 불일치");
            }
            if (!moved || !attacked) return (false, $"실제 이동/공격 미확인: move={moved}, attack={attacked}");
            if ((mode == "win") != record.Cleared) return (false, "기대한 승패와 다름: " + record.Reason);
            return (true, $"서버 이동·공격·BattleEnd·ResultPanel: {string.Join(", ", record.Players.Select(p => p.Id + "=" + p.Kills))}, 팀 {record.TeamKills}, 시간 {record.TimeText}, 구조 —");
        }

        // 사람처럼 피함: 0.5초 뒤 자리를 16방향으로 견줘, 몬스터·탄에서 멀고 아레나 안이며 동료를 살리러 갈 수 있는 곳을 고름
        static Vector3 Safest(Vector3 at, List<MonsterState> enemies, List<(Vector3 origin, Vector3 velocity, float born, float life)> shots, Vector3 mate, Vector3 heading)
        {
            const float Speed = 6f, Ahead = 0.5f;
            var best = at;
            var bestScore = float.NegativeInfinity;
            for (int i = 0; i <= 16; i++)
            {
                var step = i == 16 ? Vector3.zero : BattleMath.Forward(i * 22.5f);
                var next = at + step * (Speed * Ahead);
                var score = 0f;
                foreach (var enemy in enemies)
                {
                    var reach = enemy.Kind == MonsterKind.Ranged ? 4f : 7f;
                    var near = Mathf.Min(BattleMath.Flat(next - V(enemy.Position)).magnitude, BattleMath.Flat(at + step * 1.5f - V(enemy.Position)).magnitude);
                    if (near < reach) score -= (reach - near) * (reach - near);
                }
                foreach (var shot in shots)
                    for (float t = 0.1f; t <= 0.6f; t += 0.1f)
                        if (BattleMath.Flat(shot.origin + shot.velocity * (Time.realtimeSinceStartup - shot.born + t) - (at + step * (Speed * t))).magnitude < 1f) { score -= 12f; break; }
                score -= 8f * (Mathf.Max(0f, Mathf.Abs(next.x) - 9f) + Mathf.Max(0f, Mathf.Abs(next.z) - 8f));
                score -= 0.06f * BattleMath.Flat(next).sqrMagnitude; // 구석에 몰리지 않게
                score -= 2f * Mathf.Max(0f, BattleMath.Flat(next - mate).magnitude - 8f);
                score += Vector3.Dot(step, heading);
                if (score <= bestScore) continue;
                bestScore = score;
                best = at + step * 3f;
            }
            return best;
        }

        static Vector3 V(Vec3 value) => new Vector3(value.X, value.Y, value.Z);
    }
}
#endif
