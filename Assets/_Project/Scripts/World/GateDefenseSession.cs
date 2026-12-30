using System;
using System.Collections.Generic;
using UnityEngine;

namespace Civilization.World
{
    /// <summary>
    /// Identifies a gate defender independently of its station visual.
    /// </summary>
    public enum DefenderKind
    {
        Guard,
        Boss
    }

    /// <summary>
    /// Stable runtime identity of an assigned guard or gate boss.
    /// </summary>
    public readonly struct DefenderHandle : IEquatable<DefenderHandle>
    {
        public DefenderHandle(DefenderKind kind, string id)
        {
            Kind = kind;
            Id = id ?? string.Empty;
        }

        public DefenderKind Kind { get; }
        public string Id { get; }

        public static DefenderHandle ForGuard(string stableId)
        {
            return new DefenderHandle(DefenderKind.Guard, stableId);
        }

        public static DefenderHandle ForBoss(string bossId)
        {
            return new DefenderHandle(DefenderKind.Boss, bossId);
        }

        public bool Equals(DefenderHandle other)
        {
            return Kind == other.Kind && string.Equals(Id, other.Id, StringComparison.Ordinal);
        }

        public override bool Equals(object obj)
        {
            return obj is DefenderHandle other && Equals(other);
        }

        public override int GetHashCode()
        {
            return HashCode.Combine((int)Kind, StringComparer.Ordinal.GetHashCode(Id));
        }

        public static bool operator ==(DefenderHandle left, DefenderHandle right)
        {
            return left.Equals(right);
        }

        public static bool operator !=(DefenderHandle left, DefenderHandle right)
        {
            return !left.Equals(right);
        }
    }

    /// <summary>
    /// Transient duty health, recovery, and knockout state for gate defenders.
    /// This is intentionally not part of the saved game state.
    /// </summary>
    public sealed class GateDefenseSession
    {
        public readonly struct HealthSnapshot
        {
            public HealthSnapshot(float currentHp, float maxHp, bool isDown)
            {
                CurrentHp = currentHp;
                MaxHp = maxHp;
                IsDown = isDown;
            }

            public float CurrentHp { get; }
            public float MaxHp { get; }
            public bool IsDown { get; }
        }

        public readonly struct DamageResult
        {
            public DamageResult(bool applied, bool knockedOut)
            {
                Applied = applied;
                KnockedOut = knockedOut;
            }

            public bool Applied { get; }
            public bool KnockedOut { get; }
        }

        private sealed class DefenderRecord
        {
            public float CurrentHp;
            public float MaxHp;
            public float UnhurtSeconds;
            public float DownSecondsRemaining;
            public bool IsDown;
        }

        private const float MinimumMaxHp = 0.01f;
        private const float MinimumDownSeconds = 0.01f;

        private readonly Dictionary<DefenderHandle, DefenderRecord> _records = new();
        private readonly float _healFractionPerSecond;
        private readonly float _healDelaySeconds;
        private readonly float _guardDownSeconds;
        private readonly float _bossDownSeconds;

        public GateDefenseSession(
            float healFractionPerSecond,
            float healDelaySeconds,
            float guardDownSeconds,
            float bossDownSeconds)
        {
            _healFractionPerSecond = ResolveNonNegative(healFractionPerSecond);
            _healDelaySeconds = ResolveNonNegative(healDelaySeconds);
            _guardDownSeconds = ResolveMinimum(guardDownSeconds, MinimumDownSeconds);
            _bossDownSeconds = ResolveMinimum(bossDownSeconds, MinimumDownSeconds);
        }

        private static bool IsFinite(float value)
        {
            return !float.IsNaN(value) && !float.IsInfinity(value);
        }

        private static float ResolveNonNegative(float value)
        {
            return IsFinite(value) ? Mathf.Max(0f, value) : 0f;
        }

        private static float ResolveMinimum(float value, float minimum)
        {
            return IsFinite(value) ? Mathf.Max(minimum, value) : minimum;
        }

        public IEnumerable<DefenderHandle> Handles => _records.Keys;

        public void Reset()
        {
            _records.Clear();
        }

