namespace N3.Shared.Content
{
    /// <summary>
    /// 타이밍 재장전: 재장전 중 성공 구간에서 클릭하면 바로 끝납니다. 재장전 한 번에 한 번만 시도하고, 놓치면 원래 시간대로 끝납니다.
    /// 전투 서버·LAN 판정·1인 테스트·HUD 가 같은 구간을 씁니다.
    /// shortcut: 플레이어 수치(PlayerDef)에 항목이 없어 구간을 코드에 둠, 항목이 생기면 무기별 값으로 옮김.
    /// </summary>
    public static class ActiveReload
    {
        public enum Result { Ignored, Miss, Perfect }

        /// <summary>성공 구간 (재장전 시간 대비 비율).</summary>
        public const float Start = 0.5f, End = 0.65f;
        // 이보다 이른 클릭은 시도로 세지 않음: 빈 탄창에서 연타하던 클릭이 기회를 써 버리지 않게
        const float IgnoreBefore = 0.2f;
        /// <summary>네트워크 판정에서 성공 구간 앞뒤로 더 받는 시간(초). 화면은 스냅샷 간격만큼 서버보다 늦어 뒤쪽이 깁니다.</summary>
        public const float EarlySlack = 0.03f, LateSlack = 0.1f;

        /// <param name="elapsed">재장전을 시작한 뒤 지난 시간</param>
        public static Result Judge(float elapsed, float reloadSeconds, float early = 0f, float late = 0f)
        {
            if (elapsed < reloadSeconds * IgnoreBefore) return Result.Ignored;
            return elapsed >= reloadSeconds * Start - early && elapsed <= reloadSeconds * End + late ? Result.Perfect : Result.Miss;
        }
    }
}
