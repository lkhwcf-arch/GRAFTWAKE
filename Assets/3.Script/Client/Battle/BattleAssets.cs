using N3.Client.View;
using UnityEngine;

namespace N3.Client.Battle
{
    /// <summary>전투 화면이 실행 중에 만드는 프리팹·재질 (Assets/Resources/BattleAssets.asset). 씬에 없어도 빌드에 들어가게 여기서 참조합니다.</summary>
    public sealed class BattleAssets : ScriptableObject
    {
        static BattleAssets _loaded;

        public GameObject meleeMonster, rangedMonster, laserMonster, chargerMonster, grabberMonster;
        [Header("Assets/GW_FX03")]
        public GameObject ember, furnace, crescent;
        [Tooltip("탄·살점 구슬에 쓰는 단색 재질")]
        public Material ball;
        [Header("Assets/RVFX (Gun VFX Pack)")]
        [Tooltip("MuzzleFlash_01 (Trail 없는 것): 소총 총구 화염. 로컬 +Z 앞, +Y 위. 비우면 생략")]
        public GameObject rifleFlash;
        [Tooltip("MuzzleFlash_02 (Trail 없는 것): 산탄총 총구 화염. 로컬 +Z 앞, +Y 위. 비우면 생략")]
        public GameObject shotgunFlash;
        [Tooltip("탄피: 루트가 WorldSpace ParticleSystem. 한 발에 Emit(1) 하나. 로컬 +Z 사격 방향, +X 무기 위. 비우면 생략")]
        public GameObject rifleShell, shotgunShell;
        [Tooltip("금속 명중 불꽃 (+Z 가 면 바깥). 맵 콜라이더에 맞았을 때만. 비우면 생략")]
        public GameObject gunImpact;
        [Tooltip("Simple 금속 탄흔 데칼 (+Z 가 면 바깥, 단면 메시). 맵 콜라이더에 맞았을 때만. 비우면 생략")]
        public GameObject gunDecal;
        [Tooltip("MuzzleFlash_BulletTrail.mat: 플레이어 탄 선 (복사해서 씀). 비우면 단색 구")]
        public Material gunTrail;
        [Tooltip("BulletGlow.mat: 플레이어 탄 선을 감싸는 번지는 빛 (더하기). 비우면 생략")]
        public Material gunGlow;
        [Header("Assets/GW_CombatFX")]
        [Tooltip("01_DashBurst: 대시 1회 (0.59초, +Z 가 대시 방향, 발 기준)")]
        public GameObject dashBurst;
        [Tooltip("03_MonsterOrb: 원거리 몬스터 탄 (반복). 비우면 단색 구")]
        public GameObject monsterOrb;
        [Header("Assets/KriptoFX/VolumetricBloodFX/Prefabs")]
        [Tooltip("실제 피해 때 몸에서 한쪽으로 왈칵 튀는 피 (줄기 하나짜리). 매번 하나를 골라 씀. 비우면 생략")]
        public GameObject[] bloodGush;
        [Header("Assets/GW_Link")]
        [Tooltip("GW_GraftLink: 1P·2P 가슴 사이 생체 연결선 (거리 3단계). 비우면 생략")]
        public GraftLink graftLink;
        [Header("Assets/1.Scene/Stage1")]
        [Tooltip("BattleRig: Stage1 의 플레이어(테스트 큐브)와 따라가는 카메라 묶음. 플레이어가 없는 씬(2스테이지)에 도착할 때 놓음")]
        public GameObject battleRig;
        [Header("화면 피 (BloodScreen)")]
        [Tooltip("Screen Damage 의 Bloody Frame: 체력이 낮을 때 테두리. 비우면 화면 피 생략")]
        public Texture2D bloodFrame;
        [Tooltip("ScreenSplat: 피격 때 튀는 핏자국 (2 x 2칸, 색 포함). 비우면 화면 피 생략")]
        public Texture2D bloodSplat;
        [Header("몬스터 피격 피")]
        [Tooltip("몬스터 몸에서 튀는 피 색. 알파 = 밝기, 0이면 원본 혈액 재질 그대로")]
        public Color32 monsterBlood = new Color32(226, 11, 22, 255);

        /// <summary>몬스터 모델. id 는 수치 JSON 의 id (melee·ranged·laser·charger·grabber).</summary>
        internal GameObject Monster(string id) => id switch
        {
            "ranged" => rangedMonster,
            "laser" => laserMonster,
            "charger" => chargerMonster,
            "grabber" => grabberMonster,
            _ => meleeMonster,
        };

        internal static BattleAssets Get => _loaded != null ? _loaded : _loaded = Resources.Load<BattleAssets>("BattleAssets");
    }
}
