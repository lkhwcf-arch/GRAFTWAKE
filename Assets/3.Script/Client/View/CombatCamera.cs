using N3.Client.Battle;
using N3.Client.Lan;
using UnityEngine;

namespace N3.Client.View
{
    /// <summary>
    /// 전투 카메라 연출 v01 (COMBAT CAMERA 기획서 v01, 수치는 첫 플레이 테스트 제안값). 클라이언트만, 서버가 확정한 스냅샷 값만 씁니다.
    /// 카메라 위치·각도(씬의 PositionConstraint)는 건드리지 않고 투영 행렬만 바꿉니다: 흔들림 = 화면 평행 이동, 줌 = 배율, 초점 = 화면 중심 이동. 회전 없음.
    /// - 피격: 내 HP 감소. 공격 방향은 스냅샷에 없어 화면 아래(중립)로.
    /// - 타격: 내 처치 수(Kills) 증가. 같은 공격(AttackCount)은 한 번, 방향은 내가 보는 방향의 반대.
    /// - 50킬: 팀 처치 수(TeamKills)의 50 단위가 오르면 MilestoneAt(HUD 색 전환)은 항상, 줌은 상위 상태가 없을 때만.
    /// - 사망 확정: Phase Failed. 쓰러진 사람들의 중점(없으면 나)으로 첫 프레임부터 바로 1.6배·초점(보간 없음), 1초 유지 뒤 1.5초에 걸쳐 천천히 원위치. 실패 화면 동안 흔들림 없음.
    /// 전투 화면(LanWorld)과 따로 카메라에 붙어 결과 화면에서 전투 화면이 꺼져도 유지되고, 이 컴포넌트가 꺼지면 기본 투영으로 돌아갑니다.
    /// shortcut: 50킬 감속(0.65배)은 서버가 정한 시작 시점이 없어 줌·HUD 만 (기획서 첫 빌드 기준), 서버 동기 시간 제어가 생기면 그쪽에서.
    /// shortcut: 맵 밖이 보일 때 확대 폭 제한은 맵 경계 자료가 없어 생략, 경계가 오면 Zoom 에서 제한.
    /// </summary>
    [RequireComponent(typeof(Camera))]
    sealed class CombatCamera : MonoBehaviour
    {
        const float HurtAmplitude = 0.0045f, HurtSeconds = 0.16f, HurtPushSeconds = 0.03f; // 화면 높이 대비
        const float HitAmplitude = 0.0015f, HitSeconds = 0.08f, HitGap = 0.10f;
        const float DeathZoom = 1.6f, DeathHold = 1f, DeathReturn = 1.5f;
        const uint KillStep = 50;
        const float KillWidth = 1.08f, KillIn = 0.18f, KillHoldUntil = 0.26f, KillOutUntil = 0.41f;

        enum Kind { None, Hit, Hurt }

        Camera _camera;
        int _me;
        bool _has, _skip, _failing, _focused, _custom;
        uint _skipTick, _killStage;
        long _lastAttack = -1; // 이미 흔든 공격 번호 (늘어나기만 함)
        LanSnapshot _last;
        Kind _kind;
        float _shakeAt = float.NegativeInfinity, _hitAt = float.NegativeInfinity, _killAt = float.NegativeInfinity, _deathAt;
        Vector3 _shakeDirection, _focus;

        /// <summary>마지막으로 50킬 단계가 오른 때 (실시간). 줌이 생략돼도 바뀝니다.</summary>
        internal float MilestoneAt { get; private set; } = float.NegativeInfinity;
        /// <summary>흔들림으로 화면이 옮겨진 양(픽셀). 조준은 더하고(ScreenPointToRay), 머리 위 표시는 빼면(WorldToScreenPoint) 흔들림을 따라가지 않습니다.</summary>
        internal Vector2 ShakePixels { get; private set; }

