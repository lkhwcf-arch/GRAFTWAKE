using UnityEngine;

namespace N3.Shared.Maps
{
    /// <summary>
    /// 맵 최하단의 트리거 영역 표식. 게임 규칙상 낙사는 없고, 맵 밖에 잘못 스폰된 대상이 끝없이 떨어지는 것을 막는 안전장치입니다.
    /// 닿은 쪽이 자기 OnTriggerEnter에서 이 컴포넌트를 보고 처리합니다 (플레이어는 시작 위치로, 몬스터는 제거).
    /// </summary>
    [RequireComponent(typeof(BoxCollider)), DisallowMultipleComponent]
    public sealed class DeadZone : MonoBehaviour { }
}
