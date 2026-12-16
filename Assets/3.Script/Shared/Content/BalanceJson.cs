using System;
using System.IO;
using System.Linq;
using UnityEngine;

namespace N3.Shared.Content
{
    /// <summary>
    /// 기획 수치 JSON(GRAFTWAKE_PlayerBalance / GRAFTWAKE_MonsterBalance) 읽기. 로컬 1인 테스트 전용이며 proto 계약이 아닙니다.
    /// MapDesignJson 처럼 UserSettings/N3SoloTest 에 등록한 사본을 JsonUtility 로 읽습니다. 필드 이름은 JSON 과 같아야 합니다.
    /// </summary>
    public static class BalanceJson
    {
        public static string PlayerPath => Path.Combine(Path.GetDirectoryName(MapDesignJson.RegisteredPath), "player.json");
        public static string MonsterPath => Path.Combine(Path.GetDirectoryName(MapDesignJson.RegisteredPath), "monster.json");

        public static PlayerBalance ParsePlayer(string json, out string error)
        {
            var data = Read<PlayerBalance>(json, out error);
            if (data == null) return null;
            if (data.health.maxHp <= 0 || data.movement.baseSpeedUnitsPerSecond <= 0f || data.weapons.Length == 0)
                error = "health·movement·weapons 값이 없습니다. 플레이어 수치 JSON 인지 확인하세요.";
            else if (data.dash.durationSeconds <= 0f || data.stamina.maximum <= 0f)
                error = "dash.durationSeconds 와 stamina.maximum 은 0보다 커야 합니다.";
            else if (data.weapons.FirstOrDefault(w => w.attackIntervalSeconds <= 0f || (!w.IsBlade && (w.magazineSize <= 0 || w.projectileSpeedUnitsPerSecond <= 0f || w.rangeUnits <= 0f))
                || (w.IsBlade && (w.radiusUnits <= 0f || w.arcDegrees <= 0f))) is { } bad)
                error = $"무기 {bad.id}: 공격 간격·탄창·탄속·사거리(칼은 반경·각도)는 0보다 커야 합니다.";
            return error == null ? data : null;
        }

        public static MonsterBalance ParseMonsters(string json, out string error)
        {
            var data = Read<MonsterBalance>(json, out error);
            if (data == null) return null;
            if (data.Find("melee") == null || data.Find("ranged") == null)
                error = "monsters 에 melee·ranged 가 없습니다. 몬스터 수치 JSON 인지 확인하세요.";
            else if (data.monsters.FirstOrDefault(m => m.maxHp <= 0 || m.moveSpeedUnitsPerSecond <= 0f || m.attackStartRangeUnits <= 0f || m.attack.WindupSeconds <= 0f) is { } bad)
                error = $"몬스터 {bad.id}: HP·이동 속도·공격 시작 거리·준비 시간은 0보다 커야 합니다.";
            return error == null ? data : null;
        }

        static T Read<T>(string json, out string error) where T : class
        {
            error = null;
            try
            {
                return JsonUtility.FromJson<T>(json);
            }
            catch (ArgumentException e)
            {
                error = "JSON 형식 오류: " + e.Message;
                return null;
            }
        }
    }

    [Serializable]
    public sealed class PlayerBalance
    {
        public string sourceRevision = "";
        public Health health = new Health();
        public Movement movement = new Movement();
        public Stamina stamina = new Stamina();
        public Dash dash = new Dash();
        public float weaponSwitchSeconds;
        public Weapon[] weapons = new Weapon[0];
        public FleshPickup fleshPickup = new FleshPickup();
        public Ultimate ultimate = new Ultimate();

        [Serializable] public sealed class Health { public int maxHp, initialHp; public float defense, incomingDamageMultiplier = 1f, hitInvulnerabilitySeconds, hitStunSeconds; }
        [Serializable] public sealed class Movement { public float baseSpeedUnitsPerSecond, reloadMovementMultiplier = 1f, attackingMovementMultiplier = 1f; }
        [Serializable] public sealed class Stamina { public float maximum, regenPerRealSecond, regenDelaySeconds; }
        [Serializable] public sealed class Dash { public float cost, distanceUnits, durationSeconds, invulnerabilitySeconds, cooldownAfterEndSeconds; }
        [Serializable] public sealed class FleshPickup { public int itemsPerKill, hpPerItem; public float riseSeconds, travelSeconds; }
        [Serializable] public sealed class Ultimate { public float maxPoints, cost, durationRealSeconds, monsterTimeScale = 1f, soloSurvivorPointsPerNormalKill; }

