using System;
using System.IO;
using UnityEngine;

namespace N3.Shared.Content
{
    /// <summary>
    /// 기획 맵 설계 JSON(N3 content/n3.v1.MapDefinition/*_DESIGN_PROPOSAL_*.json) 중 로컬 1인 테스트와 LAN 전투에 쓰는 값만 읽습니다.
    /// proto 계약이 아니라(status: design_only_not_validated_against_proto) ContentStore 대신 JsonUtility 로 읽고, 모르는 필드는 무시합니다.
    /// 1인 테스트 등록 위치는 UserSettings/N3SoloTest/map.json (git 제외, 각자 PC 전용). 등록은 N3 > 로컬 1인 테스트 창에서 합니다.
    /// LAN 전투는 빌드에 들어가는 Assets/Resources/Balance/stage_01_01.json 을 씁니다 (Load).
    /// </summary>
    [Serializable]
    public sealed class MapDesignJson
    {
        /// <summary>EditorPrefs 키. 켜져 있으면 Stage1 Play 때 1인 테스트가 돌아갑니다.</summary>
        public const string EnabledPrefKey = "N3.SoloTest.Enabled";

        public static string RegisteredPath =>
            Path.GetFullPath(Path.Combine(Application.dataPath, "..", "UserSettings", "N3SoloTest", "map.json"));

        public string schemaVersion = "";
        public string mapId = "";
        public float startDelaySeconds;
        public float interWaveDelaySeconds;
        public SpawnPolicy spawnPolicy = new SpawnPolicy();
        public ClearPolicy clearPolicy = new ClearPolicy();
        public ObjectivePressure objectivePressure = new ObjectivePressure();
        public DownedPolicy downedPolicy = new DownedPolicy();
        public Validation validation = new Validation();
        public Music music = new Music();

        /// <summary>LAN 전투용. 파일이 없거나 틀리면 예외.</summary>
        public static MapDesignJson Load()
        {
            var asset = Resources.Load<TextAsset>("Balance/stage_01_01");
            if (asset == null) throw new InvalidOperationException("맵 데이터가 없습니다: Resources/Balance/stage_01_01.json");
            return Parse(asset.text, out var error) ?? throw new InvalidOperationException("맵 데이터 오류 (stage_01_01.json): " + error);
        }

        [Serializable]
        public sealed class SpawnPolicy
        {
            public Wave[] waves = new Wave[0];
        }

        [Serializable]
        public sealed class Wave
        {
            public int waveNumber;
            public int totalCount;
            public float globalSpawnIntervalSeconds;
            public int maxConcurrentMonsters;
            public int maxConcurrentRanged;
        }

        [Serializable]
        public sealed class ClearPolicy
        {
            public string gimmickInteractionForRoom1_1 = "";
        }

        [Serializable]
        public sealed class ObjectivePressure
        {
            public bool enabled;
            public float durationSeconds;
            public int spawnPointCount;
            public float spawnIntervalSecondsPerPoint;
            public int spawnCountPerPointPerTick;
            public WeightedMonster[] monsterPool = new WeightedMonster[0];
        }

        [Serializable]
        public sealed class WeightedMonster
        {
            public string monsterType = "";
            public float weight;
        }

        [Serializable]
        public sealed class DownedPolicy
        {
            public ReviveWindow reviveWindow = new ReviveWindow();
            public Rage rage = new Rage();
            public float reviveRageResetTo;

            /// <summary>한 명이 쓰러진 동안의 광폭화 상승. 평소 거리별 변화는 플레이어 수치 teamDistance 에 있습니다.</summary>
            [Serializable] public sealed class Rage { public float increasePerRealSecond; }
        }

        [Serializable]
        public sealed class ReviveWindow
        {
            public float durationSeconds;
        }

        [Serializable]
        public sealed class Music
        {
            public Combo combo = new Combo();
        }

        [Serializable]
        public sealed class Combo
        {
            public float inactivityTimeoutSeconds;
        }

        [Serializable]
        public sealed class Validation
        {
            public int normalMeleeCount;
            public int normalRangedCount;
        }

        /// <summary>일반 웨이브 중 원거리 비율 (validation 의 근거리·원거리 수 기준). 값이 없으면 0.</summary>
        public float RangedShare
        {
            get
            {
                var total = validation.normalMeleeCount + validation.normalRangedCount;
                return total > 0 ? (float)validation.normalRangedCount / total : 0f;
            }
        }

        /// <summary>목표 단계에서 풀어야 하는 기믹 종류 (Gimmick.Kind 와 같은 문자열).</summary>
        public string GimmickKind => clearPolicy.gimmickInteractionForRoom1_1;

        /// <summary>JSON 을 읽고 테스트에 필요한 값이 있는지 확인합니다. 실패하면 null 과 이유를 돌려줍니다.</summary>
        public static MapDesignJson Parse(string json, out string error)
        {
            error = null;
            MapDesignJson map;
            try
            {
                map = JsonUtility.FromJson<MapDesignJson>(json);
            }
            catch (ArgumentException e)
            {
                error = "JSON 형식 오류: " + e.Message;
                return null;
            }
            if (map?.spawnPolicy?.waves == null || map.spawnPolicy.waves.Length == 0)
            {
                error = "spawnPolicy.waves 가 없습니다. 맵 설계 JSON 인지 확인하세요.";
                return null;
            }
            foreach (var wave in map.spawnPolicy.waves)
                if (wave.totalCount <= 0 || wave.globalSpawnIntervalSeconds <= 0f || wave.maxConcurrentMonsters <= 0)
                {
                    error = $"웨이브 {wave.waveNumber}: totalCount·globalSpawnIntervalSeconds·maxConcurrentMonsters 는 0보다 커야 합니다.";
                    return null;
                }
            return map;
        }
    }
}
