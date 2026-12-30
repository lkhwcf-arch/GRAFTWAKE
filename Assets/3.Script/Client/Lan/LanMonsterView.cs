using System;
using N3.Client.Battle;
using N3.Shared.Content;
using UnityEngine;
using Object = UnityEngine.Object;

namespace N3.Client.Lan
{
    /// <summary>받은 상태대로 몬스터 한 마리를 보여 줍니다. 판정은 하지 않습니다.</summary>
    sealed class LanMonsterView
    {
        // 재생 속도 1일 때 Run 클립의 이동 속도(Unity_KR.txt 값 × 프리팹 배율). 실제 속도에 맞춰 재생 속도를 바꿈
        const float MeleeStride = 0.66f * 4.5f, RangedStride = 1.05f * 3f;
        internal const float LaserStride = 3.5f; // Monster05: 발 없이 기어서 미끄러짐이 안 보임. 데이터 이동 속도에서 Run 이 원래 속도
        const float BiteSeconds = 0.45f; // Attack 클립에서 입이 가장 앞에 나오는 시점. 판정(발사) 순간에 맞춤
        internal const float ChargerStride = 2.7f;
        internal const float GrabberStride = 2.43f * 1.7f;
        internal const float GrabHoldSeconds = 0.25f; // Attack 클립에서 팔이 다 뻗은 시점. 팔이 나가 있는 동안 여기서 멈춰 둠
        internal const float ChargeStartSeconds = 0.6f; // ChargeStart 클립 길이. 끝나는 순간 달리기 시작
        internal const float LaserFireSeconds = 1.4f; // Monster05 Attack 클립은 조준 시작부터 들어 있고 이때 발사
        static readonly int SpeedId = Animator.StringToHash("Speed");

        internal readonly uint Id;

        MonsterArrival _arrival;
        readonly Transform _root, _mouth;
        readonly Animator _animator;
        readonly Renderer[] _renderers;
        readonly BattleLine _line;
        readonly GrabberArm _arm; // 포획형만
        readonly MonsterBalance.Attack _attack;
        readonly MonsterKind _kind;
        readonly bool _ranged, _laser; // _ranged: 원거리 몸통 크기(원거리·레이저·포획)
        bool _visible, _bit = true, _charging;
        float _hp, _attackTime = float.PositiveInfinity, _hitShownAt = -1f, _beamUntil;
        uint _attacks;

        internal LanMonsterView(in LanMonsterState state, MonsterBalance balance, Transform parent, GWShadowPool shadows)
        {
            Id = state.Id;
            _kind = state.Kind;
            _ranged = _kind == MonsterKind.Ranged || _kind == MonsterKind.Laser || _kind == MonsterKind.Grabber;
            _laser = _kind == MonsterKind.Laser;
            _attack = balance.Find(LanMonster.DataId(_kind)).attack;
            _root = MonsterArrival.Model(BattleAssets.Get.Monster(LanMonster.DataId(_kind)), state.Position, Quaternion.Euler(0f, state.Yaw, 0f), parent, shadows, _ranged, out _arrival);
            _root.name = $"{state.Kind} {Id}";
            _animator = _root.GetComponentInChildren<Animator>();
            _animator.cullingMode = AnimatorCullingMode.CullUpdateTransforms; // 화면 밖: 상태(트리거)는 돌고 뼈 갱신만 생략
            _renderers = Array.FindAll(_root.GetComponentsInChildren<Renderer>(), r => !(r is LineRenderer)); // 레이저 모델의 촉수 빛(SiphonLaser)은 스스로 켜고 끔
            var mouth = _laser ? "Muzzle" : _ranged ? "Neck4" : "Maw";
            _mouth = Array.Find(_root.GetComponentsInChildren<Transform>(), t => t.name == mouth);
            _hp = state.Hp;
            _attacks = state.AttackCount;
            _line = new BattleLine(_root);
            _arm = _root.GetComponentInChildren<GrabberArm>();
            SetVisible(false);
            _line.Sector(_root.position + Vector3.up * 0.05f, Vector3.forward, Radius, 360f, new Color(1f, 0.3f, 0.2f));
        }

        float Radius => _kind == MonsterKind.Charger ? LanMonster.ChargerRadius : _ranged ? LanMonster.RangedRadius : LanMonster.MeleeRadius;
        float Stride => _kind switch
        {
            MonsterKind.Ranged => RangedStride,
            MonsterKind.Laser => LaserStride,
            MonsterKind.Charger => ChargerStride,
            MonsterKind.Grabber => GrabberStride,
            _ => MeleeStride,
        };

        // 어느 카메라(그림자 포함)에든 그려지고 있음
        bool OnScreen
        {
            get
            {
                foreach (var r in _renderers)
                    if (r && r.isVisible) return true;
                return false;
            }
        }
        internal Vector3 Position => _root.position;
        Vector3 Chest => _root.position + Vector3.up * LanPlayer.ShotHeight;

