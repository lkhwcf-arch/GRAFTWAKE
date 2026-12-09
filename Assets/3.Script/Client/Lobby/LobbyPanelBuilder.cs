#if UNITY_EDITOR
using UnityEditor;
using static N3.Client.UI.UiBuilder;

namespace N3.Client.Lobby
{
    /// <summary>
    /// LobbyPanel·RoomPanel 프리팹과 로비 씬을 처음 한 번 만드는 메뉴. 이후에는 프리팹을 직접 고쳐 쓰세요.
    /// 글자는 편집 화면 미리보기용으로 현재 문구표 값을 넣어 두고, 실행 시 패널이 문구표에서 다시 채웁니다.
    /// </summary>
    static class LobbyPanelBuilder
    {
        const string LobbyPath = PrefabFolder + "LobbyPanel.prefab";
        const string RoomPath = PrefabFolder + "RoomPanel.prefab";
        const string ScenePath = SceneFolder + "Lobby.unity";

        [MenuItem("N3/UI/로비 프리팹 생성")]
        static void BuildPrefabs()
        {
            if (!ConfirmOverwrite(LobbyPath, RoomPath)) return;

            // 로비: 방 목록(한 줄 원본은 꺼 둠) + [방 만들기] + 결과 문구
            var (lobby, lobbyWindow) = CreatePanel("LobbyPanel");
            var list = Group(lobbyWindow, "RoomList");
            var item = Button(list, "RoomItem");
            item.gameObject.SetActive(false);
            var empty = Label(list, "Empty", 50);
            var lobbyPanel = lobby.AddComponent<LobbyPanel>();
            Wire(lobbyPanel,
                ("roomList", list), ("roomItem", item), ("empty", empty),
                ("create", Button(lobbyWindow, "CreateButton")),
                ("message", Label(lobbyWindow, "Message", 40)));
            lobbyPanel.ApplyTexts();
            SavePrefab(lobby, LobbyPath);

            // 방: 참가자 목록 + [준비](입장 유저) / [시작](방장) + [나가기] + 결과 문구
            var (room, roomWindow) = CreatePanel("RoomPanel");
            var roomPanel = room.AddComponent<RoomPanel>();
            Wire(roomPanel,
                ("members", Label(roomWindow, "Members", 80)),
                ("ready", Button(roomWindow, "ReadyButton")),
                ("start", Button(roomWindow, "StartButton")),
                ("leave", Button(roomWindow, "LeaveButton")),
                ("message", Label(roomWindow, "Message", 40)));
            roomPanel.ApplyTexts();
            room.SetActive(false); // LobbyPanel에서 방을 만들거나 고르면 켜짐
            SavePrefab(room, RoomPath);
        }

        /// <summary>로비 씬: LobbyPanel + RoomPanel(꺼짐). 로그인에 성공하면 이 씬으로 옵니다.</summary>
        [MenuItem("N3/UI/로비 씬 생성")]
        static void BuildScene() => SaveScene(ScenePath, LobbyPath, RoomPath);
    }
}
#endif
