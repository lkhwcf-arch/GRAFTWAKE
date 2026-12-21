using System.Collections.Generic;
using UnityEngine;

namespace N3.Client.UI
{
    /// <summary>게임 입력 차단. 막는 쪽이 하나라도 있으면 막힘 (설정창, 결과 화면, 연출 등).</summary>
    public static class InputBlock
    {
        static readonly HashSet<object> _owners = new();

        public static bool IsBlocked => _owners.Count > 0;
        public static void Add(object owner) => _owners.Add(owner);
        public static void Remove(object owner) => _owners.Remove(owner);
    }
}
