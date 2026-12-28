using N3.Client.View;
using UnityEngine;

namespace N3.Client.Battle
{
    /// <summary>전투 화면이 실행 중에 만드는 프리팹·재질 (Assets/Resources/BattleAssets.asset). 씬에 없어도 빌드에 들어가게 여기서 참조합니다.</summary>
    public sealed class BattleAssets : ScriptableObject
    {
        static BattleAssets _loaded;

        public GameObject meleeMonster, rangedMonster, laserMonster;
        [Header("Assets/GW_FX03")]
        public GameObject ember, furnace, afterlight, brass, crescent;
        [Tooltip("탄·살점 구슬에 쓰는 단색 재질")]
        public Material ball;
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
        [Header("몬스터 피격 피")]
        [Tooltip("몬스터 몸에서 튀는 피 색. 알파 = 밝기, 0이면 원본 혈액 재질 그대로")]
        public Color32 monsterBlood = new Color32(226, 11, 22, 255);
        [Tooltip("몬스터 바닥 혈흔 색·불투명도")]
        public Color32 monsterFloorBlood = new Color32(196, 8, 18, 245);

        internal static BattleAssets Get => _loaded != null ? _loaded : _loaded = Resources.Load<BattleAssets>("BattleAssets");
    }
}
