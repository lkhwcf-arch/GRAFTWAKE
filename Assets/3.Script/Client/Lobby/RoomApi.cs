using System;
using System.Threading.Tasks;
using N3.Client.Network;
using N3.Protocol.V1;

namespace N3.Client.Lobby
{
    /// <summary>요청 결과. 실패하면 Error에 화면 문구(RoomText), Status에 HTTP 상태(연결 실패 0)가 들어갑니다.</summary>
    public readonly struct RoomResult<T>
    {
        public readonly T Value;
        public readonly string Error;
        public readonly int Status;

        public RoomResult(T value, string error, int status)
        {
            Value = value;
            Error = error;
            Status = status;
        }

        public bool Ok => Error == null;
    }

    /// <summary>
    /// 방 API (N3_Server proto/n3/v1/room.proto, README "HTTP API"). 요청자는 서버가 액세스 토큰으로 정합니다 (본문에 아이디 없음).
    /// 방에 있는 동안 1~3초마다 Mine을 호출해야 합니다 (15초 넘게 요청이 없으면 서버가 방에서 내보냄).
    /// </summary>
    public static class RoomApi
    {
        public static Task<RoomResult<RoomList>> List() => Call("list", () => MainServerClient.GetAsync<RoomList>("rooms"));

        /// <summary>제목은 비워도 됩니다 (로비에 기본 제목 표시). 서버가 앞뒤 공백을 지우고, 20자를 넘으면 400.</summary>
        public static Task<RoomResult<Room>> Create(string title) =>
            Call("create", () => MainServerClient.PostAsync<Room>("rooms/create", new CreateRoomRequest { Title = title ?? "" }));

        public static Task<RoomResult<Room>> Join(string roomId) =>
            Call("join", () => MainServerClient.PostAsync<Room>("rooms/join", new JoinRoomRequest { RoomId = roomId }));

        public static Task<RoomResult<Room>> SetReady(bool ready) =>
            Call("ready", () => MainServerClient.PostAsync<Room>("rooms/ready", new SetReadyRequest { Ready = ready }));

        /// <summary>방장 전용. 성공하면 state가 STARTED인 방이 옵니다.</summary>
        public static Task<RoomResult<Room>> Start() =>
            Call("start", () => MainServerClient.PostAsync<Room>("rooms/start"));

        public static Task<RoomResult<Room>> Mine() =>
            Call("mine", () => MainServerClient.PostAsync<Room>("rooms/mine"));

        public static Task<RoomResult<bool>> Leave() =>
            Call("leave", async () =>
            {
                await MainServerClient.PostAsync("rooms/leave");
                return true;
            });

        static async Task<RoomResult<T>> Call<T>(string action, Func<Task<T>> send)
        {
            try
            {
                return new RoomResult<T>(await send(), null, 200);
            }
            catch (MainServerException e)
            {
                return new RoomResult<T>(default, RoomText.Error(action, e), e.StatusCode);
            }
        }
    }
}
