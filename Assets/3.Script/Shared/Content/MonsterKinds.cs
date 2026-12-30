using N3.Protocol.V1;

namespace N3.Shared.Content
{
    /// <summary>
    /// 통신 규격(battle.proto MonsterKind)에 아직 이름이 없는 종류의 번호. proto3 는 모르는 번호도 그대로 전달합니다.
    /// shortcut: N3 의 MonsterKind 에 CHARGER = 4, GRABBER = 5 가 생기면 생성된 이름으로 바꿈
    /// </summary>
    public static class MonsterKinds
    {
        public const MonsterKind Charger = (MonsterKind)4;
        public const MonsterKind Grabber = (MonsterKind)5;
    }
}
