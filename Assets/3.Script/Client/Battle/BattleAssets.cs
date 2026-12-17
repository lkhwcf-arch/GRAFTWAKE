using UnityEngine;

namespace N3.Client.Battle
{
    /// <summary>전투 화면이 실행 중에 만드는 프리팹·재질 (Assets/Resources/BattleAssets.asset). 씬에 없어도 빌드에 들어가게 여기서 참조합니다.</summary>
    public sealed class BattleAssets : ScriptableObject
    {
        static BattleAssets _loaded;

        public GameObject meleeMonster, rangedMonster;
        public GameObject resultPanel;
        public BattleHud battleHud;
        [Header("Assets/GW_FX03")]
        public GameObject ember, furnace, afterlight, brass, crescent;
        [Tooltip("탄·살점 구슬에 쓰는 단색 재질")]
        public Material ball;

        internal static BattleAssets Get => _loaded != null ? _loaded : _loaded = Resources.Load<BattleAssets>("BattleAssets");
    }
}
