using System.Collections.Generic;
using Mirror;
using UnityEngine;

namespace N3.Client.Lan
{
    // 같은 공유기(LAN)에서 두 PC 가 직접 주고받는 메시지. battle.proto 와 관계없는 클라이언트끼리의 형식이라, 두 PC 의 빌드가 같아야 합니다.
    // 플레이어 번호: 1 = 방을 만든 사람, 2 = 들어온 사람.

    public enum MonsterKind : byte { Melee, Ranged, Laser, Charger, Grabber } // 레이저는 1-2 부터, 돌진·포획은 2스테이지에만 있음

    public enum LanPhase : byte
    {
        Waiting,    // 아레나에 들어오기를 기다림
        StartDelay,
        Waves,
        Objective,  // 문 기믹 제한 시간
        Cleared,    // 문 열림. 다음 방에 들어가면 Complete
        Complete,
        Failed,
    }

    /// <summary>들어온 PC → 방. 접속하자마자 자기 아이디를 알립니다.</summary>
    public struct LanHello : NetworkMessage { public string Name; }

    /// <summary>들어온 PC → 방. 준비 / 준비 취소.</summary>
    public struct LanSetReady : NetworkMessage { public bool Ready; }

    /// <summary>방 → 들어온 PC. 대기방 상태. 바뀔 때마다 전체를 보냅니다.</summary>
    public struct LanRoom : NetworkMessage
    {
        public byte No;
        public string Title, Host, Guest; // Guest 가 비어 있으면 상대가 없음
        public bool GuestReady, Started;

        public bool CanStart => !Started && GuestReady && !string.IsNullOrEmpty(Guest);
    }

    /// <summary>방 → 각 PC. 전투 씬을 (다시) 불러오라는 뜻. 시작·다시 시작할 때와 다음 스테이지로 갈 때 보냅니다.</summary>
    public struct LanLoad : NetworkMessage
    {
        public byte PlayerId;
        public byte Stage; // 1 = Stage1 (1-1 부터), 2 = 승강기로 도착한 2스테이지
    }

    /// <summary>각 PC → 방. 전투 씬 준비가 끝남. 이때부터 전투에 들어가고 스냅샷을 받습니다.</summary>
    public struct LanReady : NetworkMessage { }

    /// <summary>각 PC → 방, 비신뢰. 누름은 횟수로 보내 패킷이 빠져도 잃지 않습니다.</summary>
    public struct LanInput : NetworkMessage
    {
        public uint Sequence;
        public float MoveX, MoveZ, AimYaw;
        public bool Fire, Interact;
        public byte WeaponSlot;
        public uint FireCount, ReloadCount, DashCount, UltimateCount;
    }

    /// <summary>방 → 각 PC, 초당 20회. 그 스텝의 전체 상태입니다.</summary>
    public struct LanSnapshot : NetworkMessage
    {
        public uint Tick;
        public LanPlayerState[] Players;
        public LanMonsterState[] Monsters; // 목록에서 빠진 몬스터는 죽은 것
        public LanPhase Phase;
        public float PhaseSecondsLeft;
        public uint TeamKills;
        public float UltimatePoints, UltimateSecondsLeft;
        public string FailReason;
        public byte Room; // 지금 방 (1 = 1-1, 2 = 1-2, 3 = 2-1, 4 = 2-2, 5 = 2-3)
    }

    public struct LanPlayerState
    {
        public byte Id;
        public Vector3 Position; // 몸통 가운데
        public float Yaw, Hp, Stamina;
        public byte WeaponSlot;
        public ushort Ammo;
        public bool Reloading;
        public uint AttackCount, Kills;
        public float ReviveSecondsLeft, ReviveSecondsDone, Rage;
        public float BoundSecondsLeft; // 포획형에게 붙잡힌 동안 남은 시간. 0 이면 자유로움
        public byte EscapePresses;     // 붙잡힌 동안 번갈아 누른 수 (GrabHold.Needed 만큼이면 풀림)

        public bool Downed => Hp <= 0f;
        public bool Bound => BoundSecondsLeft > 0f && Hp > 0f;
    }

    public struct LanMonsterState
    {
        public uint Id;
        public MonsterKind Kind;
        public short X, Y, Z; // 발밑, 1cm 단위
        public ushort Yaw;
        public ushort Hp;
        public bool Emerged; // false 면 스폰 경고 중
        public uint AttackCount;

        internal static short Pack(float meters) => (short)Mathf.Clamp(Mathf.RoundToInt(meters * 100f), short.MinValue, short.MaxValue);
        public Vector3 Position => new Vector3(X, Y, Z) * 0.01f;
    }

    /// <summary>방 → 각 PC, 신뢰. 한 스텝에 생긴 일. 화면에는 그 스텝을 재생할 때 보여 줍니다.</summary>
    public struct LanEvents : NetworkMessage
    {
        public uint Tick;
        public List<LanShot> Shots;
        public List<LanShotEnd> ShotEnds;
        public List<LanFlesh> Flesh;
        public List<LanBeam> Beams;

        internal static LanEvents Empty() => new LanEvents { Shots = new List<LanShot>(), ShotEnds = new List<LanShotEnd>(), Flesh = new List<LanFlesh>(), Beams = new List<LanBeam>() };
    }

    /// <summary>한 번의 발사. 탄 번호는 FirstId 부터 Yaws 순서대로입니다.</summary>
    public struct LanShot
    {
        public uint FirstId;
        public byte PlayerId;  // 0 이면 몬스터가 쏨
        public uint MonsterId;
        public Vector3 Origin;
        public float[] Yaws;
        public float Speed, Range;
    }

    /// <summary>탄이 사거리 전에 끝남 (맞음·벽·가드).</summary>
    public struct LanShotEnd
    {
        public uint ShotId;
        public Vector3 Position;
        public bool Guarded;
    }

    /// <summary>레이저 광선. 판정은 끝났고 잔상만 그립니다.</summary>
    public struct LanBeam
    {
        public uint MonsterId;
        public Vector3 Origin, End;
    }

    public struct LanFlesh
    {
        public byte PlayerId; // 받는 사람
        public Vector3 Position;
        public byte Count;
    }
}
