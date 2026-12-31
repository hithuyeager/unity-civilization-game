using System;
using Civilization.DayNight;
using Unity.Netcode;
using UnityEngine;

namespace Civilization.Net
{
    /// <summary>
    /// Replicated snapshot of the server's single day/night clock. The server owns the
    /// authoritative clock; clients only read this snapshot, including after late joining.
    /// </summary>
    public struct NetDayNightState : INetworkSerializable, IEquatable<NetDayNightState>
    {
        public float CycleElapsedSeconds;
        public float DayDurationSeconds;
        public float NightDurationSeconds;
        public float WarningDurationSeconds;
        public byte PhaseValue;
        public bool InWarning;

        public DayNightPhase Phase =>
            PhaseValue == (byte)DayNightPhase.Night
                ? DayNightPhase.Night
                : DayNightPhase.Day;

        public bool IsDay => Phase == DayNightPhase.Day;
        public bool IsNight => Phase == DayNightPhase.Night;
        public bool IsWarning => IsDay && InWarning;

        public float PhaseElapsedSeconds => IsDay
            ? CycleElapsedSeconds
            : Mathf.Max(0f, CycleElapsedSeconds - DayDurationSeconds);

        public float PhaseRemainingSeconds => IsDay
            ? Mathf.Max(0f, DayDurationSeconds - CycleElapsedSeconds)
            : Mathf.Max(0f, DayDurationSeconds + NightDurationSeconds - CycleElapsedSeconds);

        public float TimeUntilNightSeconds => IsDay
            ? Mathf.Max(0f, DayDurationSeconds - CycleElapsedSeconds)
            : 0f;

        public float TimeUntilDaySeconds => IsNight
            ? Mathf.Max(0f, DayDurationSeconds + NightDurationSeconds - CycleElapsedSeconds)
            : 0f;

        public float WarningRemainingSeconds => IsWarning
            ? Mathf.Max(0f, DayDurationSeconds - CycleElapsedSeconds)
            : 0f;

        public float PhaseProgress01
        {
            get
            {
                float duration = IsDay
                    ? DayDurationSeconds
                    : NightDurationSeconds;
                if (duration <= 0f)
                {
                    return 0f;
                }

                return Mathf.Clamp01(PhaseElapsedSeconds / duration);
            }
        }

        public float WarningProgress01
        {
            get
            {
                if (IsNight)
                {
                    return 1f;
                }

                if (WarningDurationSeconds <= 0f)
                {
                    return 0f;
                }

                float warningStart = DayDurationSeconds - WarningDurationSeconds;
                return Mathf.Clamp01((CycleElapsedSeconds - warningStart) / WarningDurationSeconds);
            }
        }

        public void NetworkSerialize<T>(BufferSerializer<T> serializer)
            where T : IReaderWriter
        {
            serializer.SerializeValue(ref CycleElapsedSeconds);
            serializer.SerializeValue(ref DayDurationSeconds);
            serializer.SerializeValue(ref NightDurationSeconds);
            serializer.SerializeValue(ref WarningDurationSeconds);
            serializer.SerializeValue(ref PhaseValue);
            serializer.SerializeValue(ref InWarning);
        }

        public bool Equals(NetDayNightState other)
        {
            return CycleElapsedSeconds.Equals(other.CycleElapsedSeconds) &&
                   DayDurationSeconds.Equals(other.DayDurationSeconds) &&
                   NightDurationSeconds.Equals(other.NightDurationSeconds) &&
                   WarningDurationSeconds.Equals(other.WarningDurationSeconds) &&
                   PhaseValue == other.PhaseValue &&
                   InWarning == other.InWarning;
        }

        public override bool Equals(object obj)
        {
            return obj is NetDayNightState other && Equals(other);
        }

        public override int GetHashCode()
        {
            return HashCode.Combine(
                CycleElapsedSeconds,
                DayDurationSeconds,
                NightDurationSeconds,
                WarningDurationSeconds,
                PhaseValue,
                InWarning);
        }

        /// <summary>
        /// Captures every value clients need from the authoritative clock.
        /// </summary>
        public static NetDayNightState FromClock(DayNightClock clock)
        {
            if (clock == null)
            {
                throw new ArgumentNullException(nameof(clock));
            }

            DayNightSettings settings = clock.Settings;
            return new NetDayNightState
            {
                CycleElapsedSeconds = clock.IsDay
                    ? clock.PhaseElapsedSeconds
                    : settings.DayDurationSeconds + clock.PhaseElapsedSeconds,
                DayDurationSeconds = settings.DayDurationSeconds,
                NightDurationSeconds = settings.NightDurationSeconds,
                WarningDurationSeconds = settings.WarningDurationSeconds,
                PhaseValue = (byte)clock.Phase,
                InWarning = clock.IsWarning
            };
        }
    }

    /// <summary>
    /// The server-side authoritative clock wrapper. Only the server creates and advances
    /// this type; clients receive its state through NetDayNightManager.
    /// </summary>
    public sealed class NetDayNightServerClock
    {
        private readonly DayNightClock _clock;

        public NetDayNightServerClock(
            float dayDurationSeconds,
            float nightDurationSeconds,
            float warningDurationSeconds)
        {
            _clock = new DayNightClock(new DayNightSettings(
                Mathf.Max(1f, dayDurationSeconds),
                Mathf.Max(1f, nightDurationSeconds),
                Mathf.Max(0f, warningDurationSeconds)));
            CurrentState = NetDayNightState.FromClock(_clock);
        }

        public NetDayNightState CurrentState { get; private set; }

        public NetDayNightState Advance(float deltaTime)
        {
            _clock.Tick(deltaTime);
            CurrentState = NetDayNightState.FromClock(_clock);
            return CurrentState;
        }
    }
}
