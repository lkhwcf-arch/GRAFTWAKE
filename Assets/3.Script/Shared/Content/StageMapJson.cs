using System;
using UnityEngine;

namespace N3.Shared.Content
{
    /// <summary>
    /// 기획 방 JSON(GRAFTWAKE_stage_XX_YY, 예: Assets/Resources/Balance/stage_01_02.json) 중 웨이브만 읽습니다. bgm·mapChanges·items 는 아직 쓰지 않습니다.
    /// 웨이브마다 몬스터 종류·수·스폰 앵커(씬 물체 이름)만 있고, 스폰 간격·동시 수·시작 대기는 없어 판정이 1-1 맵 값을 빌려 씁니다.
    /// </summary>
    [Serializable]
    public sealed class StageMapJson
    {
        public static readonly string[] MonsterTypes = { "melee", "ranged", "laser" };

        /// <summary>데이터에는 있지만 판정(돌진·포획)이 아직 없는 종류. 틀린 값으로 보지 않고 스폰에서만 뺍니다.</summary>
        // shortcut: 판정과 화면이 준비되면 MonsterTypes 로 옮김
        public static readonly string[] PendingTypes = { "charger", "grabber" };

        public MapInfo map = new MapInfo();
        /// <summary>PendingTypes 라서 뺀 몬스터 수 (모든 웨이브 합). 0 이면 없음</summary>
        [NonSerialized] public int Skipped;

        [Serializable]
        public sealed class MapInfo
        {
            public string mapId = "", mapName = "";
            public Wave[] waves = new Wave[0];
        }

        [Serializable]
        public sealed class Wave
        {
            public int waveNumber;
            public Spawn[] monsters = new Spawn[0];
        }

        [Serializable]
        public sealed class Spawn
        {
            public string monsterType = "", anchorName = "";
            public int spawnCount;
        }

        /// <summary>빌드에 든 Resources/Balance/&lt;name&gt;.json. 없으면 null, 틀리면 예외.</summary>
        public static StageMapJson Load(string name)
        {
            var asset = Resources.Load<TextAsset>("Balance/" + name);
            if (asset == null) return null;
            return Parse(asset.text, out var error) ?? throw new InvalidOperationException($"방 데이터 오류 ({name}.json): {error}");
        }

        public static StageMapJson Parse(string json, out string error)
        {
            error = null;
            StageMapJson data;
            try
            {
                data = JsonUtility.FromJson<StageMapJson>(json);
            }
            catch (ArgumentException e)
            {
                error = "JSON 형식 오류: " + e.Message;
                return null;
            }
            if (data?.map?.waves == null || data.map.waves.Length == 0)
            {
                error = "map.waves 가 없습니다.";
                return null;
            }
            foreach (var wave in data.map.waves)
            {
                if (wave.monsters.Length == 0) error = $"웨이브 {wave.waveNumber}: monsters 가 없습니다.";
                foreach (var spawn in wave.monsters)
                    if (Array.IndexOf(MonsterTypes, spawn.monsterType) < 0 && Array.IndexOf(PendingTypes, spawn.monsterType) < 0 || spawn.spawnCount <= 0 || spawn.anchorName.Length == 0)
                        error = $"웨이브 {wave.waveNumber}: monsterType(melee·ranged·laser)·spawnCount(>0)·anchorName 을 확인하세요 ({spawn.monsterType} {spawn.spawnCount} {spawn.anchorName}).";
                if (error != null) return null;
                foreach (var spawn in wave.monsters)
                    if (Array.IndexOf(PendingTypes, spawn.monsterType) >= 0) data.Skipped += spawn.spawnCount;
                wave.monsters = Array.FindAll(wave.monsters, spawn => Array.IndexOf(PendingTypes, spawn.monsterType) < 0);
            }
            return data;
        }
    }
}
