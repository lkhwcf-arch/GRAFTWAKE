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
        readonly Animator _animator;
        readonly PlayerBalance _data;
        readonly int _standing;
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
            _animator = body.GetComponentInChildren<Animator>();
            _animator.Update(0f);
            _standing = _animator.GetCurrentAnimatorStateInfo(0).shortNameHash;
            _motion = new CharacterMotion(Root);
        }

        internal PlayerBalance.Weapon Weapon => Array.Find(_data.weapons, w => w.slot == State.WeaponSlot) ?? _data.weapons[0];
        internal Vector3 Chest => Root.position + Vector3.up * (LanPlayer.ShotHeight - LanPlayer.Height * 0.5f);

        /// <param name="aimYaw">내 캐릭터는 마우스 방향을 바로 보여 줌. null 이면 받은 방향</param>
        /// <returns>이번에 공격을 시작했으면 true (연출용)</returns>
        internal bool Show(in LanPlayerState from, in LanPlayerState to, float t, float seconds, float? aimYaw)
        {
            var before = State;
            State = to;
            var yaw = aimYaw.HasValue && !to.Downed ? aimYaw.Value : Mathf.LerpAngle(from.Yaw, to.Yaw, t);
            Root.SetPositionAndRotation(Vector3.Lerp(from.Position, to.Position, t), Quaternion.Euler(0f, yaw, 0f));
            var velocity = seconds > 0f && !to.Downed ? BattleMath.Flat(to.Position - from.Position) / seconds : Vector3.zero;
            if (velocity.sqrMagnitude < 0.01f) velocity = Vector3.zero;
            // 대시 중에도 달리기 애니메이션의 재생 속도는 기본 이동 속도에 맞춥니다.
            _motion.Show(Vector3.ClampMagnitude(velocity, _data.movement.baseSpeedUnitsPerSecond), Root.forward);

            if (!_shown || to.WeaponSlot != before.WeaponSlot)
            {
                if (Enum.TryParse(Weapon.id, true, out PlayerWeapons.Kind kind)) Weapons.Equip(kind, _shown ? _data.weaponSwitchSeconds : 0f);
            }
            if (to.Reloading != before.Reloading)
            {
                if (to.Reloading) Weapons.Reload(Weapon.reloadSeconds);
                else Weapons.StopReload();
            }
            if (to.Downed != (_shown && before.Downed)) ShowDowned(to.Downed);
            if (_shown && to.Hp < before.Hp) BattleFx.Spark(Chest, Root.forward, 0.8f);
            var attacked = _shown && to.AttackCount != before.AttackCount;
            _shown = true;
            if (attacked && Weapon.IsBlade) BattleFx.Slash(Chest, Root.forward, Weapon.radiusUnits);
            return attacked;
        }

        // 무기 자세(팔 레이어·조준)를 끄고 쓰러진 자세로, 일어나면 되돌림
        void ShowDowned(bool downed)
        {
            Weapons.enabled = !downed;
            for (int layer = 1; layer < _animator.layerCount && downed; layer++) _animator.SetLayerWeight(layer, 0f);
            _animator.CrossFadeInFixedTime(downed ? Animator.StringToHash("10_Down") : _standing, 0.15f, 0);
        }

        /// <summary>총 한 번 발사: 총구 화염과 반동.</summary>
        internal void ShowShot()
        {
            if (Weapons.TryGetMuzzle(out var muzzle)) BattleFx.Shoot(muzzle, Root.forward, Weapon.Pellets > 1, Weapons.transform);
            Weapons.Recoil();
        }

        internal void Remove() => Object.Destroy(Root.gameObject);
    }
}
