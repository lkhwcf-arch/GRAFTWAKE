using System;
using System.Collections.Generic;
using Mirror;
using N3.Protocol.V1;
using N3.Shared.Network;

namespace N3.Client.Battle
{
    /// <summary>
    /// 받은 스냅샷을 서버 tick 시간 순서로 쌓고, 서버보다 BufferSeconds 늦게 두 스냅샷 사이를 재생합니다 (Mirror SnapshotInterpolation 사용).
    /// 도착 간격이 흔들리거나 하나가 빠져도 서버가 계산한 속도 그대로 보입니다. 새 스냅샷이 끊기면 마지막 위치에서 멈춥니다 (앞질러 예측하지 않음).
    /// </summary>
    public class SnapshotPlayback<T>
    {
        const float SendInterval = 0.05f;               // 서버 스냅샷 주기 (초당 20회)
        public const double BufferSeconds = SendInterval * 2;
        static readonly SnapshotInterpolationSettings Settings = new SnapshotInterpolationSettings();

        struct Frame : Snapshot
        {
            public double remoteTime { get; set; }
            public double localTime { get; set; }
            public T State;
        }

        readonly SortedList<double, Frame> _buffer = new SortedList<double, Frame>();
        ExponentialMovingAverage _drift, _delivery;
        double _timeline, _timescale;
        uint _firstTick;

        public SnapshotPlayback() => Clear();

        public void Clear()
        {
            _buffer.Clear();
            _drift = new ExponentialMovingAverage(20 * Settings.driftEmaDuration);
            _delivery = new ExponentialMovingAverage(20 * Settings.deliveryTimeEmaDuration);
            _timeline = 0;
            _timescale = 1;
        }

        /// <summary>순서·내용 검사를 마친 스냅샷을 넣습니다. 객체를 보관하므로 넣은 뒤 바꾸지 않습니다.</summary>
        public void Add(T snapshot, uint tick, double localTime)
        {
            if (_buffer.Count == 0) _firstTick = tick;
            // uint32 순환을 넘어도 이어지도록 첫 tick과의 차이로 계산
            var frame = new Frame
            {
                remoteTime = RemoteTime(tick),
                localTime = localTime,
                State = snapshot,
            };
            SnapshotInterpolation.InsertAndAdjust(_buffer, Settings.bufferLimit, frame, ref _timeline, ref _timescale,
                SendInterval, BufferSeconds, Settings.catchupSpeed, Settings.slowdownSpeed,
                ref _drift, Settings.catchupNegativeThreshold, Settings.catchupPositiveThreshold, ref _delivery);
        }

        double RemoteTime(uint tick) => unchecked((int)(tick - _firstTick)) / (double)BattleNetwork.SimulationHz;

        /// <summary>재생이 그 스텝까지 왔는지. 스텝 번호가 붙은 이벤트(발사 등)를 화면과 같은 때에 보여 주는 데 씁니다.</summary>
        public bool Reached(uint tick) => _buffer.Count > 0 && RemoteTime(tick) <= _timeline;

        /// <summary>재생 시각(서버 초, 첫 스냅샷 기준). 프레임마다의 차이로 이벤트 연출(탄)을 화면과 같은 속도로 옮깁니다.</summary>
        public double Timeline => _timeline;

        /// <summary>그 스텝부터 지금 재생 시각까지 지난 서버 시간(초). 비어 있으면 0.</summary>
        public double Since(uint tick) => _buffer.Count > 0 ? _timeline - RemoteTime(tick) : 0;

        /// <summary>시간을 흘려 지금 보여 줄 두 스냅샷과 비율(0~1)을 얻습니다. seconds는 두 스냅샷 사이의 서버 시간(최신 위치에 멈춰 있으면 0). 비어 있으면 false.</summary>
        public bool Step(double deltaTime, out T from, out T to, out float t, out float seconds)
        {
            from = to = default;
            t = seconds = 0f;
            if (_buffer.Count == 0) return false;
            // 프레임이 크게 멈췄거나 스냅샷이 끊겼을 때 재생 시간이 최신 스냅샷을 앞지르면 받을 때마다 뚝뚝 끊기므로 앞지르지 않게 합니다
            SnapshotInterpolation.StepTime(Math.Min(deltaTime, BufferSeconds), ref _timeline, _timescale);
            var latest = _buffer.Keys[_buffer.Count - 1];
            _timeline = Math.Min(_timeline, latest);
            SnapshotInterpolation.StepInterpolation(_buffer, _timeline, out var a, out var b, out var ratio);
            from = a.State;
            to = b.State;
            t = (float)ratio;
            seconds = _timeline < latest ? (float)(b.remoteTime - a.remoteTime) : 0f;
            return true;
        }
    }

    /// <summary>전투 서버 스냅샷용.</summary>
    public sealed class SnapshotPlayback : SnapshotPlayback<BattleSnapshot>
    {
        public void Add(BattleSnapshot snapshot, double localTime) => Add(snapshot, snapshot.Tick, localTime);
    }
}