        void SetVisible(bool visible)
        {
            _visible = visible;
            _animator.enabled = visible; // 켜지는 순간 Spawn 동작이 처음부터 나옴
            if (visible && _laser) _animator.Play("Spawn"); // Monster05 는 기본 상태가 Idle
            foreach (var r in _renderers) r.enabled = visible;
        }

        /// <param name="seconds">두 상태 사이의 시간. 0 이면 멈춰 있음</param>
        /// <param name="timeScale">궁극기 동안의 몬스터 시간 배율</param>
        /// <param name="threat">맞은 쪽을 정할 때 쓰는 가장 가까운 플레이어 위치</param>
        /// <param name="held">포획형에게 붙잡힌 사람의 가슴 위치 (없으면 null)</param>
        internal void Show(in LanMonsterState from, in LanMonsterState to, float t, float seconds, float timeScale, Vector3 threat, Vector3? held)
        {
            _root.SetPositionAndRotation(Vector3.Lerp(from.Position, to.Position, t), Quaternion.Euler(0f, Mathf.LerpAngle(from.Yaw, to.Yaw, t), 0f));
            if (!_visible)
            {
                if (!to.Emerged)
                {
                    _arrival.Warn(Time.deltaTime * timeScale);
                    return;
                }
                if (to.AttackCount != 0) _arrival.Stop();
                SetVisible(true);
                _line.Hide();
            }
            if (to.AttackCount != _attacks || to.Hp < _hp ||
                seconds > 0f && BattleMath.Flat(to.Position - from.Position).sqrMagnitude > 9f * seconds * seconds)
                _arrival.Stop();
            else _arrival.Advance(Time.deltaTime * timeScale);
            if (to.AttackCount != _attacks)
            {
                _attacks = to.AttackCount;
                _attackTime = 0f;
                _bit = false;
                if (_arm) _animator.SetTrigger("Warn");
            }
            else _attackTime += Time.deltaTime * timeScale;
            var speed = seconds > 0f ? BattleMath.Flat(to.Position - from.Position).magnitude / seconds : 0f;
            if (speed < 0.3f) speed = 0f; // 겹침을 피해 조금 밀리는 것은 걷기로 보지 않음
            if (_kind == MonsterKind.Charger) ShowCharge(speed);
            else if (_kind == MonsterKind.Grabber) ShowGrab(held);
            else ShowAttack();
            if (_charging) speed = 0f; // 돌진 동작은 걸음 속도에 맞추지 않음
            _animator.SetFloat(SpeedId, speed);
            _animator.speed = ArmPinned(_arm, _attackTime - _attack.WindupSeconds) ? 0f : speed > 0f ? speed / Stride : timeScale;

            if (to.Hp < _hp)
            {
                _animator.SetTrigger("Hit");
                HitFlash.Play(_root.gameObject);
                if (Time.time - _hitShownAt >= 0.05f)
                {
                    _hitShownAt = Time.time;
                    var side = BattleMath.Flat(threat - _root.position).normalized;
                    if (OnScreen) // 화면 밖이면 금방 끝나는 불꽃·피 줄기는 만들지 않음
                    {
                        BattleFx.Spark(Chest + side * Radius, side, 0.7f, 1f);
                        BattleFx.MonsterHit(Chest + side * Radius, side);
                    }
                }
            }
            _hp = to.Hp;
        }

        Color AimColor => _attackTime < _attack.TurnSeconds ? new Color(1f, 0.8f, 0.2f) : new Color(1f, 0.2f, 0.1f); // 노랑 조준 중, 빨강 방향 고정

        // 바닥 경고선: 판정 폭 그대로, 벽까지
        void ShowLane(float halfWidth, float front)
        {
            var length = _attack.blockedByCover ? BattleMath.ClearDistance(Chest, _root.forward, _attack.rangeUnits + front) : _attack.rangeUnits + front;
            var floor = _root.position + Vector3.up * 0.1f;
            _line.Lane(floor, floor + _root.forward * length, halfWidth * 2f, AimColor);
        }

        // 준비 동안 경로를 보이고, 사거리 끝이나 벽에서 멈추면(위치가 안 변함) 멈추는 동작 한 번
        void ShowCharge(float speed)
        {
            if (!_bit && _attackTime >= _attack.WindupSeconds - ChargeStartSeconds)
            {
                _bit = _charging = true;
                _animator.ResetTrigger("Impact");
                _animator.SetTrigger("ChargeStart");
            }
            if (_attackTime < _attack.WindupSeconds)
            {
                ShowLane(_attack.radiusUnits, Radius);
                return;
            }
            _line.Hide();
            var ran = _attackTime - _attack.WindupSeconds;
            if (!_charging || ran < 0.15f || speed >= 1f && ran < _attack.rangeUnits / _attack.speedUnitsPerSecond + 0.1f) return;
            _charging = false;
            _animator.SetTrigger("Impact");
        }

