using N3.Client.Localization;
using N3.Client.UI;
using UnityEngine;

namespace N3.Client.Battle
{
    /// <summary>
    /// 전투 동기화 실패 팝업. 모양은 공용 팝업(MessagePopup 프리팹)을 쓰고, 여기서는 언제 무엇을 보여 줄지만 정합니다.
    /// 씬이 바뀌어도 남고(DontDestroyOnLoad), 뒤 화면의 클릭을 막습니다.
    /// - 동기화를 다시 시도하는 중(접속·재접속·스냅샷 끊김 공통, SyncRetrySeconds부터): 남은 시간과 "나가기"(→ 로비). 복구되면 저절로 닫힙니다.
    /// - 전투가 실패로 끝남: SceneFlow가 사유와 함께 ShowFailure를 부르고, "확인"을 누를 때까지 로비 위에 남습니다.
    /// 전투 중 Enter·Esc는 다른 조작에 쓰므로 키보드 확인은 끕니다 (버튼으로만).
    /// 전역(static) 인스턴스를 두는 이유: 실패 안내는 전투 씬이 내려간 뒤 로비 씬 위에 떠야 해서, 씬에 속하지 않는 오브젝트가 상태를 들고 있어야 합니다.
    /// 수명: 앱 시작 때 만들어 앱이 끝날 때까지 하나만 있습니다. 공용 팝업은 이 오브젝트의 자식이라 함께 살고 함께 지워집니다.
    /// </summary>
    public sealed class BattleSyncPopup : MonoBehaviour
    {
        enum Shown { None, Retrying, Failure }

        static BattleSyncPopup _instance;

        MessagePopup _popup;
        string _failure;
        Shown _shown;
        int _shownSeconds;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Create()
        {
            var gameObject = new GameObject("N3 BattleSyncPopup");
            DontDestroyOnLoad(gameObject);
            _instance = gameObject.AddComponent<BattleSyncPopup>();
            _instance.Prepare();
        }

        /// <summary>전투가 동기화 실패로 끝났음을 알립니다.</summary>
        public static void ShowFailure(string reason)
        {
            if (_instance == null) return;
            _instance._failure = reason ?? "";
            if (_instance._shown == Shown.Failure) _instance._shown = Shown.None; // 실패가 또 오면 새 사유로 다시 채움
        }

        static bool Retrying => BattleClient.SyncLostSeconds >= BattleClient.SyncRetrySeconds;

        // 만든 곳(Create)이 바로 부릅니다. Awake 순서에 기대지 않습니다
        void Prepare()
        {
            _popup = MessagePopup.Create();
            if (_popup == null) return;
            _popup.transform.SetParent(transform, false); // 이 오브젝트와 함께 씬을 넘어 남음
            _popup.DestroyOnConfirm = false;
            _popup.KeyboardConfirm = false;
            _popup.Confirmed += OnConfirmed;
        }

        // 수명: Prepare에서 맺은 구독을 끊고 만든 팝업을 지웁니다
        void OnDestroy()
        {
            if (_popup != null)
            {
                _popup.Confirmed -= OnConfirmed;
                Destroy(_popup.gameObject);
            }
            _popup = null;
            if (_instance == this) _instance = null;
        }

        // 매 프레임 확인하지만, 보여 줄 내용(재시도 남은 초·실패 사유)이 바뀐 때만 문구를 만들어 넣습니다 (평소에는 할당 없음)
        void Update()
        {
            if (_popup == null) return;
            if (Retrying)
            {
                var secondsLeft = Mathf.CeilToInt(BattleClient.SyncExpireSeconds - BattleClient.SyncLostSeconds);
                if (_shown == Shown.Retrying && _shownSeconds == secondsLeft) return;
                (_shown, _shownSeconds) = (Shown.Retrying, secondsLeft);
                _popup.Set(Texts.Get("battle.sync_retrying", secondsLeft), Texts.Get("battle.sync_title"), Texts.Get("battle.sync_leave"));
            }
            else if (_failure != null)
            {
                if (_shown == Shown.Failure) return;
                _shown = Shown.Failure;
                _popup.Set(Texts.Get("battle.sync_failed", _failure), Texts.Get("battle.sync_title"), Texts.Get("battle.sync_confirm"));
            }
            else if (_shown != Shown.None)
            {
                _shown = Shown.None;
                _popup.Hide();
            }
        }

        void OnConfirmed()
        {
            if (Retrying) BattleClient.Disconnect();
            else _failure = null;
        }
    }
}
