using System;
using UnityEngine;

namespace Civilization.DayNight
{
    /// <summary>
    /// Runtime day/night phase. The warning window belongs to the end of the day.
    /// </summary>
    public enum DayNightPhase
    {
        Day,
        Night
    }

    /// <summary>
    /// Inspector-supplied durations for the repeating day/night cycle.
    /// </summary>
    public readonly struct DayNightSettings
    {
        public DayNightSettings(
            float dayDurationSeconds,
            float nightDurationSeconds,
            float warningDurationSeconds)
        {
            if (!IsFinite(dayDurationSeconds) || dayDurationSeconds <= 0f)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(dayDurationSeconds),
                    "Day duration must be finite and greater than zero.");
            }

            if (!IsFinite(nightDurationSeconds) || nightDurationSeconds <= 0f)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(nightDurationSeconds),
                    "Night duration must be finite and greater than zero.");
            }

            if (!IsFinite(warningDurationSeconds) || warningDurationSeconds < 0f)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(warningDurationSeconds),
                    "Warning duration must be finite and non-negative.");
            }

            DayDurationSeconds = dayDurationSeconds;
            NightDurationSeconds = nightDurationSeconds;
            WarningDurationSeconds = Mathf.Min(warningDurationSeconds, dayDurationSeconds);
        }

        public float DayDurationSeconds { get; }
        public float NightDurationSeconds { get; }
        public float WarningDurationSeconds { get; }
        public float CycleDurationSeconds => DayDurationSeconds + NightDurationSeconds;

        private static bool IsFinite(float value)
        {
            return !float.IsNaN(value) && !float.IsInfinity(value);
        }
    }

    /// <summary>
    /// Boundary transitions produced by one Tick call. A single large delta can cross multiple boundaries.
    /// </summary>
    public readonly struct DayNightTransitions
    {
        public DayNightTransitions(bool warningStarted, bool nightStarted, bool dayStarted)
        {
            WarningStarted = warningStarted;
            NightStarted = nightStarted;
            DayStarted = dayStarted;
        }

        public bool WarningStarted { get; }
        public bool NightStarted { get; }
        public bool DayStarted { get; }
    }

    /// <summary>
    /// Pure runtime clock for the repeating day/warning/night cycle.
    /// </summary>
    public sealed class DayNightClock
    {
        private const float BoundaryEpsilon = 0.00001f;

        private readonly DayNightSettings _settings;
        private float _cycleElapsed;
        private bool _warningAnnounced;

        public DayNightClock(DayNightSettings settings)
        {
            _settings = settings;
            ResetToDay();
        }

        public DayNightSettings Settings => _settings;

        public DayNightPhase Phase =>
            _cycleElapsed < _settings.DayDurationSeconds ? DayNightPhase.Day : DayNightPhase.Night;

        public bool IsDay => Phase == DayNightPhase.Day;
        public bool IsNight => Phase == DayNightPhase.Night;
        public bool IsWarning =>
            IsDay &&
            _settings.WarningDurationSeconds > 0f &&
            _cycleElapsed >= _settings.DayDurationSeconds - _settings.WarningDurationSeconds - BoundaryEpsilon;

        public float PhaseElapsedSeconds => IsDay
            ? _cycleElapsed
            : Mathf.Max(0f, _cycleElapsed - _settings.DayDurationSeconds);

        public float PhaseRemainingSeconds => IsDay
            ? Mathf.Max(0f, _settings.DayDurationSeconds - _cycleElapsed)
            : Mathf.Max(0f, _settings.CycleDurationSeconds - _cycleElapsed);

        public float TimeUntilNightSeconds => IsDay
            ? Mathf.Max(0f, _settings.DayDurationSeconds - _cycleElapsed)
            : 0f;

        public float TimeUntilDaySeconds => IsNight
            ? Mathf.Max(0f, _settings.CycleDurationSeconds - _cycleElapsed)
            : 0f;

        public float WarningRemainingSeconds => IsWarning
            ? Mathf.Max(0f, _settings.DayDurationSeconds - _cycleElapsed)
            : 0f;

        public float PhaseProgress01
        {
            get
            {
                float duration = IsDay
                    ? _settings.DayDurationSeconds
                    : _settings.NightDurationSeconds;
                if (duration <= 0f)
                {
                    return 0f;
                }

                return Mathf.Clamp01(PhaseElapsedSeconds / duration);
            }
        }

        /// <summary>
        /// Progress through the warning window: 0 at warning start and 1 at night start.
        /// </summary>
        public float WarningProgress01
        {
            get
            {
                if (IsNight)
                {
                    return 1f;
                }

                float warningDuration = _settings.WarningDurationSeconds;
                if (warningDuration <= 0f)
                {
                    return 0f;
                }

                float warningStart = _settings.DayDurationSeconds - warningDuration;
                return Mathf.Clamp01((_cycleElapsed - warningStart) / warningDuration);
            }
        }

        /// <summary>
        /// Advances the clock, splitting the delta across any crossed boundaries.
        /// </summary>
        public DayNightTransitions Tick(float deltaTime)
        {
            if (!IsFinite(deltaTime) || deltaTime <= 0f)
            {
                return default;
            }

            bool warningStarted = false;
            bool nightStarted = false;
            bool dayStarted = false;
            float remaining = deltaTime;
            float dayDuration = _settings.DayDurationSeconds;
            float nightDuration = _settings.NightDurationSeconds;
            float warningDuration = _settings.WarningDurationSeconds;
            int guard = 0;

            while (guard++ < 1024)
            {
                if (_cycleElapsed < dayDuration - BoundaryEpsilon)
                {
                    float warningStart = dayDuration - warningDuration;
                    if (warningDuration > 0f)
                    {
                        if (_cycleElapsed < warningStart - BoundaryEpsilon)
                        {
                            float toWarning = warningStart - _cycleElapsed;
                            if (remaining < toWarning - BoundaryEpsilon)
                            {
                                _cycleElapsed += remaining;
                                break;
                            }

                            _cycleElapsed = warningStart;
                            remaining = Mathf.Max(0f, remaining - toWarning);
                        }

                        if (!_warningAnnounced)
                        {
                            _warningAnnounced = true;
                            warningStarted = true;
                        }
                    }

                    float toNight = dayDuration - _cycleElapsed;
                    if (remaining < toNight - BoundaryEpsilon)
                    {
                        _cycleElapsed += remaining;
                        break;
                    }

                    _cycleElapsed = dayDuration;
                    remaining = Mathf.Max(0f, remaining - toNight);
                    nightStarted = true;
                    if (remaining <= BoundaryEpsilon)
                    {
                        break;
                    }

                    continue;
                }

                float nightElapsed = Mathf.Max(0f, _cycleElapsed - dayDuration);
                float toDay = nightDuration - nightElapsed;
                if (remaining < toDay - BoundaryEpsilon)
                {
                    _cycleElapsed += remaining;
                    break;
                }

                _cycleElapsed = 0f;
                _warningAnnounced = false;
                remaining = Mathf.Max(0f, remaining - toDay);
                dayStarted = true;
                if (remaining <= BoundaryEpsilon)
                {
                    break;
                }
            }

            return new DayNightTransitions(warningStarted, nightStarted, dayStarted);
        }

        /// <summary>
        /// Resets to the beginning of the day without raising transitions.
        /// </summary>
        public void ResetToDay()
        {
            _cycleElapsed = 0f;
            _warningAnnounced = false;
        }

        private static bool IsFinite(float value)
        {
            return !float.IsNaN(value) && !float.IsInfinity(value);
        }
    }
}
