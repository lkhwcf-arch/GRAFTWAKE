using System;
using N3.Client.Battle;
using N3.Client.Testing;
using N3.Shared.Content;
using UnityEngine;
using Object = UnityEngine.Object;

namespace N3.Client.Lan
{
    /// <summary>받은 상태대로 플레이어 한 명을 보여 줍니다. 씬의 테스트 큐브에 붙은 캐릭터를 복제해 씁니다. 판정은 하지 않습니다.</summary>
    sealed class LanPlayerView
    {
        internal readonly int Id;
        internal readonly Transform Root;
        internal readonly PlayerWeapons Weapons;
        internal LanPlayerState State { get; private set; }

        readonly CharacterMotion _motion;
        readonly PlayerBalance _data;
        readonly RageAura _aura;
        bool _shown;

        internal LanPlayerView(in LanPlayerState state, Transform cube, Transform character, PlayerBalance data, Transform parent)
        {
            Id = state.Id;
            _data = data;
            Root = new GameObject("P" + Id).transform;
            Root.SetParent(parent, false);
            Root.SetPositionAndRotation(cube.position, cube.rotation);
            var body = Object.Instantiate(character, character.position, character.rotation, Root);
            body.localScale = character.lossyScale;
            body.gameObject.SetActive(true);
            Root.position = state.Position;
            Weapons = body.GetComponentInChildren<PlayerWeapons>();
            body.GetComponentInChildren<Animator>().Update(0f);
            _motion = new CharacterMotion(Root);
            _aura = RageAura.Create(Root, data.rage);
        }

        internal PlayerBalance.Weapon Weapon => Array.Find(_data.weapons, w => w.slot == State.WeaponSlot) ?? _data.weapons[0];
        internal Vector3 Chest => Root.position + Vector3.up * (LanPlayer.ShotHeight - LanPlayer.Height * 0.5f);

        /// <param name="aimYaw">내 캐릭터는 마우스 방향을 바로 보여 줌. null 이면 받은 방향</param>
        /// <returns>이번에 공격을 시작했으면 true (연출용)</returns>
        /// <param name="pose">CharacterMotion.PoseOf (서버가 확정한 쓰러짐·사망)</param>
        internal bool Show(in LanPlayerState from, in LanPlayerState to, float t, float seconds, float? aimYaw, CharacterMotion.Pose pose)
        {
            var before = State;
            State = to;
            var yaw = aimYaw.HasValue && !to.Downed ? aimYaw.Value : Mathf.LerpAngle(from.Yaw, to.Yaw, t);
            // 순간 이동(맵 밖 낙하 뒤 시작방 복귀 등)은 사이를 쓸고 지나가거나 달리기로 보이지 않게 바로 도착 위치 (CameraFollow.SnapDistance 와 같은 기준)
            var teleport = (to.Position - from.Position).sqrMagnitude > View.CameraFollow.SnapDistance * View.CameraFollow.SnapDistance;
            Root.SetPositionAndRotation(teleport ? to.Position : Vector3.Lerp(from.Position, to.Position, t), Quaternion.Euler(0f, yaw, 0f));
            var velocity = seconds > 0f && !to.Downed && !teleport ? BattleMath.Flat(to.Position - from.Position) / seconds : Vector3.zero;
            if (velocity.sqrMagnitude < 0.01f) velocity = Vector3.zero;
            // 대시 중에도 달리기 애니메이션의 재생 속도는 기본 이동 속도에 맞춥니다.
            _motion.Show(Vector3.ClampMagnitude(velocity, _data.movement.baseSpeedUnitsPerSecond), Root.forward);

            if (!_shown || to.WeaponSlot != before.WeaponSlot)
            {
                if (Enum.TryParse(Weapon.id, true, out PlayerWeapons.Kind kind)) Weapons.Equip(kind, _shown ? _data.weaponSwitchSeconds : 0f);
            }
            if (to.Reloading != before.Reloading)
            {
                if (to.Reloading && pose == CharacterMotion.Pose.Standing) Weapons.Reload(Weapon.reloadSeconds);
                else Weapons.StopReload();
            }
            _aura.Show(to.Downed ? 0f : to.Rage);
            _motion.ShowPose(pose); // 장전 중 쓰러지면 여기서 장전 동작도 멈춤
            if (_shown && to.Hp < before.Hp)
            {
                BattleFx.Spark(Chest, Root.forward, 0.8f);
                BattleFx.CreatureHit(Chest, Root.forward, 0.5f); // 쓰러진 피해도 이 한 번만 (쓰러짐에 따로 없음)
                HitFlash.Play(Root.gameObject);
                if (to.Downed) Splatter(Root.position);
                else _motion.ShowHit();
            }
            if (Dashed(_shown, before, to, _data.dash.cost))
                BattleFx.Dash(Root, Root.position + Vector3.down * (LanPlayer.Height * 0.5f), to.Position - from.Position);
            var attacked = _shown && to.AttackCount != before.AttackCount;
            _shown = true;
            if (attacked && Weapon.IsBlade) BattleFx.Slash(Chest, Root.forward, Weapon.radiusUnits);
            return attacked;
        }

        /// <summary>
        /// 스냅샷에 대시가 없어 스태미나로 봄: 스태미나는 대시로만 줄어듦(LanPlayer·ServerPlayer). 거부된 대시(경직·후딜·부족)는 안 줄어 연출 없음.
        /// 처음 받은 상태·쓰러짐은 제외, 회복·소생·다시 시작은 늘기만 함. 같은 스냅샷이 이어지는 동안은 before == to 라 한 번만.
        /// </summary>
        internal static bool Dashed(bool shown, in LanPlayerState before, in LanPlayerState to, float cost) =>
            shown && !to.Downed && before.Id == to.Id && before.Stamina - to.Stamina >= cost * 0.5f;

        /// <summary>플레이어가 쓰러진 자리의 바닥 피 (1인 테스트도 같이 씀).</summary>
        internal static void Splatter(Vector3 at)
        {
            CombatFx.Blood(at, 3.6f, true, 20f);
            CombatFx.Blood(at, 2.6f, false, 20f);
        }

        /// <summary>총 한 번 발사: 총구 화염과 반동. 총구 위치를 돌려줘 보이는 탄이 거기서 나옴 (칼·맨손이면 null).</summary>
        internal Vector3? ShowShot()
        {
            Vector3? at = null;
            if (Weapons.TryGetMuzzle(out var muzzle))
            {
                at = muzzle;
                BattleFx.Shoot(muzzle, Root.forward, Weapon.Pellets > 1, Weapons.transform);
            }
            Weapons.Recoil();
            return at;
        }

        /// <summary>제자리에 섬 (승강기를 타고 가는 동안).</summary>
        internal void Stand() => _motion.Show(Vector3.zero, Root.forward);

        internal void Remove() => Object.Destroy(Root.gameObject);
    }
}
