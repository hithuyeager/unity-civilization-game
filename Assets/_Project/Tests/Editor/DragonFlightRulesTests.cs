using Civilization.Monsters;
using Civilization.Player;
using Civilization.World;
using NUnit.Framework;
using UnityEngine;

namespace Civilization.Tests
{
    public sealed class DragonFlightRulesTests
    {
        private static DragonFlightSession CreateSession()
        {
            return new DragonFlightSession(new DragonFlightSettings(
                60f,
                0.25f,
                10f,
                0.10f,
                0.15f,
                2f));
        }

        private static DragonFlightSession CreateFlyingSession()
        {
            DragonFlightSession session = CreateSession();
            Assert.IsTrue(session.TryBeginCall());
            Assert.IsTrue(session.TryMount());
            Assert.IsTrue(session.TryTakeOff());
            return session;
        }

        [Test]
        public void StartsStoredWithFullEnergyAndTimersPersistAcrossTransitions()
        {
            DragonFlightSession session = CreateSession();
            Assert.AreEqual(DragonFlightPhase.Stored, session.Phase);
            Assert.AreEqual(1f, session.Energy, 0.0001f);
            Assert.AreEqual(0f, session.LockoutRemaining, 0.0001f);
            Assert.AreEqual(0f, session.CooldownRemaining, 0.0001f);

            Assert.IsTrue(session.TryBeginCall());
            Assert.AreEqual(DragonFlightPhase.Called, session.Phase);
            Assert.IsTrue(session.TryMount());
            Assert.AreEqual(DragonFlightPhase.MountedGrounded, session.Phase);
            Assert.IsTrue(session.TryDismount());
            Assert.AreEqual(DragonFlightPhase.Called, session.Phase);
            Assert.IsTrue(session.TryDismissCall());
            Assert.AreEqual(DragonFlightPhase.Stored, session.Phase);

            Assert.IsTrue(session.TryBeginCall());
            Assert.AreEqual(DragonFlightPhase.Called, session.Phase);
            Assert.IsTrue(session.TryMount());
            Assert.IsTrue(session.TryTakeOff());
            Assert.AreEqual(DragonFlightPhase.Flying, session.Phase);
            session.Tick(30f);
            Assert.AreEqual(0.5f, session.Energy, 0.001f);

            session.ReturnToStored();
            Assert.AreEqual(DragonFlightPhase.Stored, session.Phase);
            Assert.AreEqual(0.5f, session.Energy, 0.001f);

            Assert.IsTrue(session.TryBeginCall());
            Assert.IsTrue(session.TryMount());
            Assert.AreEqual(0.5f, session.Energy, 0.001f);
        }

        [Test]
        public void FullFlightDrainsOverSixtySecondsThenForcesGlideAndLockout()
        {
            DragonFlightSession session = CreateFlyingSession();

            session.Tick(30f);
            Assert.AreEqual(0.5f, session.Energy, 0.001f);
            Assert.IsFalse(session.IsLowEnergy);

            session.Tick(14.5f);
            Assert.AreEqual(0.2583f, session.Energy, 0.001f);
            Assert.IsFalse(session.IsLowEnergy);

            session.Tick(0.6f);
            Assert.That(session.Energy, Is.LessThanOrEqualTo(0.25f));
            Assert.IsTrue(session.IsLowEnergy);
            Assert.AreEqual(DragonFlightPhase.Flying, session.Phase);

            float remainingToEmpty = session.Energy * 60f;
            session.Tick(remainingToEmpty);
            Assert.AreEqual(0f, session.Energy, 0.0001f);
            Assert.AreEqual(DragonFlightPhase.ForcedGlide, session.Phase);
            Assert.IsTrue(session.IsGliding);
            Assert.AreEqual(10f, session.LockoutRemaining, 0.001f);
            Assert.IsFalse(session.CanFire);
            Assert.IsFalse(session.TryFire());

            session.Tick(9.5f);
            Assert.AreEqual(DragonFlightPhase.ForcedGlide, session.Phase);
            Assert.AreEqual(0.5f, session.LockoutRemaining, 0.001f);
            Assert.AreEqual(0f, session.Energy, 0.0001f);
            Assert.IsFalse(session.CanFire);

            session.Tick(0.5f);
            Assert.AreEqual(DragonFlightPhase.Flying, session.Phase);
            Assert.AreEqual(0f, session.LockoutRemaining, 0.0001f);
            Assert.AreEqual(1f, session.Energy, 0.0001f);
            Assert.IsTrue(session.CanFire);
        }

