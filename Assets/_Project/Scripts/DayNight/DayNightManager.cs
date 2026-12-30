using System;
using Civilization.Core;
using UnityEngine;

namespace Civilization.DayNight
{
    /// <summary>
    /// Owns the runtime day/night clock and raises boundary events for presentation and raids.
    /// </summary>
    [DefaultExecutionOrder(-500)]
    public sealed class DayNightManager : MonoBehaviour
    {
        [Header("Cycle Timing (seconds)")]
        [SerializeField, Min(1f)] private float dayDurationSeconds = 300f;
        [SerializeField, Min(1f)] private float nightDurationSeconds = 90f;
        [SerializeField, Min(0f)] private float warningDurationSeconds = 30f;

        private DayNightClock _clock;
        private GameSaveManager _saveManager;

        /// <summary>
        /// Raised when the warning window before night begins.
        /// </summary>
        public event Action WarningStarted;

        /// <summary>
        /// Raised when night begins.
        /// </summary>
        public event Action NightStarted;

        /// <summary>
        /// Raised when daytime begins.
        /// </summary>
        public event Action DayStarted;

        /// <summary>
        /// Raised when the cycle is reset to the start of daytime without advancing time.
        /// </summary>
        public event Action CycleReset;

        public DayNightClock Clock => _clock;
        public DayNightPhase Phase => _clock != null ? _clock.Phase : DayNightPhase.Day;
        public bool IsDay => _clock == null || _clock.IsDay;
        public bool IsNight => _clock != null && _clock.IsNight;
        public bool IsWarning => _clock != null && _clock.IsWarning;
        public float DayDurationSeconds => _clock != null ? _clock.Settings.DayDurationSeconds : dayDurationSeconds;
        public float NightDurationSeconds => _clock != null ? _clock.Settings.NightDurationSeconds : nightDurationSeconds;
        public float WarningDurationSeconds => _clock != null ? _clock.Settings.WarningDurationSeconds : warningDurationSeconds;
        public float TimeUntilNightSeconds => _clock != null ? _clock.TimeUntilNightSeconds : 0f;
        public float TimeUntilDaySeconds => _clock != null ? _clock.TimeUntilDaySeconds : 0f;
        public float WarningRemainingSeconds => _clock != null ? _clock.WarningRemainingSeconds : 0f;
        public float PhaseProgress01 => _clock != null ? _clock.PhaseProgress01 : 0f;
        public float WarningProgress01 => _clock != null ? _clock.WarningProgress01 : 0f;

        private void Awake()
        {
            _clock = new DayNightClock(new DayNightSettings(
                Mathf.Max(1f, dayDurationSeconds),
                Mathf.Max(1f, nightDurationSeconds),
                Mathf.Max(0f, warningDurationSeconds)));
            _saveManager = FindAnyObjectByType<GameSaveManager>();
            if (_saveManager != null)
            {
                _saveManager.WorldRestored += HandleWorldRestored;
            }
        }

        private void Start()
        {
            ResetCycle();
        }

        private void OnDestroy()
        {
            if (_saveManager != null)
            {
                _saveManager.WorldRestored -= HandleWorldRestored;
                _saveManager = null;
            }
        }

        private void Update()
        {
            Tick(Time.deltaTime);
        }

        /// <summary>
        /// Advances the clock and raises every crossed boundary event in order.
        /// </summary>
        public void Tick(float deltaTime)
        {
            if (_clock == null)
            {
                return;
            }

            DayNightTransitions transitions = _clock.Tick(deltaTime);
            if (transitions.WarningStarted)
            {
                WarningStarted?.Invoke();
            }

            if (transitions.NightStarted)
            {
                NightStarted?.Invoke();
            }

            if (transitions.DayStarted)
            {
                DayStarted?.Invoke();
            }
        }

        /// <summary>
        /// Advances through the normal cycle transitions until night begins.
        /// </summary>
        public void StartNight()
        {
            if (_clock == null || _clock.IsNight)
            {
                return;
            }

            for (int i = 0; i < 4 && !_clock.IsNight; i++)
            {
                float remaining = _clock.TimeUntilNightSeconds;
                if (remaining <= 0f)
                {
                    remaining = Mathf.Max(1f, DayDurationSeconds);
                }

                Tick(remaining + 0.001f);
            }
        }

        /// <summary>
        /// Resets the cycle to the start of daytime without advancing time.
        /// </summary>
        public void ResetCycle()
        {
            if (_clock == null)
            {
                return;
            }

            bool wasNight = _clock.IsNight;
            _clock.ResetToDay();
            CycleReset?.Invoke();
            if (wasNight)
            {
                DayStarted?.Invoke();
            }
        }

        private void HandleWorldRestored()
        {
            ResetCycle();
        }
    }
}
