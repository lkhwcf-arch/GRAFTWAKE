#if UNITY_EDITOR || N3_SMOKE
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using N3.Client.Battle;
using N3.Client.Lan;
using N3.Protocol.V1;
using N3.Shared.Content;
using UnityEngine;
using UnityEngine.UI;
using MonsterKind = N3.Protocol.V1.MonsterKind;

namespace N3.Client.Testing
{
    /// <summary>명시한 로컬 -n3SmokeBattle fail|win|rage|revive|revive1 전용. 실제 입력·서버 상태·결과 UI를 확인하며 판정값은 바꾸지 않습니다.</summary>
    static class BattleSmoke
    {
        internal static async Task<(bool ok, string message)> Run(string mode)
        {
            var rage = mode == "rage"; // 승리 판처럼 싸우되 계속 멀리 떨어져 광폭화로 사망
            var faller = mode == "revive" ? 1 : mode == "revive1" ? 0 : -1; // 일부러 쓰러질 사람 (revive 둘째, revive1 첫째). 동료가 살리면 5초 더 싸운 뒤 손을 놓아 패배 (클리어 확인은 win)
            var revive = faller >= 0;
            if (rage || revive) mode = "win";
            if (mode != "fail" && mode != "win") return (false, "-n3SmokeBattle은 fail, win, rage, revive, revive1");
            Application.runInBackground = true;
            var id = BattleClient.PlayerId;
            var view = UnityEngine.Object.FindAnyObjectByType<LanWorld>();
            if (!view) return (false, "전투 화면 없음");
            view.SmokeInput = true;
            var since = Time.realtimeSinceStartup;
            var input = new LanInput { WeaponSlot = 1 };
            float dashAt = 0f, reloadAt = 0f, ultimateAt = 0f, fightingSince = float.PositiveInfinity, clearedAt = 0f;
            var heading = Vector3.zero; // 사람처럼 보이게 방향·조준을 갑자기 꺾지 않음
            bool attacked = false, moved = false, calm = false;
            Vector3? first = null;
            MateDown down = null;
            int perfects = 0, tries = 0, rescues = 0, revived = 0;
            float savedAt = 0f; // 소생된 시각 (0 = 아직)
            uint revivedAttacks = 0; // 소생 직후 공격 횟수
            bool foughtAgain = false; // 소생 뒤에도 공격이 나감
            bool grabSeen = false; // 누구든 한 번이라도 붙잡힘
            float boundAt = 0f; // 포획형에게 붙잡힌 시각 (0 = 자유로움)
            int caught = 0, freed = 0; // 붙잡힌 횟수, 산 채로 풀려난 횟수
            bool fell = false, lying = false; // 누구든 한 번이라도 쓰러짐, 나는 지금 쓰러져 있음
            var shots = new List<(Vector3 origin, Vector3 velocity, float born, float life)>(); // 피할 몬스터 탄
            void OnEvents(BattleEvents events)
            {
                foreach (var shot in events.Shots.Where(x => string.IsNullOrEmpty(x.PlayerId)))
                    foreach (var yaw in shot.Yaws)
                        shots.Add((V(shot.Origin), BattleMath.Forward(yaw) * shot.Speed, Time.realtimeSinceStartup, shot.Range / shot.Speed));
            }
            if (mode == "win") BattleClient.EventsReceived += OnEvents;
            var phase = BattlePhase.Unspecified;
            while (BattleClient.FinalResult == null && BattleClient.IsActive && Time.realtimeSinceStartup - since < (mode == "win" ? 1800f : 180f))
            {
                if (!view) // 승강기로 씬이 바뀜: 새 전투 화면으로 이어서
                {
                    view = UnityEngine.Object.FindAnyObjectByType<LanWorld>();
                    if (view) view.SmokeInput = true;
                }
                var state = BattleClient.LatestSnapshot;
                var me = state?.Players.FirstOrDefault(p => p.PlayerId == id);
                if (me != null && view)
                {
                    var at = V(me.Position);
                    first ??= at;
                    moved |= (at - first.Value).sqrMagnitude > 4f;
                    attacked |= me.AttackCount > 0;
                    var index = BattleClient.LatestBattleStart.PlayerIds.IndexOf(id);
                    var center = new Vector3(0f, at.y, state.Room == 2 ? -54.6f : state.Room >= 3 ? N3.Shared.Maps.StageTwoLayout.RoomArena((int)state.Room).center.z : 0f); // 지금 방 가운데 (1-2 는 GW_Stage1_1_2)
                    var inside = state.Room >= 3 ? Mathf.Abs(at.z - center.z) < 13f : at.z <= 16f; // 전투하는 방 안 (2스테이지는 도착 다리·연결 다리 밖)
                    var goal = center + new Vector3(index == 0 ? -3.5f : 3.5f, 0f, 0f);
                    var enemies = state.Monsters.Where(m => m.Emerged && m.Hp > 0f).OrderBy(m => (V(m.Position) - at).sqrMagnitude).ToList();
                    grabSeen |= state.Players.Any(p => p.Hp > 0f && p.ReviveSecondsLeft > 0f);
                    var targets = mode == "win" && !grabSeen ? enemies.FindAll(m => m.Kind != MonsterKinds.Grabber) : enemies; // 붙잡기·탈출·구출이 한 번은 나오게, 그 전에는 포획형을 쏘지 않음
                    var enemy = targets.FirstOrDefault();
                    var other = state.Players.FirstOrDefault(p => p.PlayerId != id && p.Hp <= 0f);
                    var rescue = other != null && mode == "win" && inside; // 문이 열린 뒤에도 동료부터
                    var before = down;
                    if (mode == "win") down = MateDown.Track(down, state, id, at);
                    if (before != null && down == null) rescues++;
                    if (lying && me.Hp > 0f)
                    {
                        revived++;
                        revivedAttacks = me.AttackCount;
                        Debug.Log($"[Smoke] 소생 받음: {state.Tick / 30f:0.0}초, HP {me.Hp:0}, 광폭화 {me.Rage:0}");
                    }
                    lying = me.Hp <= 0f;
                    fell |= lying || down != null;
                    foughtAgain |= revived > 0 && me.AttackCount > revivedAttacks;
                    if (revive && savedAt == 0f && fell && !lying && other == null) savedAt = Time.realtimeSinceStartup;
                    var idle = savedAt > 0f && Time.realtimeSinceStartup - savedAt > 5f;
                    var baiting = revive && !fell && state.Phase == BattlePhase.Waves;
                    var bait = baiting && index == faller;
                    var gap = enemy == null ? float.PositiveInfinity : (V(enemy.Position) - at).magnitude;
                    if (state.Phase != phase)
                    {
                        phase = state.Phase;
                        clearedAt = Time.realtimeSinceStartup;
                        Debug.Log($"[Smoke] 진행 {phase}: {state.Tick / 30f:0.0}초, 팀 처치 {state.TeamKills}, HP {string.Join("/", state.Players.Select(p => p.Hp))}, 광폭화 {string.Join("/", state.Players.Select(p => p.Rage.ToString("0")))}");
                    }
                    var bound = me.Hp > 0f && me.ReviveSecondsLeft > 0f; // 살아 있는 동안의 이 칸은 붙잡힘 남은 시간 (ServerPlayer.ToState)
                    if (bound && boundAt == 0f) { boundAt = Time.realtimeSinceStartup; caught++; }
                    if (!bound && boundAt > 0f)
                    {
                        Debug.Log($"[Smoke] 붙잡힘 끝: {Time.realtimeSinceStartup - boundAt:0.0}초, HP {me.Hp:0}");
                        boundAt = 0f;
                        if (me.Hp > 0f) freed++;
                    }
                    // 쏘기 전에 끊을 수 있게, 바로 앞에 근거리가 없으면 원거리 몬스터부터
                    if (mode == "win" && gap > 4.5f) enemy = targets.FirstOrDefault(m => m.Kind != MonsterKind.Melee && (V(m.Position) - at).sqrMagnitude < 15f * 15f) ?? enemy;
                    var held = state.Players.FirstOrDefault(p => p.PlayerId != id && p.Hp > 0f && p.ReviveSecondsLeft > 0f); // 붙잡힌 동료: 포획형과 동료 사이의 팔을 쏨
                    var grabber = held == null ? null : enemies.FirstOrDefault(m => m.Kind == MonsterKinds.Grabber);
                    if (grabber != null) enemy = grabber;
                    if (rescue && !idle) goal = V(other.Position);
                    else if (state.Phase == BattlePhase.Cleared && state.Room >= 3)
                    {
                        var lane = index == 0 ? -0.8f : 0.8f; // 북쪽 문 앞에 선 뒤 다리를 건너 다음 방으로
                        goal = at.z < center.z + 12f && Mathf.Abs(at.x - lane) > 0.8f ? new Vector3(lane, at.y, center.z + 11f) : new Vector3(lane, at.y, center.z + 50f);
                    }
                    else if (state.Phase == BattlePhase.Cleared)
                    {
                        var lane = index == 0 ? -1.5f : 1.5f;
                        var door = center.z - 6f; // 1-1 연결문·1-2 출구 앞 (각 방 가운데에서 6m 앞)
                        var beyond = state.Room >= 2 ? -96.2f : -54.6f; // 1-2 가운데 / 다리 끝 승강기
                        goal = at.z > door - 1f && Mathf.Abs(at.x - lane) > 1f ? new Vector3(lane, at.y, door) : new Vector3(lane, at.y, beyond); // 문 앞에 선 뒤 곧장
                        if (at.z < -80f) goal.x = index == 0 ? -0.8f : 0.8f; // 승강기 위에 나란히
                        if (index == 1 && Time.realtimeSinceStartup - clearedAt < 1.5f) goal = at; // 둘째는 조금 늦게 따라감
                    }
                    else if (mode == "win" && inside && state.Phase == BattlePhase.Waves)
                    {
                        shots.RemoveAll(x => Time.realtimeSinceStartup - x.born > x.life);
                        var mate = state.Players.FirstOrDefault(p => p.PlayerId != id);
                        // 동료와 거리를 3.5~9.5m 사이에서 천천히 바꿈 (가까움·중간·멂 단계가 다 나옴). 서버 틱 기준이라 두 클라가 같은 값
                        var want = 6.5f + 3f * Mathf.Sin(state.Tick / 30f * 2f * Mathf.PI / 28f);
                        calm = state.Players.Max(p => p.Rage) > (calm ? 25f : 60f); // 가득 차면 사망: 내려갈 때까지 붙어 있음
                        if (rage) want = 9.5f;
                        else if (calm || baiting) want = 2.6f;
                        var home = center + Vector3.right * ((index == 0 ? -0.5f : 0.5f) * want); // 각자 자기 쪽에 서서 겹쳐 도망가지 않게
                        goal = Safest(at, center, home, enemies, shots, mate == null ? at : V(mate.Position), want, heading);
                    }
                    // 가운데 서서 맞고 동료는 가까이에서 피함: 쓰러진 동안 광폭화가 초당 20 올라, 미리 낮춰 두고 바로 소생받아야 함
                    if (bait) goal = center;
                    if (idle) goal = at;
                    if (state.Room >= 3 && !inside && state.Phase != BattlePhase.Cleared && !idle) goal = new Vector3(index == 0 ? -0.8f : 0.8f, at.y, center.z - 10f); // 도착 승강기·다리에서 방 안으로
                    if (state.Room < 3 && at.z > 16f) goal = new Vector3(0f, at.y, 14f); // 시작방의 좁은 출입구를 통과한 뒤 양옆으로 이동
                    var direction = goal - at;
                    direction.y = 0f;
                    direction = direction.magnitude > 0.7f ? direction.normalized : Vector3.zero;
                    heading = rescue && !idle ? RescueMove(Physics.defaultPhysicsScene, at, goal) : Vector3.Lerp(heading, direction, 0.4f);
                    if (direction == Vector3.zero && heading.magnitude < 0.2f) heading = Vector3.zero;
                    input.MoveX = heading.x;
                    input.MoveZ = heading.z;
                    if (bound) // 사람처럼 0.8초 뒤부터 좌우를 번갈아 누름
                    {
                        var pressing = Time.realtimeSinceStartup - boundAt - 0.8f;
                        input.MoveX = pressing < 0f ? 0f : (int)(pressing / 0.15f) % 2 == 0 ? -1f : 1f;
                        input.MoveZ = 0f;
                    }
                    if (enemy != null && float.IsPositiveInfinity(fightingSince)) fightingSince = Time.realtimeSinceStartup;
                    input.Fire = enemy != null && !bait && !idle && (!baiting || gap < 4f) && (mode == "win" || Time.realtimeSinceStartup - fightingSince < 8f);
                    input.Interact = other != null && mode == "win" && !idle;
                    if (enemy != null)
                    {
                        var aim = (grabber != null ? (V(grabber.Position) + V(held.Position)) * 0.5f : V(enemy.Position)) - at;
                        input.AimYaw = Mathf.MoveTowardsAngle(input.AimYaw, Mathf.Atan2(aim.x, aim.z) * Mathf.Rad2Deg, 30f); // 초당 약 600도
                    }
                    if (mode == "win" && !bait && !idle && (other != null ? (V(other.Position) - at).magnitude > 6f : gap < 2.8f) && Time.realtimeSinceStartup >= dashAt)
                    { input.DashCount++; dashAt = Time.realtimeSinceStartup + 1f; }
                    if (mode == "win" && !bait && !idle && state.UltimateSecondsLeft <= 0f && (other != null || gap < 4f) && Time.realtimeSinceStartup >= ultimateAt)
                    { input.UltimateCount++; ultimateAt = Time.realtimeSinceStartup + 1f; }
                    if ((me.Ammo == 0 || (mode == "win" && me.Ammo < 12 && gap > 8f)) && !me.Reloading && Time.realtimeSinceStartup >= reloadAt)
                    { input.ReloadCount++; reloadAt = Time.realtimeSinceStartup + 1f; }
                    if (mode == "win" && view.ReloadInZone && UnityEngine.Random.value < 0.5f) { input.FireCount++; tries++; } // 타이밍 재장전. 구간 안 여러 지점에서
                    view.DriveSmoke(ref input);
                    perfects = Math.Max(perfects, view.PerfectReloads);
                }
                await Task.Delay(50);
            }
            BattleClient.EventsReceived -= OnEvents;
            if (down != null) Debug.Log($"[Smoke] 동료 소생 실패: {down}");
            if (mode == "win") Debug.Log($"[Smoke] 붙잡힘 {caught}번, 풀려남 {freed}번");
            if (mode == "win") Debug.Log($"[Smoke] 소생: 살림 {rescues}번, 살아남 {revived}번");
            Debug.Log($"[Smoke] 타이밍 재장전 성공 {perfects}/{tries}회, 왕복 {Mirror.NetworkTime.rtt * 1000:0}ms");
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
            if (rage ? record.Reason != CharacterMotion.RageDeathReason : (mode == "win" && !revive) != record.Cleared) return (false, "기대한 승패와 다름: " + record.Reason);
            if (revive && rescues == 0 && !(revived > 0 && foughtAgain)) return (false, $"소생 미확인: 살림 {rescues}번, 살아남 {revived}번, 소생 뒤 공격 {foughtAgain}");
            return (true, $"서버 이동·공격·BattleEnd·ResultPanel: {string.Join(", ", record.Players.Select(p => p.Id + "=" + p.Kills))}, 팀 {record.TeamKills}, 시간 {record.TimeText}, 구조 —");
        }