        public void RegisterOrUpdateMaxHp(DefenderHandle handle, float maxHp)
        {
            if (!_records.TryGetValue(handle, out DefenderRecord record))
            {
                float resolvedMaxHp = ResolveMinimum(maxHp, MinimumMaxHp);
                _records.Add(handle, new DefenderRecord
                {
                    CurrentHp = resolvedMaxHp,
                    MaxHp = resolvedMaxHp
                });
                return;
            }

            SetMaxHp(handle, maxHp);
        }

        public void SetMaxHp(DefenderHandle handle, float maxHp)
        {
            if (!_records.TryGetValue(handle, out DefenderRecord record))
            {
                return;
            }

            float resolvedMaxHp = ResolveMinimum(maxHp, MinimumMaxHp);
            if (Mathf.Approximately(record.MaxHp, resolvedMaxHp))
            {
                return;
            }

            if (record.IsDown)
            {
                record.MaxHp = resolvedMaxHp;
                record.CurrentHp = 0f;
                return;
            }

            float ratio = record.MaxHp > 0f ? Mathf.Clamp01(record.CurrentHp / record.MaxHp) : 1f;
            record.MaxHp = resolvedMaxHp;
            record.CurrentHp = Mathf.Clamp(ratio * resolvedMaxHp, 0f, resolvedMaxHp);
        }

        public bool TryGetHealth(DefenderHandle handle, out HealthSnapshot snapshot)
        {
            if (_records.TryGetValue(handle, out DefenderRecord record))
            {
                snapshot = new HealthSnapshot(record.CurrentHp, record.MaxHp, record.IsDown);
                return true;
            }

            snapshot = default;
            return false;
        }

        public bool IsAvailable(DefenderHandle handle)
        {
            return _records.TryGetValue(handle, out DefenderRecord record) &&
                   !record.IsDown &&
                   record.CurrentHp > 0f;
        }

        public bool IsDown(DefenderHandle handle)
        {
            return _records.TryGetValue(handle, out DefenderRecord record) && record.IsDown;
        }

        public DamageResult ApplyDamage(DefenderHandle handle, float amount)
        {
            if (amount <= 0f || float.IsNaN(amount) || float.IsInfinity(amount))
            {
                return new DamageResult(false, false);
            }

            if (!_records.TryGetValue(handle, out DefenderRecord record) || record.IsDown || record.CurrentHp <= 0f)
            {
                return new DamageResult(false, false);
            }

            record.CurrentHp = Mathf.Max(0f, record.CurrentHp - amount);
            record.UnhurtSeconds = 0f;
            if (record.CurrentHp > 0f)
            {
                return new DamageResult(true, false);
            }

            record.IsDown = true;
            record.CurrentHp = 0f;
            record.DownSecondsRemaining = handle.Kind == DefenderKind.Guard
                ? _guardDownSeconds
                : _bossDownSeconds;
            return new DamageResult(true, true);
        }

        public void Tick(float deltaTime)
        {
            if (deltaTime <= 0f || float.IsNaN(deltaTime) || float.IsInfinity(deltaTime))
            {
                return;
            }

            foreach (DefenderRecord record in _records.Values)
            {
                if (record.IsDown)
                {
                    record.DownSecondsRemaining -= deltaTime;
                    if (record.DownSecondsRemaining <= 0f)
                    {
                        record.DownSecondsRemaining = 0f;
                        record.IsDown = false;
                        record.CurrentHp = record.MaxHp;
                        record.UnhurtSeconds = 0f;
                    }
                    continue;
                }

                if (record.CurrentHp >= record.MaxHp)
                {
                    continue;
                }

                float healTimeBefore = Mathf.Max(0f, record.UnhurtSeconds - _healDelaySeconds);
                record.UnhurtSeconds += deltaTime;
                float healTimeAfter = Mathf.Max(0f, record.UnhurtSeconds - _healDelaySeconds);
                float healingDelta = healTimeAfter - healTimeBefore;
                if (healingDelta <= 0f)
                {
                    continue;
                }

                record.CurrentHp = Mathf.Min(
                    record.MaxHp,
                    record.CurrentHp + record.MaxHp * _healFractionPerSecond * healingDelta);
            }
        }
    }
}
