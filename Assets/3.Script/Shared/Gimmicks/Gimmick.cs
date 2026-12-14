using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Events;

namespace N3.Shared.Gimmicks
{
    /// <summary>맵 기믹 진행 상태. 서버가 판정하고 클라이언트는 받은 상태를 연출합니다.</summary>
    public enum GimmickState
    {
        Locked = 0, // 아직 조작할 수 없음 (일반 웨이브 진행 중 등)
        Active = 1, // 조작 가능 (목표 압박 단계 등)
        Solved = 2, // 해결됨 → 통로 개방
    }

    /// <summary>
    /// 맵 기믹(문 버튼·엘리베이터·동시 압력판·엘리베이터 전원 등)의 틀. 씬 오브젝트에 붙이고 상태별 연출을 인스펙터 이벤트로 연결합니다
    /// (예: onSolved → 게이트 Animator.Play("Transform")).
    /// - kind는 맵 JSON 값과 같은 문자열입니다 (clearPolicy.gimmickInteractionForRoom1_1, campaignRoute.nodes[].gimmick).
    /// - 상태 변경 입구는 Apply 하나입니다. 서버가 기믹 상태를 보내게 되면 수신 쪽에서 Gimmick.Find(id)?.Apply(state)만 부르면 됩니다.
    /// - 에디터 Play 모드에서는 N3 > 기믹 테스트 창으로 상태를 바꿔 연출을 확인합니다.
    /// shortcut: 틀만 있음 (상호작용 입력·서버 판정·네트워크 동기화 없음), 기믹별 규칙과 메시지가 정해지면 추가
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class Gimmick : MonoBehaviour
    {
        static readonly List<Gimmick> live = new List<Gimmick>();

        [Tooltip("씬 안에서 겹치지 않는 ID. 서버 상태와 연결하는 키입니다")]
        [SerializeField] string gimmickId = "";
        [Tooltip("맵 JSON의 기믹 값. 예: door_button_interaction, elevator_interaction, simultaneous_pressure_plates, elevator_power_supply")]
        [SerializeField] string kind = "";
        [SerializeField] UnityEvent onLocked = new UnityEvent();
        [SerializeField] UnityEvent onActive = new UnityEvent();
        [SerializeField] UnityEvent onSolved = new UnityEvent();

        /// <summary>켜져 있는 씬의 기믹 목록.</summary>
        public static IReadOnlyList<Gimmick> All => live;

        public string Id => gimmickId;
        public string Kind => kind;
        public GimmickState State { get; private set; }

        /// <summary>Apply로 상태가 바뀐 뒤 불립니다.</summary>
        public event Action<Gimmick> StateChanged;

        public static Gimmick Find(string id)
        {
            foreach (var gimmick in live)
                if (gimmick.gimmickId == id) return gimmick;
            return null;
        }

        void OnEnable()
        {
            if (gimmickId.Length > 0 && Find(gimmickId))
                Debug.LogWarning($"[Gimmick] ID '{gimmickId}' 가 겹칩니다: {name}", this);
            live.Add(this);
        }

        void OnDisable() => live.Remove(this);

        /// <summary>상태를 바꾸고 그 상태의 연출 이벤트를 부릅니다. 같은 상태면 아무것도 하지 않습니다 (재전송·재접속 복원에 안전).</summary>
        public void Apply(GimmickState next)
        {
            if (next == State) return;
            State = next;
            (next == GimmickState.Locked ? onLocked : next == GimmickState.Active ? onActive : onSolved).Invoke();
            StateChanged?.Invoke(this);
        }
    }
}
