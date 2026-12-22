using System;
using System.IO;
using System.Net.Http;
using System.Threading.Tasks;
using Google.Protobuf;
using N3.Client.Network;
using N3.Protocol.V1;
using UnityEngine;

namespace N3.Client.Lobby
{
    /// <summary>서버 요청 결과. 화면 문구가 아니라 구조화된 오류를 반환합니다.</summary>
    public readonly struct RoomResult<T>
    {
        public readonly T Value;
        public readonly RoomApiError Error;
        public readonly int Status;

        public RoomResult(T value, RoomApiError error, int status)
        {
            Value = value;
            Error = error;
            Status = status;
        }

        public bool Ok => Error == null;
    }

    public enum RoomApiErrorKind { Connection, Http, InvalidResponse, Unexpected }

    /// <summary>전송 계층의 오류 정보. UI 문구 변환은 RoomText가 담당합니다.</summary>
    public sealed class RoomApiError
    {
        public string Action { get; }
        public int StatusCode { get; }
        public RoomApiErrorKind Kind { get; }
        public Exception Cause { get; }
        public bool IsConnectionFailure => Kind == RoomApiErrorKind.Connection;

        public RoomApiError(string action, int statusCode, bool isConnectionFailure)
            : this(action, isConnectionFailure ? RoomApiErrorKind.Connection : RoomApiErrorKind.Http, statusCode) { }

        public RoomApiError(string action, RoomApiErrorKind kind, int statusCode = 0, Exception cause = null)
        {
            Action = action;
            Kind = kind;
            StatusCode = statusCode;
            Cause = cause;
        }

        public static RoomApiError FromException(string action, Exception exception)
        {
            if (exception is MainServerException server)
                return new RoomApiError(action, Of(server.Kind), server.StatusCode, server);
            var kind = exception is InvalidProtocolBufferException ? RoomApiErrorKind.InvalidResponse
                : exception is HttpRequestException || exception is IOException || exception is OperationCanceledException
                    ? RoomApiErrorKind.Connection : RoomApiErrorKind.Unexpected;
            return new RoomApiError(action, kind, cause: exception);
        }

        static RoomApiErrorKind Of(MainServerErrorKind kind) => kind switch
        {
            MainServerErrorKind.Connection => RoomApiErrorKind.Connection,
            MainServerErrorKind.InvalidResponse => RoomApiErrorKind.InvalidResponse,
            _ => RoomApiErrorKind.Http,
        };

        public override string ToString() => $"{Action} failed ({Kind}, {StatusCode}): {Cause?.Message}";
    }

    /// <summary>
    /// 방 API (N3_Server proto/n3/v1/room.proto, README "HTTP API"). 요청자는 서버가 액세스 토큰으로 정합니다 (본문에 아이디 없음).
    /// 방에 있는 동안 1~3초마다 Mine을 호출해야 합니다 (룸 생존 신호가 10초 이상 없으면 서버에서 정리).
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
            catch (Exception e)
            {
                var error = RoomApiError.FromException(action, e);
                if (error.Kind == RoomApiErrorKind.InvalidResponse || error.Kind == RoomApiErrorKind.Unexpected)
                    Debug.LogException(e);
                return new RoomResult<T>(default, error, error.StatusCode);
            }
        }
    }
}
