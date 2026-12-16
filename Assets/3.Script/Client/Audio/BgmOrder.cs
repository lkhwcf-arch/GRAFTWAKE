using System.Collections.Generic;

namespace N3.Client.Audio
{
    /// <summary>재생 목록 순서 계산. 틀 수 없는 곡은 건너뛰고, 마지막 곡 다음에는 처음으로 돌아갑니다.</summary>
    public static class BgmOrder
    {
        /// <summary>
        /// current 다음에 틀 곡 번호. 처음 틀 때는 current = -1.
        /// playable[i]가 false인 곡은 건너뜁니다. 틀 수 있는 곡이 하나도 없으면 -1.
        /// </summary>
        public static int Next(IReadOnlyList<bool> playable, int current)
        {
            if (playable == null || playable.Count == 0) return -1;
            var count = playable.Count;
            for (var step = 1; step <= count; step++)
            {
                var index = ((current + step) % count + count) % count;
                if (playable[index]) return index;
            }
            return -1;
        }
    }
}
