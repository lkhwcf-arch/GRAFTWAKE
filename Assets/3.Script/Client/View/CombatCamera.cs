using N3.Client.Battle;
using N3.Client.Lan;
using N3.Shared.Content;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace N3.Client.View
{
    /// <summary>
    /// 전투 카메라 연출 v01 (COMBAT CAMERA 기획서 v01, 수치는 첫 플레이 테스트 제안값). 클라이언트만, 서버가 확정한 스냅샷 값만 씁니다.
    /// 카메라 위치·각도(씬의 PositionConstraint, 추적 완화는 CameraFollow)는 건드리지 않고 투영 행렬만 바꿉니다: 흔들림 = 화면 평행 이동, 줌 = 배율, 초점 = 화면 중심 이동. 회전 없음.
    /// - 피격: 내 HP 감소. 공격 방향은 스냅샷에 없어 화면 아래(중립)로.
    /// - 타격: 내 처치 수(Kills) 증가. 같은 공격(AttackCount)은 한 번, 방향은 내가 보는 방향의 반대.
    /// - 반동: 내 공격마다 무기별 크기·복귀 시간 (Kick). 부르는 쪽이 공격 시작 때 한 번. 산탄총은 짧고 강한 모션 블러도 (BlurShare).
    /// - 50킬: 팀 처치 수(TeamKills)의 50 단위가 오르면 MilestoneAt(HUD 색 전환)은 항상, 줌은 상위 상태가 없을 때만.
    /// - 사망 확정: Phase Failed. 쓰러진 사람들의 중점(없으면 나)으로 첫 프레임부터 바로 1.6배·초점(보간 없음), 1초 유지 뒤 1.5초에 걸쳐 천천히 원위치. 실패 화면 동안 흔들림 없음.
    /// 전투 화면(LanWorld)과 따로 카메라에 붙어 결과 화면에서 전투 화면이 꺼져도 유지되고, 이 컴포넌트가 꺼지면 기본 투영으로 돌아갑니다.
    /// shortcut: 50킬 감속(0.65배)은 서버가 정한 시작 시점이 없어 줌·HUD 만 (기획서 첫 빌드 기준), 서버 동기 시간 제어가 생기면 그쪽에서.
    /// shortcut: 맵 밖이 보일 때 확대 폭 제한은 맵 경계 자료가 없어 생략, 경계가 오면 Zoom 에서 제한.
    /// 화면 덧그림 (Overlay 가 켜진 동안, 결과 화면에서는 LanWorld 가 끔):
    /// - 내 HP 감소: 가장자리에 튀는 피, 체력이 낮으면 피 테두리 (BloodScreen, HUD 뒤). 내가 쓰러짐(팀이 살아 있어도): 사망 확대와 같은 확대·초점 + 쓰러짐 안내, 소생·재시작이면 사라짐.
    /// - 궁극기 시작(UltimateSecondsLeft 0 → 양수): 순간 흑백 뒤 천천히 원래 색. 비네트는 씬 전역 볼륨(0.4) 하나만 있어 같은 효과를 덮어써 조정 (겹치지 않음).
    /// shortcut: 궁극기는 팀 공유 값이라 누가 썼는지 스냅샷에 없어 두 화면 모두 흑백, 사용자 번호가 생기면 내 것만.
    /// shortcut: 쓰러짐 안내는 IMGUI, HUD 프리팹에 자리가 생기면 그쪽으로.
    /// </summary>
    [RequireComponent(typeof(Camera))]
    sealed class CombatCamera : MonoBehaviour
    {
        const float HurtAmplitude = 0.0045f, HurtSeconds = 0.16f, HurtPushSeconds = 0.03f; // 화면 높이 대비
        const float HitAmplitude = 0.0015f, HitSeconds = 0.08f, HitGap = 0.10f;
        // 무기 반동 (화면 높이 대비 크기, 원위치까지 초): 소총은 발사 간격(0.1초) 안에 돌아와 쌓이지 않음, 산탄총은 크고 길게, 칼은 시간만 둘 사이 (크기는 소총보다 작음)
        static readonly (float amplitude, float seconds) RifleKick = (0.0027f, 0.08f), ShotgunKick = (0.013f, 0.26f), BladeKick = (0.0020f, 0.15f);
        // 산탄총 실제 사격: 모션 블러를 강하게 켰다가 짧게 원복 (최대 유지, 사라지는 시간)
        const float BlurIntensity = 1f, BlurClamp = 0.15f, BlurHold = 0.03f, BlurFade = 0.1f;
        const float DeathZoom = 1.6f, DeathHold = 1f, DeathReturn = 1.5f;
        const uint KillStep = 50;
        const float KillWidth = 1.08f, KillIn = 0.18f, KillHoldUntil = 0.26f, KillOutUntil = 0.41f;
        const float GrayHold = 0.12f, GrayReturn = 0.9f;
        const float VignetteIntensity = 0.32f, VignetteSmoothness = 0.45f; // 씬 0.4 / 0.5: 피·흑백과 겹쳐 가장자리가 너무 어두워 살짝 낮춤
        /// <summary>50킬 줌 전체 길이 (실시간 초). 1인 테스트 감속이 같은 길이를 씁니다.</summary>
        internal const float KillSeconds = KillOutUntil;

        enum Kind { None, Hit, Hurt }

        Camera _camera;
        int _me;
        bool _has, _failing, _dying, _focused, _custom;
        uint _killStage;
        long _lastAttack = -1; // 이미 흔든 공격 번호 (늘어나기만 함)
        LanSnapshot _last;
        Kind _kind;
        float _shakeAt = float.NegativeInfinity, _hitAt = float.NegativeInfinity, _killAt = float.NegativeInfinity, _deathAt;
        float _grayAt = float.NegativeInfinity;
        Vector3 _shakeDirection, _focus, _kickDirection;
        (float amplitude, float seconds) _kick;
        float _kickAt = float.NegativeInfinity, _blurAt = float.NegativeInfinity;
        GameObject _post;
        Volume _gray, _blur;
        BloodScreen _blood;

        /// <summary>피·흑백·쓰러짐 안내를 그릴지. 결과 화면에서 끕니다.</summary>
        internal bool Overlay { get; set; } = true;
        /// <summary>내 최대 체력. 0(모름)이면 낮은 체력 테두리를 그리지 않습니다.</summary>
        internal int MaxHp { get; set; }
        /// <summary>쓰러짐·사망 띠의 둘째 줄 (LanWorld). 없으면 기본 안내.</summary>
        internal string Notice { get; set; }

        /// <summary>마지막으로 50킬 단계가 오른 때 (실시간). 줌이 생략돼도 바뀝니다.</summary>
        internal float MilestoneAt { get; private set; } = float.NegativeInfinity;
        /// <summary>흔들림으로 화면이 옮겨진 양(픽셀). 조준은 더하고(ScreenPointToRay), 머리 위 표시는 빼면(WorldToScreenPoint) 흔들림을 따라가지 않습니다.</summary>
        internal Vector2 ShakePixels { get; private set; }

        /// <summary>재생에 쓰기 시작한 스냅샷(HUD 와 같은 것). 같거나 이전 스텝은 무시합니다.</summary>
        internal void Read(in LanSnapshot s, int me, float now)
        {
            _me = me;
            if (s.Players == null) return;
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
                    if (mine.Hp < was.Hp) Hurt(was.Hp - mine.Hp, now); // 연속 피격은 진폭을 더하지 않고 다시 시작
                    // 나만 쓰러짐(팀은 계속): 사망 확정과 같은 확대·초점을 나에게. 실패 화면 중이면 그쪽이 우선
                    if (mine.Downed && !was.Downed && !_failing)
                    {
                        _dying = _focused = true;
                        _deathAt = now;
                        _focus = mine.Position;
                    }
                }
                if (s.UltimateSecondsLeft > 0f && before.UltimateSecondsLeft <= 0f) _grayAt = now;
                var stage = s.TeamKills / KillStep;
                if (stage < _killStage) _killStage = stage; // 누적이 되돌아가면 거기서부터 다시 (옛 단계에 막혀 50킬 연출이 빠지지 않게)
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
            if (s.Phase == LanPhase.Waiting) _dying = false; // 다시 시작
            if (!Calm(s)) _killAt = float.NegativeInfinity;
        }

        /// <summary>
        /// 내 공격이 실제로 맞음 (1인 테스트 판정처럼 이 PC 가 판정한 확정 명중만). 처치 흔들림과 같은 타격 흔들림이고, 최소 간격·피격 우선이라 겹쳐 커지지 않습니다.
        /// 네트워크 전투는 명중 신호가 없어 처치(Kills)로만 흔듭니다.
        /// </summary>
        internal void Strike(Vector3 direction, float now) => Hit(direction, now);

        /// <summary>내 공격 한 번의 반동 (무기별). 피격·타격 흔들림과 따로 더해지고, 멈추면 정한 시간 안에 원래 구도.</summary>
        /// <param name="forward">쏘거나 벤 방향. 화면은 총이면 반대로, 칼이면 휘두른 쪽으로 밀림</param>
        internal void Kick(PlayerBalance.Weapon weapon, Vector3 forward, float now)
        {
            _kick = weapon.IsBlade ? BladeKick : weapon.Pellets > 1 ? ShotgunKick : RifleKick;
            _kickDirection = BattleMath.Flat(weapon.IsBlade ? forward : -forward);
            _kickAt = now;
            if (!weapon.IsBlade && weapon.Pellets > 1) _blurAt = now;
        }

        /// <summary>산탄총 모션 블러 가중치 (1 → 0). 사망·쓰러짐 확대 중에는 없음.</summary>
        internal float BlurShare(float now)
        {
            var t = now - _blurAt;
            if (t < 0f || Focusing(now)) return 0f;
            return t < BlurHold ? 1f : 1f - Smooth((t - BlurHold) / BlurFade);
        }

        /// <summary>지금 반동 크기 (화면 높이 대비).</summary>
        internal float KickAmount(float now)
        {
            var t = now - _kickAt;
            if (t < 0f || t >= _kick.seconds || Focusing(now)) return 0f;
            var u = t / _kick.seconds;
            return _kick.amplitude * (u < 0.15f ? Smooth(u / 0.15f) : 1f - Smooth((u - 0.15f) / 0.85f));
        }

        void Hurt(float damage, float now)
        {
            Shake(Kind.Hurt, Vector3.zero, now);
            if (Blood) _blood.Splash(MaxHp > 0 ? damage / MaxHp : 0f, now);
        }

        /// <summary>화면 피. 카메라와 함께 꺼지고 지워짐.</summary>
        internal BloodScreen Blood => _blood ? _blood : _blood = BloodScreen.Create(transform);

        /// <summary>연출을 지우고, 다음 스냅샷을 기준으로 다시 시작합니다 (1인 테스트 미리보기 복귀).</summary>
        internal void Restart()
        {
            _has = false;
            _kind = Kind.None;
            _dying = false;
            _killAt = _grayAt = _kickAt = _blurAt = float.NegativeInfinity;
            if (_blood) _blood.Clear();
            if (_blur) _blur.weight = 0f; // 꺼진 채 불리면 LateUpdate 가 없어 직접 0
        }

        /// <summary>미리보기 (1인 테스트 버튼): 0 = 타격, 1 = 피격(화면 피 포함), 2 = 50킬, 3 = 궁극기 흑백. 처치 수·HP·공격 번호 기준은 건드리지 않습니다.</summary>
        internal void Preview(int kind, float now)
        {
            if (kind == 0)
            {
                _hitAt = now;
                Shake(Kind.Hit, Find(_last, out var mine) ? -BattleMath.Forward(mine.Yaw) : Vector3.zero, now);
            }
            else if (kind == 1) Hurt(MaxHp * 0.15f, now);
            else if (kind == 2)
            {
                MilestoneAt = now;
                if (!_has || Calm(_last)) _killAt = now;
            }
            else if (kind == 3) _grayAt = now;
        }

        /// <summary>최대 체력 대비 내 체력. 아직 모르면 1.</summary>
        internal float HpShare => MaxHp > 0 && _has && Find(_last, out var mine) ? Mathf.Clamp01(mine.Hp / MaxHp) : 1f;

        /// <summary>흑백 비율: 시작 순간 바로 1, 잠깐 유지 뒤 천천히 0.</summary>
        internal float GrayShare(float now)
        {
            var t = now - _grayAt;
            return t < 0f ? 0f : t < GrayHold ? 1f : 1f - Smooth((t - GrayHold) / GrayReturn);
        }

        /// <summary>내가 쓰러져 있는지 (받은 마지막 스냅샷 기준). 쓰러짐 안내를 보입니다.</summary>
        internal bool Downed(out float reviveLeft)
        {
            reviveLeft = 0f;
            if (!_has || !Find(_last, out var mine) || !mine.Downed) return false;
            reviveLeft = mine.ReviveSecondsLeft;
            return true;
        }

        /// <summary>내 사망이 확정됐는지 (CharacterMotion.PoseOf 와 같은 규칙).</summary>
        internal bool Dead => _has && Find(_last, out var mine)
            && CharacterMotion.PoseOf(mine.Downed, mine.ReviveSecondsLeft, _last.Phase == LanPhase.Failed, _last.FailReason) == CharacterMotion.Pose.Death;

        /// <summary>50킬 HUD 색 전환 비율 (1 → 0, 줌과 같은 길이).</summary>
        internal float FlashShare(float now)
        {
            var since = now - MilestoneAt;
            return since >= 0f && since < KillOutUntil ? 1f - since / KillOutUntil : 0f;
        }

        static bool Calm(in LanSnapshot s) => s.Phase != LanPhase.Failed && s.UltimateSecondsLeft <= 0f && !System.Array.Exists(s.Players, p => p.Downed);

        bool Find(in LanSnapshot s, out LanPlayerState player)
        {
            var count = _me == 0 || s.Players == null ? 0 : s.Players.Length;
            for (int i = 0; i < count; i++)
            {
                if (s.Players[i].Id != _me) continue;
                player = s.Players[i];
                return true;
            }
            player = default;
            return false;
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
            if (Focusing(now)) return 0f; // 실패 화면·내 쓰러짐 확대는 흔들림 없이 초점 고정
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
            if (Focusing(now)) return Mathf.Lerp(1f, DeathZoom, DeathShare(now));
            var t = now - _killAt;
            if (t < 0f || t >= KillOutUntil) return 1f;
            var w = t < KillIn ? Smooth(t / KillIn) : t < KillHoldUntil ? 1f : 1f - Smooth((t - KillHoldUntil) / (KillOutUntil - KillHoldUntil));
            return Mathf.Lerp(1f, 1f / KillWidth, w);
        }

        // 사망 초점 비율: 확정 순간 바로 1, 유지 뒤 천천히 0
        float DeathShare(float now) => 1f - Smooth((now - _deathAt - DeathHold) / DeathReturn);

        // 사망 확정 중, 또는 내가 쓰러진 뒤 확대가 원위치로 돌아오기 전
        bool Focusing(float now) => _failing || (_dying && now - _deathAt < DeathHold + DeathReturn);

        static float Smooth(float u) => Mathf.SmoothStep(0f, 1f, u);

        void LateUpdate()
        {
            var now = Time.unscaledTime;
            Apply(now);
            Post(now);
            if (Blood) _blood.Step(HpShare, Overlay, now);
        }

        void OnDestroy()
        {
            if (!_post) return;
            foreach (var volume in _post.GetComponents<Volume>()) Destroy(volume.sharedProfile);
            Destroy(_post);
        }

        // 전역 볼륨 셋 (씬 볼륨보다 우선): 비네트 조정(항상), 산탄총 모션 블러·흑백(비율만큼 가중치). 프로필은 OnDestroy 가 함께 지움
        void Post(float now)
        {
            if (!_post)
            {
                _post = new GameObject("CombatCamera Post");
                var vignette = Global(50f).sharedProfile.Add<Vignette>();
                vignette.intensity.Override(VignetteIntensity);
                vignette.smoothness.Override(VignetteSmoothness);
                _blur = Global(55f);
                var blur = _blur.sharedProfile.Add<MotionBlur>();
                blur.intensity.Override(BlurIntensity);
                blur.clamp.Override(BlurClamp);
                _gray = Global(60f);
                _gray.sharedProfile.Add<ColorAdjustments>().saturation.Override(-100f);
            }
            _blur.weight = BlurShare(now);
            _gray.weight = Overlay ? GrayShare(now) : 0f;
        }

        Volume Global(float priority)
        {
            var volume = _post.AddComponent<Volume>();
            volume.isGlobal = true;
            volume.priority = priority;
            volume.sharedProfile = ScriptableObject.CreateInstance<VolumeProfile>();
            return volume;
        }

        void Awake() => useGUILayout = false; // GUILayout 을 쓰지 않음: 매 프레임 배치 단계 생략

        void OnGUI()
        {
            if (!Overlay || Event.current.type != EventType.Repaint) return;
            GUI.depth = 10; // 1인 테스트 패널보다 뒤
            if (!Downed(out var left)) return;
            // 위쪽 가운데 좁은 띠: 캐릭터(화면 중앙)·HP·킬 숫자를 가리지 않음
            var band = new Rect(Screen.width * 0.225f, Screen.height * 0.07f, Screen.width * 0.55f, Screen.height * 0.17f);
            GUI.color = new Color(0f, 0f, 0f, 0.6f);
            GUI.DrawTexture(band, Texture2D.whiteTexture);
            GUI.color = Color.white;
            var size = Mathf.Max(16, Mathf.Min(Screen.height / 20, (int)(band.width / 12)));
            var title = new GUIStyle(GUI.skin.label) { fontSize = size, alignment = TextAnchor.MiddleCenter, fontStyle = FontStyle.Bold };
            title.normal.textColor = new Color(1f, 0.32f, 0.26f);
            var line = new GUIStyle(title) { fontSize = Mathf.Max(11, size / 2), fontStyle = FontStyle.Normal, wordWrap = true };
            line.normal.textColor = Color.white;
            var dead = Dead;
            GUI.Label(new Rect(band.x, band.y, band.width, band.height * 0.62f), dead ? "사망했습니다" : "쓰러졌습니다", title);
            GUI.Label(new Rect(band.x, band.y + band.height * 0.55f, band.width, band.height * 0.4f),
                Notice ?? (dead ? _last.FailReason : left > 0f && _last.Phase != LanPhase.Failed ? $"동료가 옆에서 E 를 누르고 있으면 일어납니다 · {left:0.0}초" : "전투 불능"), line);
        }

        internal void OnDisable()
        {
            ResetProjection();
            // 전역 볼륨이라 카메라가 꺼져도 남음: 발사 직후 꺼지면 블러가 걸린 채 멈추지 않게 즉시 끔
            _blurAt = float.NegativeInfinity;
            if (_blur) _blur.weight = 0f;
        }

        // Apply 는 연출이 없을 때마다 부름: 발사 첫 프레임(반동 0)에도 블러 시각을 지우지 않게 투영만 되돌림
        void ResetProjection()
        {
            ShakePixels = Vector2.zero;
            if (_custom && _camera) _camera.ResetProjectionMatrix();
            _custom = false;
        }

        // 바닥 방향이 화면에서 향하는 쪽. 방향을 모르면 화면 아래
        static Vector2 OnScreen(Transform view, Vector3 direction)
        {
            var screen = new Vector2(Vector3.Dot(direction, view.right), Vector3.Dot(direction, view.up));
            return screen.sqrMagnitude > 1e-6f ? screen.normalized : Vector2.down;
        }

        /// <summary>기본 투영에 줌·초점·흔들림을 얹습니다. 아무 연출도 없으면 기본 투영으로 되돌립니다.</summary>
        internal void Apply(float now)
        {
            if (!_camera) _camera = GetComponent<Camera>();
            var zoom = Zoom(now);
            var shake = ShakeAmount(now);
            var kick = KickAmount(now);
            var share = Focusing(now) && _focused ? DeathShare(now) : 0f;
            if (zoom == 1f && shake == 0f && kick == 0f && share == 0f)
            {
                ResetProjection();
                return;
            }
            _camera.ResetProjectionMatrix();
            var basis = _camera.projectionMatrix;
            var view = _camera.transform;
            var move = OnScreen(view, _shakeDirection) * shake + OnScreen(view, _kickDirection) * kick;
            var ndc = new Vector2(move.x * 2f / Mathf.Max(0.01f, _camera.aspect), move.y * 2f);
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
