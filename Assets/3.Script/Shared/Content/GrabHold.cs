using System;
using System.Collections.Generic;
using UnityEngine;

namespace N3.Shared.Content
{
    /// <summary>
    /// 포획형(grabber)이 붙잡은 한 번의 진행: 견인 → 속박 → 탈출(좌우 번갈아)·구출(팔에 피해)·시간 초과. 전용 서버·LAN·1인 판정이 같이 씁니다.
    /// 수치는 기획 grabber_rules.json (Stage02_v02, 제안값). 피해·사거리·속도는 monster.json 의 grabber 를 씁니다.
    /// shortcut: 규칙 JSON 을 메인 서버가 보내지 않아 코드에 둠, 맵·몬스터 데이터에 들어오면 그 값으로 바꿈
    /// </summary>
    public sealed class GrabHold
    {
        public const float PullSeconds = 0.5f, ArrivalInvulnerableSeconds = 0.5f;
        public const float ReleaseInvulnerableSeconds = 0.5f, RecaptureImmunitySeconds = 4f;
        public const float MissStunSeconds = 1.5f, EscapeStunSeconds = 0.5f, ShotStunSeconds = 1.5f, BladeStunSeconds = 2.5f;
        public const float TimeoutDamage = 10f;
        const float ArmShotDamage = 15f;
        /// <summary>팔 굵기 절반 (미터, 데이터에 없음).</summary>
        public const float ArmRadius = 0.3f;
        /// <summary>끌려와 멈추는 곳: 포획형 중심에서 몸 앞(1.4m) + 1.5m.</summary>
        public const float HoldDistance = 2.9f;
        const float SpawnClearance = 5f;
        /// <summary>둘 사이가 이보다 가까우면 벌리고, 아니면 좁히는 자리에 나옴. shortcut: 거리 게이지(0~100)와 미터의 관계가 데이터에 없어 거리 단계(4·8m)의 가운데를 50 으로 봄</summary>
        const float SplitBelow = 6f;
        /// <summary>자리를 못 찾으면 이 시간 뒤 지정 앵커에 나옴.</summary>
        public const float SpotWaitSeconds = 3f;

        readonly float _arriveAt;
        Vector2 _last; // 마지막으로 센 방향
        bool _holding; // 붙잡히는 순간 누르고 있던 이동 키: 뗄 때까지 세지 않음
        float _armDamage;

        public GrabHold(float now, Vector2 move)
        {
            _arriveAt = now + PullSeconds;
            _holding = move != Vector2.zero;
            _last = move;
        }

        public int Presses { get; private set; }

        /// <summary>풀려나는 데 필요한 번갈아 누르기 수. alone: 서 있는 사람이 나뿐</summary>
        public static int Needed(bool alone) => alone ? 4 : 8;
        static float BindSeconds(bool alone) => alone ? 1.5f : 3f;

        public bool Pulling(float now) => now < _arriveAt;
        public float PullLeft(float now) => _arriveAt - now;
        public float SecondsLeft(float now, bool alone) => BindSeconds(alone) - Mathf.Max(0f, now - _arriveAt);
        public bool TimedOut(float now, bool alone) => SecondsLeft(now, alone) < 0f; // 같은 스텝의 구출·탈출이 먼저
        public bool Escaped(bool alone) => Presses >= Needed(alone);

        /// <summary>이동 입력을 받음. 직전과 반대 방향일 때만 한 번으로 셈 (첫 번은 아무 쪽이나, 누르고 있는 것은 무시).</summary>
        public void Press(Vector2 move)
        {
            if (_holding && move == _last) return;
            if (_holding)
            {
                _holding = false;
                _last = Vector2.zero;
            }
            if (move.sqrMagnitude < 0.25f || _last != Vector2.zero && Vector2.Dot(move.normalized, _last) > -0.5f) return;
            _last = move.normalized;
            Presses++;
        }

        /// <summary>팔에 탄이 맞음. 쌓인 피해로 풀려나면 true.</summary>
        public bool ArmShot(float damage) => (_armDamage += damage) >= ArmShotDamage;

        /// <summary>from-to 로 나는 탄이 팔(a-b)을 가로지르는지 (수평). along: from 에서 만나는 곳까지의 거리</summary>
        public static bool Crosses(Vector3 from, Vector3 to, Vector3 a, Vector3 b, out float along)
        {
            along = 0f;
            Vector2 d = new Vector2(to.x - from.x, to.z - from.z), arm = new Vector2(b.x - a.x, b.z - a.z), gap = new Vector2(a.x - from.x, a.z - from.z);
            var cross = d.x * arm.y - d.y * arm.x;
            if (Mathf.Abs(cross) < 0.000001f) return false;
            var onShot = (gap.x * arm.y - gap.y * arm.x) / cross;
            var onArm = (gap.x * d.y - gap.y * d.x) / cross;
            along = onShot * d.magnitude;
            return onShot >= 0f && onShot <= 1f && onArm >= 0f && onArm <= 1f;
        }

        /// <summary>
        /// 포획형이 나올 자리와 노릴 사람을 고름. 모든 사람에게서 5m 이상, 노릴 사람까지 사거리 안이고 가리지 않는 앵커 중에서, 둘이 서 있으면 끌었을 때 거리가 원하는 쪽으로 가장 많이 바뀌는 곳.
        /// 같거나 혼자면 지정 앵커(named)에 가까운 곳. 없으면 false. clear: 두 자리 사이가 트였는지
        /// </summary>
        public static bool PickSpot(IReadOnlyList<Vector3> anchors, Vector3 named, IReadOnlyList<Vector3> players, float range, Func<Vector3, Vector3, bool> clear, out Vector3 spot, out int target)
        {
            spot = named;
            target = -1;
            var best = float.NegativeInfinity;
            var apart = players.Count == 2 ? Flat(players[0] - players[1]) : 0f;
            for (int a = 0; a < anchors.Count; a++)
            {
                var near = false;
                for (int p = 0; p < players.Count; p++) near |= Flat(players[p] - anchors[a]) < SpawnClearance;
                if (near) continue;
                for (int p = 0; p < players.Count; p++)
                {
                    var to = players[p] - anchors[a];
                    to.y = 0f;
                    if (to.magnitude > range || !clear(anchors[a], players[p])) continue;
                    var score = -0.001f * Flat(anchors[a] - named);
                    if (players.Count == 2)
                    {
                        var change = Flat(anchors[a] + to.normalized * HoldDistance - players[1 - p]) - apart;
                        score += apart < SplitBelow ? change : -change;
                    }
                    if (score <= best) continue;
                    best = score;
                    spot = anchors[a];
                    target = p;
                }
            }
            return target >= 0;
        }

        static float Flat(Vector3 v) => new Vector2(v.x, v.z).magnitude;
    }
}
