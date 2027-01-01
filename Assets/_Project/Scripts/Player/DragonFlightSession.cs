using System;
using Civilization.Monsters;
using UnityEngine;

namespace Civilization.Player
{
    /// <summary>
    /// Runtime-only lifecycle phase of the captured Dragon.
    /// </summary>
    public enum DragonFlightPhase
    {
        Stored,
        Called,
        MountedGrounded,
        Flying,
        ForcedGlide
    }

    /// <summary>
    /// Inspector-supplied timing rules for the Dragon flight session.
    /// </summary>
    public readonly struct DragonFlightSettings
    {
        public DragonFlightSettings(
            float flightDurationSeconds,
            float lowEnergyWarningThreshold,
            float depletedLockoutSeconds,
            float landingRechargePerSecond,
            float shotEnergyCost,
            float shotCooldownSeconds)
        {
            FlightDurationSeconds = flightDurationSeconds;
            LowEnergyWarningThreshold = lowEnergyWarningThreshold;
            DepletedLockoutSeconds = depletedLockoutSeconds;
            LandingRechargePerSecond = landingRechargePerSecond;
            ShotEnergyCost = shotEnergyCost;
            ShotCooldownSeconds = shotCooldownSeconds;
        }

        public float FlightDurationSeconds { get; }
        public float LowEnergyWarningThreshold { get; }
        public float DepletedLockoutSeconds { get; }
        public float LandingRechargePerSecond { get; }
        public float ShotEnergyCost { get; }
        public float ShotCooldownSeconds { get; }
    }

    /// <summary>
    /// Pure rules for calling, mounting, flight energy, lockout, landing recharge, and shots.
    /// </summary>
    public sealed class DragonFlightSession
    {
        private const float EnergyEpsilon = 0.000001f;

        private readonly float _flightDurationSeconds;
        private readonly float _lowEnergyWarningThreshold;
        private readonly float _depletedLockoutSeconds;
        private readonly float _landingRechargePerSecond;
        private readonly float _shotEnergyCost;
        private readonly float _shotCooldownSeconds;

        public DragonFlightSession(DragonFlightSettings settings)
        {
            _flightDurationSeconds = Mathf.Max(0.01f, settings.FlightDurationSeconds);
            _lowEnergyWarningThreshold = Mathf.Clamp01(settings.LowEnergyWarningThreshold);
            _depletedLockoutSeconds = Mathf.Max(0f, settings.DepletedLockoutSeconds);
            _landingRechargePerSecond = Mathf.Clamp01(settings.LandingRechargePerSecond);
            _shotEnergyCost = Mathf.Clamp01(settings.ShotEnergyCost);
            _shotCooldownSeconds = Mathf.Max(0f, settings.ShotCooldownSeconds);
            ResetToStoredFull();
        }

        public DragonFlightPhase Phase { get; private set; }
        public float Energy { get; private set; }
        public float LockoutRemaining { get; private set; }
        public float CooldownRemaining { get; private set; }

        public float LowEnergyWarningThreshold => _lowEnergyWarningThreshold;
        public float ShotEnergyCost => _shotEnergyCost;

        public bool IsMounted =>
            Phase == DragonFlightPhase.MountedGrounded ||
            Phase == DragonFlightPhase.Flying ||
            Phase == DragonFlightPhase.ForcedGlide;

        public bool IsAirborneMounted =>
            Phase == DragonFlightPhase.Flying ||
            Phase == DragonFlightPhase.ForcedGlide;

        public bool IsLanded => !IsAirborneMounted;
        public bool IsGliding => Phase == DragonFlightPhase.ForcedGlide;
        public bool IsLockedOut => LockoutRemaining > 0f;
        public bool HasActiveDragon => Phase != DragonFlightPhase.Stored;
        public bool IsLowEnergy => Energy <= _lowEnergyWarningThreshold;

        public bool CanTakeOff =>
            Phase == DragonFlightPhase.MountedGrounded &&
            !IsLockedOut &&
            Energy > EnergyEpsilon;

        public bool CanFire =>
            IsMounted &&
            Phase != DragonFlightPhase.ForcedGlide &&
            !IsLockedOut &&
            CooldownRemaining <= 0f &&
            Energy + EnergyEpsilon >= _shotEnergyCost;

        /// <summary>
        /// Clears every runtime flight value and restores full energy for a new game or load.
        /// </summary>
        public void ResetToStoredFull()
        {
            Phase = DragonFlightPhase.Stored;
            Energy = 1f;
            LockoutRemaining = 0f;
            CooldownRemaining = 0f;
        }

        /// <summary>
        /// Transitions the Dragon from storage to a called, landed state without resetting timers.
        /// </summary>
        public bool TryBeginCall()
        {
            if (Phase != DragonFlightPhase.Stored)
            {
                return false;
            }

            Phase = DragonFlightPhase.Called;
            return true;
        }

        /// <summary>
        /// Returns a called, landed Dragon to storage without resetting energy or timers.
        /// </summary>
        public bool TryDismissCall()
        {
            if (Phase != DragonFlightPhase.Called)
            {
                return false;
            }

            Phase = DragonFlightPhase.Stored;
            return true;
        }

