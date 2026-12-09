// =====================================================================================================
// LOCAL QA PLAYTEST ONLY - NOT A PRODUCTION PROTOCOL.
// Temporary Mirror NetworkMessage DTOs for a loopback P1/P2 movement-sync test arena. Production
// movement protocol is not defined; nothing here is a protobuf contract or a design decision.
// Shared code holds DTOs / constants / argument parsing only. No movement integration or gameplay.
// =====================================================================================================
using System;
using Mirror;
using UnityEngine;

namespace GwLocalQa
{
    /// <summary>Client -> server. Direction only (|d| &lt;= 1, planar XZ). Never a position.</summary>
    public struct QaInputMessage : NetworkMessage
    {
        public uint Sequence;
        public Vector2 Direction;
    }

    /// <summary>Server -> both clients, reliable, every server tick. Positions are planar (x, z).</summary>
    public struct QaSnapshotMessage : NetworkMessage
    {
        public uint Tick;
        public Vector2 P1;
        public Vector2 P2;
        public byte ConnectedMask; // bit0 = P1 connected, bit1 = P2 connected
        public bool Active;        // battle running on the server
    }

    /// <summary>Client -> server. Honoured only from the P1 connection while a battle is active.</summary>
    public struct QaEndTestRequest : NetworkMessage
    {
    }

    /// <summary>Temporary QA constants. Not game balance, not production values.</summary>
    public static class QaConfig
    {
        public const string Banner = "LOCAL QA PLAYTEST - not production movement/protocol";
        public const string RoomId = "gw-local-playtest";
        public const string P1 = "qa-p1";
        public const string P2 = "qa-p2";
        public const ushort DefaultPort = 7777;

        public const float TickRate = 20f;
        public const float TickInterval = 1f / TickRate;
        public const float Speed = 6f;
        public const float InputExpireSec = 0.25f;
        public const float Bounds = 20f;
        public const float StartOffsetX = 2f;
        public const float MaxInputMagnitude = 1.0001f;
        public const float InputRatePerSec = 30f; // client sends 20/s; small headroom
        public const float InputBurst = 10f;

        // Smoke protocol (-qaSmoke)
        public const uint SmokeFreezeTick = 160;
        public const uint SmokeEndTick = 180;

        public static Vector2 StartPos(string playerId) =>
            new Vector2(playerId == P1 ? -StartOffsetX : StartOffsetX, 0f);

        public static string PlayerIdFromArg(string arg) =>
            arg == "p1" ? P1 : arg == "p2" ? P2 : null;
    }

    /// <summary>
    /// QA-only view config, written by the client builder from the copied Stage1 scene into
    /// Resources/GwLocalQaView.json. Pure data; no gameplay meaning.
    /// </summary>
    [Serializable]
    public class QaViewConfig
    {
        public const string ResourceName = "GwLocalQaView";
        public const string MaterialResourceName = "GwLocalQaPlayer";
        public const string MapRootName = "GW_Stage1_CastingCathedral_Visual";

        public string sourceCamera;
        public string sourceCube;
        public Vector3 cameraEuler;
        public bool orthographic;
        public float fieldOfView;
        public float orthographicSize;
        public float nearClip;
        public float farClip;
        public float distance;   // |source camera - source cube|
        public float cubeY;      // world Y of the cube centre
        public Vector3 cubeScale;
        public int mapRendererCount;
    }

    public static class QaArgs
    {
        public static string Get(string name)
        {
            var args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length - 1; i++)
                if (args[i] == name) return args[i + 1];
            return null;
        }

        public static bool Has(string name) => Array.IndexOf(Environment.GetCommandLineArgs(), name) >= 0;
    }
}
