using System;
using Civilization.DayNight;
using NUnit.Framework;

namespace Civilization.Tests
{
    public sealed class DayNightRulesTests
    {
        private static DayNightClock CreateClock(
            float day = 10f,
            float night = 4f,
            float warning = 2f)
        {
            return new DayNightClock(new DayNightSettings(day, night, warning));
        }

        [Test]
        public void SettingsRejectInvalidDurationsAndClampWarningToDay()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => new DayNightSettings(0f, 4f, 1f));
            Assert.Throws<ArgumentOutOfRangeException>(() => new DayNightSettings(float.NaN, 4f, 1f));
            Assert.Throws<ArgumentOutOfRangeException>(() => new DayNightSettings(10f, -1f, 1f));
            Assert.Throws<ArgumentOutOfRangeException>(() => new DayNightSettings(10f, 4f, -1f));
            Assert.Throws<ArgumentOutOfRangeException>(() => new DayNightSettings(10f, 4f, float.PositiveInfinity));

            var clamped = new DayNightSettings(10f, 4f, 25f);
            Assert.AreEqual(10f, clamped.WarningDurationSeconds, 0.0001f);
            Assert.AreEqual(14f, clamped.CycleDurationSeconds, 0.0001f);
        }

        [Test]
        public void ClockStartsAtBeginningOfDayWithFullDayRemaining()
        {
            DayNightClock clock = CreateClock();

            Assert.AreEqual(DayNightPhase.Day, clock.Phase);
            Assert.IsTrue(clock.IsDay);
            Assert.IsFalse(clock.IsNight);
            Assert.IsFalse(clock.IsWarning);
            Assert.AreEqual(0f, clock.PhaseElapsedSeconds, 0.0001f);
            Assert.AreEqual(10f, clock.PhaseRemainingSeconds, 0.0001f);
            Assert.AreEqual(10f, clock.TimeUntilNightSeconds, 0.0001f);
            Assert.AreEqual(0f, clock.TimeUntilDaySeconds, 0.0001f);
            Assert.AreEqual(0f, clock.PhaseProgress01, 0.0001f);
        }

        [Test]
        public void WarningStartsAtExactBoundaryAndFiresOnlyOncePerDay()
        {
            DayNightClock clock = CreateClock();

            DayNightTransitions before = clock.Tick(7.9f);
            Assert.IsFalse(before.WarningStarted);
            Assert.IsFalse(before.NightStarted);
            Assert.IsFalse(before.DayStarted);
            Assert.IsFalse(clock.IsWarning);
            Assert.AreEqual(2.1f, clock.TimeUntilNightSeconds, 0.0001f);

            DayNightTransitions warning = clock.Tick(0.1f);
            Assert.IsTrue(warning.WarningStarted);
            Assert.IsFalse(warning.NightStarted);
            Assert.IsFalse(warning.DayStarted);
            Assert.IsTrue(clock.IsDay);
            Assert.IsTrue(clock.IsWarning);
            Assert.AreEqual(2f, clock.WarningRemainingSeconds, 0.0001f);
            Assert.AreEqual(0f, clock.WarningProgress01, 0.001f);

            DayNightTransitions duringWarning = clock.Tick(1f);
            Assert.IsFalse(duringWarning.WarningStarted);
            Assert.IsTrue(clock.IsWarning);
            Assert.AreEqual(0.5f, clock.WarningProgress01, 0.001f);

            DayNightTransitions night = clock.Tick(1f);
            Assert.IsFalse(night.WarningStarted);
            Assert.IsTrue(night.NightStarted);
            Assert.IsFalse(night.DayStarted);
            Assert.IsTrue(clock.IsNight);
            Assert.IsFalse(clock.IsWarning);
            Assert.AreEqual(1f, clock.WarningProgress01, 0.001f);
            Assert.AreEqual(4f, clock.TimeUntilDaySeconds, 0.0001f);
        }

        [Test]
        public void ClockSplitsLargeDeltaAcrossMultipleBoundaries()
        {
            DayNightClock clock = CreateClock(10f, 4f, 2f);

            DayNightTransitions transitions = clock.Tick(12f);

            Assert.IsTrue(transitions.WarningStarted);
            Assert.IsTrue(transitions.NightStarted);
            Assert.AreEqual(DayNightPhase.Night, clock.Phase);
            Assert.AreEqual(2f, clock.PhaseElapsedSeconds, 0.0001f);

            DayNightTransitions toDayAndNextWarning = clock.Tick(2f + 8.5f);

            Assert.IsTrue(toDayAndNextWarning.DayStarted);
            Assert.IsTrue(toDayAndNextWarning.WarningStarted);
            Assert.IsFalse(toDayAndNextWarning.NightStarted);
            Assert.IsTrue(clock.IsWarning);
            Assert.AreEqual(1.5f, clock.WarningRemainingSeconds, 0.0001f);
        }

        [Test]
        public void ResetToDayReturnsToStartWithoutRepeatingWarningUntilNextWindow()
        {
            DayNightClock clock = CreateClock();

            clock.Tick(10f);
            Assert.IsTrue(clock.IsNight);

            clock.ResetToDay();
            Assert.IsTrue(clock.IsDay);
            Assert.IsFalse(clock.IsNight);
            Assert.IsFalse(clock.IsWarning);
            Assert.AreEqual(0f, clock.PhaseElapsedSeconds, 0.0001f);

            DayNightTransitions afterReset = clock.Tick(8f);
            Assert.IsTrue(afterReset.WarningStarted);
            Assert.IsFalse(afterReset.NightStarted);
        }

        [Test]
        public void NonPositiveOrInvalidDeltaDoesNotAdvanceClock()
        {
            DayNightClock clock = CreateClock();

            DayNightTransitions first = clock.Tick(0f);
            DayNightTransitions second = clock.Tick(-5f);
            DayNightTransitions third = clock.Tick(float.NaN);

            Assert.IsFalse(first.WarningStarted);
            Assert.IsFalse(second.WarningStarted);
            Assert.IsFalse(third.WarningStarted);
            Assert.AreEqual(0f, clock.PhaseElapsedSeconds, 0.0001f);
        }

        [Test]
        public void ZeroWarningDurationSkipsWarningWindowAndStillFiresNight()
        {
            DayNightClock clock = CreateClock(5f, 3f, 0f);

            DayNightTransitions early = clock.Tick(4.9f);
            Assert.IsFalse(early.WarningStarted);
            Assert.IsFalse(clock.IsWarning);

            DayNightTransitions night = clock.Tick(0.1f);
            Assert.IsFalse(night.WarningStarted);
            Assert.IsTrue(night.NightStarted);
            Assert.IsTrue(clock.IsNight);
        }
    }
}
