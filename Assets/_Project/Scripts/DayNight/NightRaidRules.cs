using System;
using UnityEngine;

namespace Civilization.DayNight
{
    /// <summary>
    /// Inspector-supplied raid eligibility, count, and retry settings.
    /// </summary>
    public readonly struct NightRaidSettings
    {
        public NightRaidSettings(
            int requiredClanLevel,
            int vampireCount,
            float spawnRetrySeconds)
        {
            RequiredClanLevel = Mathf.Max(1, requiredClanLevel);
            VampireCount = Mathf.Max(1, vampireCount);
            SpawnRetrySeconds = IsFinite(spawnRetrySeconds) ? Mathf.Max(0f, spawnRetrySeconds) : 0f;
        }

        public int RequiredClanLevel { get; }
        public int VampireCount { get; }
        public float SpawnRetrySeconds { get; }

        private static bool IsFinite(float value)
        {
            return !float.IsNaN(value) && !float.IsInfinity(value);
        }
    }

    public enum NightRaidSessionPhase
    {
        Idle,
        AwaitingSpawn,
        Active,
        Ineligible
    }

    /// <summary>
    /// Pure raid eligibility and commit rules.
    /// </summary>
    public static class NightRaidRules
    {
        /// <summary>
        /// Raid eligibility is evaluated once at night start.
        /// </summary>
        public static bool IsEligible(
            int clanLevel,
            bool hasHome,
            int intactPerimeterSegments,
            int requiredClanLevel)
        {
            return hasHome &&
                   clanLevel >= Mathf.Max(1, requiredClanLevel) &&
                   intactPerimeterSegments > 0;
        }

        /// <summary>
        /// A spawn attempt may commit only when the complete wave passed validation.
        /// </summary>
        public static bool CanCommitSpawn(int selectedCount, int requiredCount)
        {
            return requiredCount > 0 && selectedCount == requiredCount;
        }

        public static bool HasBreach(int totalSegments, int intactSegments)
        {
            return totalSegments > intactSegments;
        }
    }

    /// <summary>
    /// Pure per-night raid lifecycle: eligibility, spawn retry timing, and all-or-nothing commit.
    /// </summary>
    public sealed class NightRaidSession
    {
        private readonly NightRaidSettings _settings;
        private bool _spawnDue;

        public NightRaidSession(NightRaidSettings settings)
        {
            _settings = settings;
            Reset();
        }

        public NightRaidSettings Settings => _settings;
        public NightRaidSessionPhase Phase { get; private set; }
        public int SpawnedCount { get; private set; }
        public float RetryRemainingSeconds { get; private set; }
        public bool IsPending => Phase == NightRaidSessionPhase.AwaitingSpawn;
        public bool IsActive => Phase == NightRaidSessionPhase.Active;

        /// <summary>
        /// Begins a night. Returns true when a spawn attempt is immediately due.
        /// </summary>
        public bool BeginNight(bool eligible)
        {
            if (!eligible)
            {
                Phase = NightRaidSessionPhase.Ineligible;
                SpawnedCount = 0;
                RetryRemainingSeconds = 0f;
                _spawnDue = false;
                return false;
            }

            Phase = NightRaidSessionPhase.AwaitingSpawn;
            SpawnedCount = 0;
            RetryRemainingSeconds = 0f;
            _spawnDue = true;
            return true;
        }

        /// <summary>
        /// Advances retry timing. Returns true when the manager should attempt a spawn now.
        /// </summary>
        public bool Tick(float deltaTime)
        {
            if (Phase != NightRaidSessionPhase.AwaitingSpawn)
            {
                return false;
            }

            if (_spawnDue)
            {
                _spawnDue = false;
                return true;
            }

            if (float.IsNaN(deltaTime) || float.IsInfinity(deltaTime) || deltaTime <= 0f)
            {
                return false;
            }

            RetryRemainingSeconds = Mathf.Max(0f, RetryRemainingSeconds - deltaTime);
            if (RetryRemainingSeconds > 0f)
            {
                return false;
            }

            RetryRemainingSeconds = 0f;
            return true;
        }

        public void NotifySpawnMissed()
        {
            if (Phase != NightRaidSessionPhase.AwaitingSpawn)
            {
                return;
            }

            _spawnDue = false;
            RetryRemainingSeconds = Mathf.Max(0f, _settings.SpawnRetrySeconds);
        }

        public bool NotifySpawnCommitted(int createdCount)
        {
            if (Phase != NightRaidSessionPhase.AwaitingSpawn ||
                !NightRaidRules.CanCommitSpawn(createdCount, _settings.VampireCount))
            {
                return false;
            }

            Phase = NightRaidSessionPhase.Active;
            SpawnedCount = createdCount;
            RetryRemainingSeconds = 0f;
            _spawnDue = false;
            return true;
        }

        public void EndNight()
        {
            Reset();
        }

        public void Reset()
        {
            Phase = NightRaidSessionPhase.Idle;
            SpawnedCount = 0;
            RetryRemainingSeconds = 0f;
            _spawnDue = false;
        }
    }
}