        [Test]
        public void ForcedGlideBlocksFlightUntilLockoutEnds()
        {
            DragonFlightSession session = CreateFlyingSession();
            session.Tick(60f);
            Assert.AreEqual(DragonFlightPhase.ForcedGlide, session.Phase);
            Assert.IsTrue(session.IsLockedOut);

            Assert.IsTrue(session.TryLand());
            Assert.AreEqual(DragonFlightPhase.MountedGrounded, session.Phase);
            Assert.IsFalse(session.CanTakeOff);
            Assert.IsFalse(session.TryTakeOff());
            Assert.IsFalse(session.CanFire);
            Assert.IsFalse(session.TryFire());

            session.Tick(5f);
            Assert.AreEqual(5f, session.LockoutRemaining, 0.001f);
            Assert.AreEqual(0f, session.Energy, 0.0001f);
            Assert.IsFalse(session.TryTakeOff());

            session.Tick(5f);
            Assert.AreEqual(0f, session.LockoutRemaining, 0.0001f);
            Assert.AreEqual(1f, session.Energy, 0.0001f);
            Assert.IsTrue(session.CanTakeOff);
            Assert.IsTrue(session.TryTakeOff());
            Assert.AreEqual(DragonFlightPhase.Flying, session.Phase);
        }

        [Test]
        public void EarlyLandingRechargesAtTenPercentPerSecondWithoutResettingTimers()
        {
            DragonFlightSession session = CreateFlyingSession();
            session.Tick(30f);
            Assert.AreEqual(0.5f, session.Energy, 0.001f);
            Assert.IsTrue(session.TryLand());

            session.Tick(2f);
            Assert.AreEqual(0.7f, session.Energy, 0.001f);

            session.Tick(5f);
            Assert.AreEqual(1f, session.Energy, 0.0001f);

            Assert.IsTrue(session.TryFire());
            Assert.AreEqual(0.85f, session.Energy, 0.001f);
            Assert.AreEqual(2f, session.CooldownRemaining, 0.001f);

            Assert.IsTrue(session.TryDismount());
            Assert.IsTrue(session.TryDismissCall());
            Assert.IsTrue(session.TryBeginCall());
            Assert.AreEqual(0.85f, session.Energy, 0.001f);
            Assert.AreEqual(2f, session.CooldownRemaining, 0.001f);

            session.Tick(1f);
            Assert.AreEqual(0.95f, session.Energy, 0.001f);
            Assert.AreEqual(1f, session.CooldownRemaining, 0.001f);
        }

        [Test]
        public void ShotCostsFifteenPercentAndCooldownBlocksRapidShots()
        {
            DragonFlightSession session = CreateFlyingSession();

            Assert.IsTrue(session.CanFire);
            Assert.IsTrue(session.TryFire());
            Assert.AreEqual(0.85f, session.Energy, 0.001f);
            Assert.AreEqual(2f, session.CooldownRemaining, 0.001f);

            Assert.IsFalse(session.CanFire);
            Assert.IsFalse(session.TryFire());
            Assert.AreEqual(0.85f, session.Energy, 0.001f);
            Assert.AreEqual(2f, session.CooldownRemaining, 0.001f);

            session.Tick(1.5f);
            Assert.IsFalse(session.TryFire());
            Assert.AreEqual(0.85f - 1.5f / 60f, session.Energy, 0.001f);

            session.Tick(0.5f);
            Assert.AreEqual(0f, session.CooldownRemaining, 0.0001f);
            Assert.IsTrue(session.CanFire);
            Assert.IsTrue(session.TryFire());
            Assert.AreEqual(0.85f - 2f / 60f - 0.15f, session.Energy, 0.001f);
        }