        /// <summary>재생에 쓰기 시작한 스냅샷(HUD 와 같은 것). 같거나 이전 스텝은 무시합니다.</summary>
        internal void Read(in LanSnapshot s, int me, float now)
        {
            _me = me;
            if (s.Players == null || (_skip && unchecked((int)(s.Tick - _skipTick)) <= 0)) return; // 재접속 전에 받아 둔 옛 스냅샷
            _skip = false;
            if (_has && unchecked((int)(s.Tick - _last.Tick)) <= 0) return;
            var before = _last;
            var first = !_has;
            _has = true;
            _last = s;
            if (first) _killStage = s.TeamKills / KillStep;
            else
            {
                if (Find(s, out var mine) && Find(before, out var was))
                {
                    if (mine.Kills > was.Kills && mine.AttackCount > _lastAttack)
                    {
                        _lastAttack = mine.AttackCount;
                        Hit(-BattleMath.Forward(mine.Yaw), now);
                    }
                    if (mine.Hp < was.Hp) Shake(Kind.Hurt, Vector3.zero, now); // 연속 피격은 진폭을 더하지 않고 다시 시작
                }
                var stage = s.TeamKills / KillStep;
                if (stage > _killStage)
                {
                    _killStage = stage;
                    MilestoneAt = now;
                    if (Calm(s)) _killAt = now;
                }
            }
            // 사망 확정 > 구조 중 > 필살기 > 50킬. 상위 상태가 시작되면 50킬 줌 해제
            var failed = s.Phase == LanPhase.Failed;
            if (failed && !_failing)
            {
                _failing = true;
                _deathAt = now;
                _focused = Focus(s, out _focus);
            }
            else if (!failed) _failing = false;
            if (!Calm(s)) _killAt = float.NegativeInfinity;
        }

        /// <summary>재접속: latestTick 까지 받아 둔 스냅샷은 버리고, 그다음 새 스냅샷을 기준으로 다시 시작합니다.</summary>
        internal void Rejoin(bool received, uint latestTick)
        {
            _has = false;
            _skip = received;
            _skipTick = latestTick;
            _kind = Kind.None;
            _killAt = float.NegativeInfinity;
        }

        /// <summary>미리보기 (1인 테스트 버튼): 0 = 타격, 1 = 피격, 2 = 50킬. 처치 수·HP·공격 번호 기준은 건드리지 않습니다.</summary>
        internal void Preview(int kind, float now)
        {
            if (kind == 0)
            {
                _hitAt = now;
                Shake(Kind.Hit, Find(_last, out var mine) ? -BattleMath.Forward(mine.Yaw) : Vector3.zero, now);
            }
            else if (kind == 1) Shake(Kind.Hurt, Vector3.zero, now);
            else if (kind == 2)
            {
                MilestoneAt = now;
                if (!_has || Calm(_last)) _killAt = now;
            }
        }

        /// <summary>50킬 HUD 색 전환 비율 (1 → 0, 줌과 같은 길이).</summary>
        internal float FlashShare(float now)
        {
            var since = now - MilestoneAt;
            return since >= 0f && since < KillOutUntil ? 1f - since / KillOutUntil : 0f;
        }

        static bool Calm(in LanSnapshot s) => s.Phase != LanPhase.Failed && s.UltimateSecondsLeft <= 0f && !System.Array.Exists(s.Players, p => p.Downed);

        bool Find(in LanSnapshot s, out LanPlayerState player)
        {
            var me = _me;
            var i = me == 0 || s.Players == null ? -1 : System.Array.FindIndex(s.Players, p => p.Id == me);
            player = i < 0 ? default : s.Players[i];
            return i >= 0;
        }

        // 쓰러진 사람들의 중점 (동시 사망이면 두 사람의 중점). 없으면 내 위치
        bool Focus(in LanSnapshot s, out Vector3 at)
        {
            at = Vector3.zero;
            var count = 0;
            foreach (var p in s.Players)
                if (p.Downed) { at += p.Position; count++; }
            if (count > 0) { at /= count; return true; }
            if (!Find(s, out var mine)) return false;
            at = mine.Position;
            return true;
        }

        // 피격 중에는 타격 무시, 연사 최소 간격
        void Hit(Vector3 direction, float now)
        {
            if ((_kind == Kind.Hurt && now - _shakeAt < HurtSeconds) || now - _hitAt < HitGap) return;
            _hitAt = now;
            Shake(Kind.Hit, direction, now);
        }