        /// <summary>총과 칼이 같은 목록에 있어 한 클래스로 읽습니다. 없는 값은 0.</summary>
        [Serializable]
        public sealed class Weapon
        {
            public string id = "", trigger = "";
            public int slot;
            public float attackIntervalSeconds;
            public float damagePerBullet, damagePerPellet, spreadFullAngleDegrees, reloadSeconds, rangeUnits, projectileSpeedUnitsPerSecond;
            public float linearFalloffStartUnits, damageMultiplierAtMaxRange = 1f;
            public int pelletsPerShot, magazineSize;
            public float damagePerSwing, radiusUnits, arcDegrees, damageStartSeconds, damageEndSeconds;
            public float guardStartSeconds, guardEndSeconds, guardArcDegrees, guardRadiusUnits;

            public bool IsBlade => id == "blade";
            public bool Automatic => trigger == "automatic";
            public int Pellets => Mathf.Max(1, pelletsPerShot);
            public float ProjectileDamage => pelletsPerShot > 0 ? damagePerPellet : damagePerBullet;

            /// <summary>날아간 거리에 따른 탄 하나의 피해. 감쇠 시작 값이 없으면 그대로.</summary>
            public float DamageAt(float distance) => linearFalloffStartUnits <= 0f
                ? ProjectileDamage
                : ProjectileDamage * Mathf.Lerp(1f, damageMultiplierAtMaxRange, Mathf.InverseLerp(linearFalloffStartUnits, rangeUnits, distance));
        }
    }

    [Serializable]
    public sealed class MonsterBalance
    {
        public string sourceRevision = "";
        public Common common = new Common();
        public Monster[] monsters = new Monster[0];

        public Monster Find(string id) => monsters.FirstOrDefault(m => m.id == id);

        [Serializable] public sealed class Common { public float spawnWarningSeconds, postEmergenceAttackDelaySeconds; public bool invulnerableDuringEmergence; }

        [Serializable]
        public sealed class Monster
        {
            public string id = "";
            public int maxHp;
            public float moveSpeedUnitsPerSecond, attackStartRangeUnits;
            public bool requiresLineOfSight;
            public Attack attack = new Attack();
        }

        /// <summary>sector(근거리), projectileFan(원거리), instantBeam(레이저)을 한 클래스로 읽습니다. 없는 값은 0.</summary>
        [Serializable]
        public sealed class Attack
        {
            public string kind = "";
            public float damagePerHit, damagePerProjectile;
            public float trackingSeconds, directionLockedSeconds, windupSeconds, finalDirectionLockedSeconds;
            public float initialDelayMinSeconds, initialDelayMaxSeconds;
            public float radiusUnits, arcDegrees, activeSeconds, recoverySeconds;
            public float speedUnitsPerSecond, rangeUnits, fullWidthUnits, afterimageSeconds;
            public float minWindupStartToStartSeconds, minFireToNextWindupSeconds, minFireToFireSeconds;
            public float[] projectileAnglesDegrees = new float[0];
            public bool blockedByCover, blockableByBlade;

            /// <summary>공격 시작부터 판정(발사)까지.</summary>
            public float WindupSeconds => windupSeconds > 0f ? windupSeconds : trackingSeconds + directionLockedSeconds;
            /// <summary>그중 플레이어를 따라 도는 시간. 나머지는 방향 고정.</summary>
            public float TurnSeconds => windupSeconds > 0f ? windupSeconds - finalDirectionLockedSeconds : trackingSeconds;

            /// <summary>공격 시작부터 다음 공격을 시작할 수 있을 때까지. 세 가지 간격 규칙 중 있는 것과 판정·회복 시간 중 긴 쪽.</summary>
            public float CycleSeconds => Mathf.Max(WindupSeconds + activeSeconds + recoverySeconds, minWindupStartToStartSeconds,
                minFireToNextWindupSeconds > 0f ? WindupSeconds + minFireToNextWindupSeconds : 0f, minFireToFireSeconds);
        }
    }
}
