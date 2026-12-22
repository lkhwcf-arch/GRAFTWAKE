using System.Collections.Generic;

namespace N3.Client.UI
{
    /// <summary>
    /// 게임 입력 차단. 막는 쪽이 하나라도 있으면 막힘 (설정창, 결과 화면, 연출 등).
    /// 막는 쪽(UI)과 읽는 쪽(전투 입력)이 서로를 모르게 하려고 static입니다.
    /// </summary>
    public static class InputBlock
    {
        static readonly HashSet<object> _owners = new();

        public static bool IsBlocked
        {
            get
            {
                // Remove 없이 파괴된 Unity 오브젝트가 남아 입력이 계속 막히는 것을 방지
                _owners.RemoveWhere(o => o is UnityEngine.Object u && u == null);
                return _owners.Count > 0;
            }
        }

        public static void Add(object owner) => _owners.Add(owner);
        public static void Remove(object owner) => _owners.Remove(owner);
    }
}