        /// <summary>
        /// Returns any called or mounted Dragon to storage while preserving energy, lockout, and cooldown.
        /// </summary>
        public void ReturnToStored()
        {
            Phase = DragonFlightPhase.Stored;
        }

        /// <summary>
        /// Mounts a called, landed Dragon without changing its energy or timers.
        /// </summary>
        public bool TryMount()
        {
            if (Phase != DragonFlightPhase.Called)
            {
                return false;
            }

            Phase = DragonFlightPhase.MountedGrounded;
            return true;
        }

        /// <summary>
        /// Dismounts only when the Dragon is already mounted and landed.
        /// </summary>
        public bool TryDismount()
        {
            if (Phase != DragonFlightPhase.MountedGrounded)
            {
                return false;
            }

            Phase = DragonFlightPhase.Called;
            return true;
        }

        /// <summary>
        /// Starts powered flight when mounted on the ground with energy available.
        /// </summary>
        public bool TryTakeOff()
        {
            if (!CanTakeOff)
            {
                return false;
            }

            Phase = DragonFlightPhase.Flying;
            return true;
        }

        /// <summary>
        /// Forces a flying Dragon into the same depleted forced glide used when energy runs out.
        /// </summary>
        public bool TryForceGlide()
        {
            if (Phase != DragonFlightPhase.Flying)
            {
                return false;
            }

            EnterDepletedState();
            return Phase == DragonFlightPhase.ForcedGlide;
        }

        /// <summary>
        /// Ends powered flight or forced glide when the Dragon reaches safe ground.
        /// </summary>
        public bool TryLand()
        {
            if (!IsAirborneMounted)
            {
                return false;
            }

            Phase = DragonFlightPhase.MountedGrounded;
            return true;
        }

        /// <summary>
        /// Atomically spends shot energy and starts the cooldown. Target resolution happens after this succeeds.
        /// </summary>
        public bool TryFire()
        {
            if (!CanFire)
            {
                return false;
            }

            Energy = Mathf.Clamp01(Energy - _shotEnergyCost);
            CooldownRemaining = _shotCooldownSeconds;
            if (Energy <= EnergyEpsilon)
            {
                EnterDepletedState();
            }

            return true;
        }

        /// <summary>
        /// Advances drain, lockout, landing recharge, and shot cooldown by the supplied delta time.
        /// </summary>
        public void Tick(float deltaTime)
        {
            if (!(deltaTime > 0f) || float.IsNaN(deltaTime) || float.IsInfinity(deltaTime))
            {
                return;
            }

            CooldownRemaining = Mathf.Max(0f, CooldownRemaining - deltaTime);

            if (Phase == DragonFlightPhase.Flying)
            {
                float secondsToEmpty = Energy * _flightDurationSeconds;
                if (deltaTime < secondsToEmpty)
                {
                    Energy = Mathf.Clamp01(Energy - deltaTime / _flightDurationSeconds);
                    return;
                }

                float remainingAfterDepletion = deltaTime - secondsToEmpty;
                Energy = 0f;
                Phase = DragonFlightPhase.ForcedGlide;
                LockoutRemaining = _depletedLockoutSeconds;
                if (LockoutRemaining <= 0f)
                {
                    LockoutRemaining = 0f;
                    Energy = 1f;
                    Phase = DragonFlightPhase.Flying;
                    return;
                }

                if (remainingAfterDepletion >= LockoutRemaining)
                {
                    LockoutRemaining = 0f;
                    Energy = 1f;
                    Phase = DragonFlightPhase.Flying;
                }
                else
                {
                    LockoutRemaining -= remainingAfterDepletion;
                }

                return;
            }

            float remaining = deltaTime;
            if (LockoutRemaining > 0f)
            {
                if (remaining >= LockoutRemaining)
                {
                    remaining -= LockoutRemaining;
                    LockoutRemaining = 0f;
                    Energy = 1f;
                    if (Phase == DragonFlightPhase.ForcedGlide)
                    {
                        Phase = DragonFlightPhase.Flying;
                    }
                }
                else
                {
                    LockoutRemaining -= remaining;
                    remaining = 0f;
                }
            }

            if (remaining > 0f &&
                Phase != DragonFlightPhase.ForcedGlide &&
                Energy > 0f &&
                Energy < 1f)
            {
                Energy = Mathf.Min(1f, Energy + remaining * _landingRechargePerSecond);
            }
        }

        private void EnterDepletedState()
        {
            Energy = 0f;
            if (Phase == DragonFlightPhase.Flying)
            {
                Phase = DragonFlightPhase.ForcedGlide;
            }

            if (_depletedLockoutSeconds <= 0f)
            {
                Energy = 1f;
                LockoutRemaining = 0f;
                return;
            }

            LockoutRemaining = _depletedLockoutSeconds;
        }
    }

    /// <summary>
    /// Pure damage-filter policy for the Dragon's burst attack.
    /// </summary>
    public static class DragonFireRules
    {
        /// <summary>
        /// Returns whether the supplied monster is a living, uncaptured hostile target.
        /// Horses and every non-enemy species are excluded.
        /// </summary>
        public static bool IsHostileTarget(MonsterData data, bool isDead)
        {
            return data != null &&
                   !data.IsCaptured &&
                   !isDead &&
                   data.Species == MonsterSpecies.Dog;
        }
    }
}