        /// <summary>쓰러진 동료에게 가는 이동. 상태가 늦게 와도 소생 반경(1.5m)을 지나치지 않게 가까울수록 느리게 가서 1m 앞에 서고, 기둥에 막히면 방 가운데(x=0) 쪽부터 돌아감 (바깥쪽은 벽 사이에 낌). 옆으로 나란하면 기둥 중심에서 먼 쪽으로 (방향이 매번 뒤집히지 않게).</summary>
        internal static Vector3 RescueMove(PhysicsScene physics, Vector3 at, Vector3 mate)
        {
            var to = BattleMath.Flat(mate - at);
            var distance = to.magnitude;
            if (distance < 1f) return Vector3.zero;
            var move = to / distance * Mathf.Min(1f, distance / 5f);
            if (!physics.SphereCast(at, 0.35f, move, out var block, Mathf.Min(distance, 2f), BattleMath.CoverMask, QueryTriggerInteraction.Ignore)) return move;
            var center = block.collider.bounds.center - at;
            var left = Mathf.Abs(to.z) > Mathf.Abs(to.x) ? at.x * to.z > 0f : to.z * center.x - to.x * center.z > 0f;
            var side = left ? -30 : 30;
            for (int i = 1; i <= 6; i++)
            {
                var turn = i <= 3 ? i * side : (3 - i) * side; // 가운데 쪽 30·60·90도, 반대쪽 30·60·90도
                var way = Quaternion.Euler(0f, turn, 0f) * move;
                if (!physics.SphereCast(at, 0.35f, way, out _, Mathf.Min(distance, 2f), BattleMath.CoverMask, QueryTriggerInteraction.Ignore)) return way;
            }
            return move;
        }