        [Test]
        public void InsufficientEnergyDoesNotDeductOrStartCooldown()
        {
            DragonFlightSession session = new DragonFlightSession(new DragonFlightSettings(
                60f,
                0.25f,
                10f,
                0.10f,
                0.15f,
                0f));
            Assert.IsTrue(session.TryBeginCall());
            Assert.IsTrue(session.TryMount());

            for (int i = 0; i < 6; i++)
            {
                Assert.IsTrue(session.TryFire());
                Assert.AreEqual(0f, session.CooldownRemaining, 0.0001f);
            }

            Assert.AreEqual(0.10f, session.Energy, 0.001f);
            Assert.IsFalse(session.CanFire);
            Assert.IsFalse(session.TryFire());
            Assert.AreEqual(0.10f, session.Energy, 0.001f);
            Assert.AreEqual(0f, session.CooldownRemaining, 0.0001f);
            Assert.IsFalse(session.IsLockedOut);
        }

        [Test]
        public void FiringWithExactlyFifteenPercentEntersZeroEnergyRules()
        {
            DragonFlightSession session = CreateFlyingSession();
            session.Tick(51f);
            Assert.AreEqual(0.15f, session.Energy, 0.001f);
            Assert.IsTrue(session.TryFire());
            Assert.AreEqual(0f, session.Energy, 0.0001f);
            Assert.AreEqual(DragonFlightPhase.ForcedGlide, session.Phase);
            Assert.AreEqual(10f, session.LockoutRemaining, 0.001f);
            Assert.IsFalse(session.CanFire);
            Assert.IsFalse(session.TryFire());
        }

        [Test]
        public void DragonFireRulesOnlyAcceptLivingUncapturedDogs()
        {
            MonsterData dog = new MonsterData { Species = MonsterSpecies.Dog };
            MonsterData bird = new MonsterData { Species = MonsterSpecies.Bird };
            MonsterData horse = new MonsterData { Species = MonsterSpecies.Horse };
            MonsterData capturedDog = new MonsterData
            {
                Species = MonsterSpecies.Dog,
                IsCaptured = true
            };

            Assert.IsTrue(DragonFireRules.IsHostileTarget(dog, false));
            Assert.IsFalse(DragonFireRules.IsHostileTarget(dog, true));
            Assert.IsFalse(DragonFireRules.IsHostileTarget(bird, false));
            Assert.IsFalse(DragonFireRules.IsHostileTarget(horse, false));
            Assert.IsFalse(DragonFireRules.IsHostileTarget(capturedDog, false));
            Assert.IsFalse(DragonFireRules.IsHostileTarget(null, false));
        }

        [Test]
        public void GateDefenseBossDownStateCoversRestingPeriod()
        {
            GateDefenseSession defense = new GateDefenseSession(0.1f, 1f, 5f, 300f);
            DefenderHandle handle = DefenderHandle.ForBoss(BossIds.Dragon);
            defense.RegisterOrUpdateMaxHp(handle, 100f);
            Assert.IsFalse(defense.IsDown(handle));

            GateDefenseSession.DamageResult result = defense.ApplyDamage(handle, 100f);
            Assert.IsTrue(result.KnockedOut);
            Assert.IsTrue(defense.IsDown(handle));

            defense.Tick(299f);
            Assert.IsTrue(defense.IsDown(handle));
            defense.Tick(1f);
            Assert.IsFalse(defense.IsDown(handle));
        }
    }
}
