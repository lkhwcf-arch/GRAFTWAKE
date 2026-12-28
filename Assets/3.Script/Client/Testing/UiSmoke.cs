#if UNITY_EDITOR || N3_SMOKE
using System;
using System.Linq;
using System.Threading.Tasks;
using N3.Client.Auth;
using N3.Client.Lobby;
using N3.Client.Title;
using N3.Client.UI;
using UnityEngine;
using UnityEngine.UI;

namespace N3.Client.Testing
{
    /// <summary>
    /// 시연 녹화용 (-n3SmokeUi): API 대신 실제 화면을 사람처럼 눌러 첫 화면 → 로그인 → 타이틀 [작전 시작] → 로비 → 방 만들기·입장 → 준비·시작까지 갑니다.
    /// 그 뒤 전투 진입은 게임 흐름(RoomPanel → SceneFlow.EnterBattle) 그대로입니다. 판정값은 바꾸지 않습니다.
    /// </summary>
    static class UiSmoke
    {
        const string RoomTitle = "1-2 시연";
        const int KeyMs = 110; // 한 글자 치는 간격

        /// <param name="passwords">'|'로 나눈 후보. 먼저 맞는 것을 쓰고, 없으면 첫 후보로 가입 (예전 녹화 계정을 다시 쓰기 위함)</param>
        internal static async Task<(bool ok, string message)> Enter(string id, string passwords, string role)
        {
            var candidates = passwords.Split('|');
            string password = null;
            foreach (var candidate in candidates)
                if ((await AuthApi.LoginAsync(id, candidate)).Ok) { password = candidate; break; }
            if (password == null)
            {
                await AuthApi.RegisterAsync(id, candidates[0]);
                password = candidates[0];
            }

            await Task.Delay(3000); // 첫 화면
            var login = await Wait<LoginPanel>(30f);
            if (!login) return (false, "로그인 화면 없음");
            await Type(Panels.Child<InputField>(login, "Id"), id);
            await Task.Delay(300);
            await Type(Panels.Child<InputField>(login, "Password"), password);
            await Task.Delay(600);
            Press(Panels.Child<Button>(login, "Submit"));

            var title = await Wait<TitleMenu>(20f);
            if (!title) return (false, "로그인 뒤 타이틀 없음: " + Panels.Child<Text>(login, "Message").text);
            await Task.Delay(2500);
            Press(Panels.Child<Button>(title, "StartButton"));
            return await EnterRoom(role);
        }

        /// <summary>로비 → 방 만들기·입장 → 준비·시작. 반복 테스트(-n3SmokeMinutes)는 전투 뒤 로비에서 이것부터 다시 함.</summary>
        internal static async Task<(bool ok, string message)> EnterRoom(string role)
        {
            var lobby = await Wait<LobbyPanel>(30f);
            if (!lobby) return (false, "로비 없음");
            await Task.Delay(2000);
            if (role == "host")
            {
                await Type(Panels.Child<InputField>(lobby, "TitleInput"), RoomTitle);
                await Task.Delay(500);
                Press(Panels.Child<Button>(lobby, "CreateButton"));
            }
            else
            {
                Button card = null;
                var until = Time.realtimeSinceStartup + 40f;
                while (!card && Time.realtimeSinceStartup < until)
                {
                    card = lobby.GetComponentsInChildren<Button>().FirstOrDefault(b => b.name.StartsWith("RoomItem") && b.GetComponentsInChildren<Text>().Any(t => t.text.Contains(RoomTitle)));
                    await Task.Delay(300);
                }
                if (!card) return (false, "방 목록에 시연 방 없음");
                await Task.Delay(1200);
                Press(card);
            }

            var room = await Wait<RoomPanel>(20f);
            if (!room) return (false, "방 화면 없음");
            await Task.Delay(1500);
            if (role != "host")
            {
                Press(Panels.Child<Button>(room, "ReadyButton"));
                return (true, "");
            }
            var start = Panels.Child<Button>(room, "StartButton");
            var ready = Time.realtimeSinceStartup + 60f;
            while (!(start.gameObject.activeInHierarchy && start.interactable) && Time.realtimeSinceStartup < ready) await Task.Delay(200);
            if (!start.interactable) return (false, "상대가 준비하지 않음");
            await Task.Delay(1500);
            Press(start);
            return (true, "");
        }

        internal static async Task<T> Wait<T>(float seconds) where T : Behaviour
        {
            var until = Time.realtimeSinceStartup + seconds;
            while (Time.realtimeSinceStartup < until)
            {
                var found = UnityEngine.Object.FindAnyObjectByType<T>();
                if (found && found.isActiveAndEnabled) return found;
                await Task.Delay(100);
            }
            return null;
        }

        static async Task Type(InputField field, string text)
        {
            field.Select();
            field.ActivateInputField();
            field.text = "";
            foreach (var c in text)
            {
                field.text += c;
                field.caretPosition = field.text.Length;
                await Task.Delay(KeyMs);
            }
        }

        internal static void Press(Button button) => button.OnSubmit(null); // 눌린 색 전환까지 보이게
    }
}
#endif