        /// <summary>동료가 쓰러진 동안의 기록. 소생에 실패하면 거리·진행도로 원인을 알 수 있게 남김.</summary>
        sealed class MateDown
        {
            float _since, _distance, _done, _left;
            int _resets;
            Vector3 _at, _mate;

            internal static MateDown Track(MateDown down, BattleSnapshot state, string id, Vector3 at)
            {
                PlayerState mate = null;
                for (int i = 0; i < state.Players.Count; i++)
                    if (state.Players[i].PlayerId != id) mate = state.Players[i];
                if (mate == null) return null;
                if (mate.Hp > 0f)
                {
                    if (down != null) Debug.Log($"[Smoke] 동료 소생 성공: {down}");
                    return null;
                }
                down ??= new MateDown { _since = state.Tick / 30f };
                if (mate.ReviveSecondsDone < down._done) down._resets++;
                down._done = mate.ReviveSecondsDone;
                down._left = mate.ReviveSecondsLeft;
                down._at = at;
                down._mate = V(mate.Position);
                down._distance = BattleMath.Flat(down._mate - at).magnitude;
                return down;
            }

            public override string ToString() =>
                $"쓰러진 시각 {_since:0.0}초, 남은 시간 {_left:0.0}초, 진행 {_done:0.0}초, 진행 초기화 {_resets}번, 거리 {_distance:0.0}m, 나 {_at}, 동료 {_mate}";
        }