        void Shake(Kind kind, Vector3 direction, float now)
        {
            _kind = kind;
            _shakeAt = now;
            _shakeDirection = BattleMath.Flat(direction);
        }

        /// <summary>지금 흔들림 크기 (화면 높이 대비, 부호 포함).</summary>
        internal float ShakeAmount(float now)
        {
            if (_failing) return 0f; // 실패 화면은 흔들림 없이 초점 고정
            var t = now - _shakeAt;
            if (_kind == Kind.Hit && t < HitSeconds)
            {
                var u = t / HitSeconds;
                return HitAmplitude * (u < 0.25f ? Smooth(u / 0.25f) : 1f - Smooth((u - 0.25f) / 0.75f));
            }
            if (_kind != Kind.Hurt || t >= HurtSeconds) return 0f;
            if (t < HurtPushSeconds) return HurtAmplitude * Smooth(t / HurtPushSeconds);
            var v = (t - HurtPushSeconds) / (HurtSeconds - HurtPushSeconds);
            return HurtAmplitude * Mathf.Cos(v * Mathf.PI * 1.5f) * (1f - v); // 반대로 한 번 작게 튕긴 뒤 원위치
        }

        /// <summary>화면 배율. 1 = 기본, 1.6 = 사망 확대, 1/1.08 = 50킬 시야 108%.</summary>
        internal float Zoom(float now)
        {
            if (_failing) return Mathf.Lerp(1f, DeathZoom, DeathShare(now));
            var t = now - _killAt;
            if (t < 0f || t >= KillOutUntil) return 1f;
            var w = t < KillIn ? Smooth(t / KillIn) : t < KillHoldUntil ? 1f : 1f - Smooth((t - KillHoldUntil) / (KillOutUntil - KillHoldUntil));
            return Mathf.Lerp(1f, 1f / KillWidth, w);
        }

        // 사망 초점 비율: 확정 순간 바로 1, 유지 뒤 천천히 0
        float DeathShare(float now) => 1f - Smooth((now - _deathAt - DeathHold) / DeathReturn);

        static float Smooth(float u) => Mathf.SmoothStep(0f, 1f, u);

        void LateUpdate() => Apply(Time.unscaledTime);

        internal void OnDisable()
        {
            ShakePixels = Vector2.zero;
            if (_custom && _camera) _camera.ResetProjectionMatrix();
            _custom = false;
        }

        /// <summary>기본 투영에 줌·초점·흔들림을 얹습니다. 아무 연출도 없으면 기본 투영으로 되돌립니다.</summary>
        internal void Apply(float now)
        {
            if (!_camera) _camera = GetComponent<Camera>();
            var zoom = Zoom(now);
            var shake = ShakeAmount(now);
            var share = _failing && _focused ? DeathShare(now) : 0f;
            if (zoom == 1f && shake == 0f && share == 0f)
            {
                OnDisable();
                return;
            }
            _camera.ResetProjectionMatrix();
            var basis = _camera.projectionMatrix;
            var view = _camera.transform;
            var screen = new Vector2(Vector3.Dot(_shakeDirection, view.right), Vector3.Dot(_shakeDirection, view.up));
            screen = screen.sqrMagnitude > 1e-6f ? screen.normalized : Vector2.down; // 방향을 모르면 화면 아래
            var ndc = new Vector2(screen.x * shake * 2f / Mathf.Max(0.01f, _camera.aspect), screen.y * shake * 2f);
            var focus = Vector2.zero;
            if (share > 0f)
            {
                var clip = basis * _camera.worldToCameraMatrix * new Vector4(_focus.x, _focus.y, _focus.z, 1f);
                if (clip.w > 1e-4f) focus = new Vector2(clip.x, clip.y) / clip.w;
            }
            // 클립 공간에서 x' = zoom * (x - share * focus.x * w) + shake.x * w
            var s = Matrix4x4.identity;
            s.m00 = s.m11 = zoom;
            s.m03 = ndc.x - zoom * share * focus.x;
            s.m13 = ndc.y - zoom * share * focus.y;
            _camera.projectionMatrix = s * basis;
            _custom = true;
            ShakePixels = new Vector2(ndc.x * _camera.pixelWidth, ndc.y * _camera.pixelHeight) * 0.5f;
        }
    }
}
