using UnityEngine;

namespace N3.Shared.Content
{
    /// <summary>
    /// 총이 몸 가운데가 아니라 오른쪽에 들려 있는 만큼의 보정. 탄이 총구 선에서 나가고, 몸은 그 선이 커서를 지나도록 섭니다 (커서 = 총구 방향 = 탄).
    /// 탄 출발점은 전용 서버·LAN·1인 판정이, 조준 방향은 클라이언트가 씁니다. 칼은 쓰지 않습니다 (몸 가운데 기준).
    /// shortcut: 소총·산탄총이 거의 같아(오른쪽 0.20·0.19m, 높이 1.89·1.88m) 한 값, 자세나 총 모델이 바뀌면 플레이 중 총구 위치를 다시 재서 맞춤
    /// </summary>
    public static class GunAim
    {
        /// <summary>총구가 몸 가운데에서 오른쪽으로 떨어진 거리, 발에서 총구까지 높이 (월드 미터, 조준 자세 실측. 뛰어도 PlayerWeapons 가 총구를 여기에 붙잡음).</summary>
        public const float Side = 0.2f, MuzzleHeight = 1.87f;
        /// <summary>커서가 이보다 가까우면 이 거리로 봄: 몸에 붙은 커서에서 몸이 홱 돌지 않게.</summary>
        const float Near = 1f;

        /// <summary>판정 탄이 나가는 곳. 몸통 굵기 안이라 벽 너머가 되지 않습니다.</summary>
        public static Vector3 Origin(Vector3 chest, Vector3 forward) => chest + new Vector3(forward.z, 0f, -forward.x) * Side;

        /// <summary>총구 선이 조준점을 지나는 몸 방향 (0~360도). toAim: 몸 가운데에서 조준점까지.</summary>
        public static float Yaw(Vector3 toAim)
        {
            var distance = Mathf.Max(Near, new Vector2(toAim.x, toAim.z).magnitude);
            return Mathf.Repeat((Mathf.Atan2(toAim.x, toAim.z) - Mathf.Asin(Side / distance)) * Mathf.Rad2Deg, 360f);
        }
    }
}