        // 사람처럼 피함: 0.5초 뒤 자리를 16방향으로 견줘, 몬스터·탄에서 멀고 아레나 안이며 동료와 원하는 거리(want)쯤인 곳을 고름
        static Vector3 Safest(Vector3 at, Vector3 center, Vector3 home, List<MonsterState> enemies, List<(Vector3 origin, Vector3 velocity, float born, float life)> shots, Vector3 mate, float want, Vector3 heading)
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
                    var reach = enemy.Kind == MonsterKind.Melee || enemy.Kind == MonsterKinds.Charger ? 7f : 4f;
                    var near = Mathf.Min(BattleMath.Flat(next - V(enemy.Position)).magnitude, BattleMath.Flat(at + step * 1.5f - V(enemy.Position)).magnitude);
                    if (near < reach) score -= (reach - near) * (reach - near);
                }
                foreach (var shot in shots)
                    for (float t = 0.1f; t <= 0.6f; t += 0.1f)
                        if (BattleMath.Flat(shot.origin + shot.velocity * (Time.realtimeSinceStartup - shot.born + t) - (at + step * (Speed * t))).magnitude < 1f) { score -= 12f; break; }
                var local = next - center;
                score -= 8f * (Mathf.Max(0f, Mathf.Abs(local.x) - 9f) + Mathf.Max(0f, Mathf.Abs(local.z) - 8f));
                score -= 0.06f * BattleMath.Flat(next - home).sqrMagnitude; // 구석에 몰리지 않게
                var apart = BattleMath.Flat(next - mate).magnitude;
                score -= 2f * Mathf.Abs(apart - want);
                if (apart < Mathf.Min(3f, want)) score -= 6f * (Mathf.Min(3f, want) - apart) * (Mathf.Min(3f, want) - apart); // 붙어 다니지 않게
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
