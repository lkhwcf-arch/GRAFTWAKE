using System;
using N3.Protocol.V1;
using N3.Shared.Content;
using UnityEngine;

namespace N3.Client.Localization
{
    /// <summary>
    /// 화면 문구표. 원본은 Content/n3.v1.TextTable/&lt;언어&gt;.json 이고, 코드는 키로만 찾습니다.
    /// 문구를 바꾸거나 언어를 추가할 때 코드는 고치지 않습니다.
    /// </summary>
    public static class Texts
    {
        public const string DefaultLanguage = "ko";

        static TextTable _table;

        public static string Language { get; private set; } = DefaultLanguage;

        /// <summary>언어(문구표 파일 이름)를 바꿉니다. 이미 떠 있는 화면은 다시 열 때 반영됩니다.</summary>
        public static void SetLanguage(string language)
        {
            Language = language;
            _table = null;
        }

        public static bool Has(string key) => Table.Entries.ContainsKey(key);

        /// <summary>키의 문구. {0}, {1}…은 args로 바뀝니다. 키가 없으면 경고를 남기고 키를 그대로 돌려줍니다.</summary>
        public static string Get(string key, params object[] args)
        {
            if (!Table.Entries.TryGetValue(key, out var text))
            {
                Debug.LogWarning($"[Texts] 문구 없음: {Language}/{key}");
                return key;
            }
            return args.Length == 0 ? text : string.Format(text, args);
        }

        static TextTable Table
        {
            get
            {
                if (_table != null) return _table;
                try
                {
                    _table = ContentStore.Load<TextTable>(Language);
                }
                catch (Exception e)
                {
                    Debug.LogError($"[Texts] 문구표를 읽지 못했습니다 ({Language}): {e.Message}");
                    _table = new TextTable();
                }
                return _table;
            }
        }
    }
}