        internal static bool ArmPinned(GrabberArm arm, float sinceFire) => arm && arm.Out && sinceFire >= GrabHoldSeconds;

        // 준비 동안 바닥 경고선, 그 뒤 곧게 뻗는 팔. 붙잡으면 그 사람까지 이어짐
        void ShowGrab(Vector3? held)
        {
            if (!_bit && _attackTime >= _attack.WindupSeconds)
            {
                _bit = true;
                _animator.SetTrigger("Attack");
            }
            if (_attackTime < _attack.WindupSeconds)
            {
                ShowLane(GrabHold.ArmRadius, LanMonster.BodyFront);
                return;
            }
            _line.Hide();
            var hand = Chest + _root.forward * LanMonster.BodyFront; // 판정에서 팔이 시작하는 곳
            var reach = (_attackTime - _attack.WindupSeconds) * _attack.speedUnitsPerSecond;
            if (held.HasValue) _arm.Reach(held.Value);
            else if (reach < _attack.rangeUnits && reach < BattleMath.ClearDistance(hand, _root.forward, _attack.rangeUnits)) _arm.Reach(hand + _root.forward * reach);
            else _arm.Return();
        }

        void ShowAttack()
        {
            if (!_bit && _attackTime >= _attack.WindupSeconds - (_laser ? LaserFireSeconds : BiteSeconds))
            {
                _bit = true;
                _animator.SetTrigger("Attack");
            }
            if (_laser)
            {
                if (Time.time < _beamUntil) return; // 광선 잔상
                if (_attackTime >= _attack.WindupSeconds) { _line.Hide(); return; }
                // 조준선: 노랑 조준 중, 빨강 방향 고정. 길이는 벽까지
                var mouth = Mouth;
                var length = _attack.blockedByCover ? BattleMath.ClearDistance(mouth, _root.forward, _attack.rangeUnits) : _attack.rangeUnits;
                _line.Segment(mouth, mouth + _root.forward * length, 0.05f, AimColor);
                return;
            }
            if (_ranged) return;
            if (_attackTime > _attack.WindupSeconds + _attack.activeSeconds) _line.Hide();
            else // 노랑: 조준 중, 빨강: 방향 고정
                _line.Sector(Chest, _root.forward, _attack.radiusUnits + LanMonster.BodyFront, _attack.arcDegrees, AimColor);
        }

        Vector3 Mouth => _mouth ? _mouth.position + _root.forward * (_laser ? 0f : 0.3f) : Chest;

        internal void ShowShot() => BattleFx.Spark(Mouth, _root.forward, 0.9f);

        /// <summary>서버가 쏜 레이저 광선 (판정은 끝남). 잔상 시간만큼 보여 줍니다.</summary>
        internal void ShowBeam(Vector3 origin, Vector3 end)
        {
            _beamUntil = Time.time + Mathf.Max(0.1f, _attack.afterimageSeconds);
            var mouth = Mouth; // 판정 원점은 몸 앞이라, 그림은 모델의 발사 지점에서 시작
            _line.Segment(mouth, end, _attack.fullWidthUnits, new Color(1f, 0.15f, 0.1f));
            BattleFx.Burst(mouth, (end - mouth).normalized, 0.7f);
            BattleFx.Spark(end, (origin - end).normalized, 0.9f);
        }

        /// <param name="from">죽인 사람 위치: 반대쪽으로 밀려나며 쓰러짐</param>
        internal void Die(Vector3 from)
        {
            var push = MonsterDeath.Away(_root, from);
            _arrival.Stop();
            _line.Hide();
            BattleFx.Burst(Chest, _root.forward, 0.9f, 3f);
            // 죽인 피해는 HP 감소 상태 없이 사라짐으로만 옴: 여기서 한 번, 일반 피격보다 크게. 나오기 전·화면 밖이면 생략
            if (_visible && OnScreen) BattleFx.MonsterHit(Chest, push, true);
            if (!_visible) SetVisible(true);
            _animator.speed = 1f;
            _animator.SetFloat(SpeedId, 0f);
            _animator.ResetTrigger("Attack"); // 죽은 뒤 공격 동작이 나오지 않게
            if (_arm)
            {
                _animator.ResetTrigger("Warn");
                _arm.Return();
            }
            if (_kind == MonsterKind.Charger) _animator.ResetTrigger("ChargeStart");
            _animator.SetInteger("DeathIndex", MonsterDeath.Clip(LanMonster.DataId(_kind), _root.InverseTransformDirection(push)));
            _animator.SetTrigger("Die");
            MonsterDeath.Push(_root, LanMonster.DataId(_kind), Chest, push, Radius);
            Object.Destroy(_root.gameObject, 2.5f);
        }
    }
}
