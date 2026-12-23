using UnityEngine;

namespace N3.Client.Battle
{
    /// <summary>전투 화면이 실행 중에 만드는 프리팹·재질 (Assets/Resources/BattleAssets.asset). 씬에 없어도 빌드에 들어가게 여기서 참조합니다.</summary>
    public sealed class BattleAssets : ScriptableObject
    {
        static BattleAssets _loaded;

        public GameObject meleeMonster, rangedMonster;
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
        [Header("몬스터 피격 시 튀는 피")]
        [ColorUsage(false)] public Color monsterBloodColor = new Color32(226, 11, 22, 255);
        [Tooltip("0이면 원본 혈액 재질을 그대로 사용합니다.")]
        [Range(0f, 2f)] public float monsterBloodBrightness = 1f;
        [Tooltip("바닥에 남는 몬스터 혈흔의 색과 불투명도")]
        public Color monsterFloorBloodColor = new Color32(196, 8, 18, 245);

        internal static BattleAssets Get => _loaded != null ? _loaded : _loaded = Resources.Load<BattleAssets>("BattleAssets");
    }
}
