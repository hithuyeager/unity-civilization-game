using Civilization.DayNight;
using Civilization.Net;
using NUnit.Framework;

namespace Civilization.Tests
{
    public sealed class NetDayNightRulesTests
    {
        private const float Tolerance = 0.0001f;

        private static void AssertStateMatchesClock(NetDayNightState state, DayNightClock clock)
        {
            float expectedCycleElapsed = clock.IsDay
                ? clock.PhaseElapsedSeconds
                : clock.Settings.DayDurationSeconds + clock.PhaseElapsedSeconds;

            Assert.AreEqual(expectedCycleElapsed, state.CycleElapsedSeconds, Tolerance);
            Assert.AreEqual(clock.Settings.DayDurationSeconds, state.DayDurationSeconds, Tolerance);
            Assert.AreEqual(clock.Settings.NightDurationSeconds, state.NightDurationSeconds, Tolerance);
            Assert.AreEqual(clock.Settings.WarningDurationSeconds, state.WarningDurationSeconds, Tolerance);
            Assert.AreEqual(clock.Phase, state.Phase);
            Assert.AreEqual(clock.IsDay, state.IsDay);
            Assert.AreEqual(clock.IsNight, state.IsNight);
            Assert.AreEqual(clock.IsWarning, state.IsWarning);
            Assert.AreEqual(clock.PhaseElapsedSeconds, state.PhaseElapsedSeconds, Tolerance);
            Assert.AreEqual(clock.PhaseRemainingSeconds, state.PhaseRemainingSeconds, Tolerance);
            Assert.AreEqual(clock.TimeUntilNightSeconds, state.TimeUntilNightSeconds, Tolerance);
            Assert.AreEqual(clock.TimeUntilDaySeconds, state.TimeUntilDaySeconds, Tolerance);
            Assert.AreEqual(clock.WarningRemainingSeconds, state.WarningRemainingSeconds, Tolerance);
            Assert.AreEqual(clock.PhaseProgress01, state.PhaseProgress01, Tolerance);
            Assert.AreEqual(clock.WarningProgress01, state.WarningProgress01, Tolerance);
        }

        [Test]
        public void ServerClockClampsDurationsLikeSinglePlayerManager()
        {
            var server = new NetDayNightServerClock(0f, -5f, 99f);

            NetDayNightState state = server.CurrentState;
            Assert.AreEqual(1f, state.DayDurationSeconds, Tolerance);
            Assert.AreEqual(1f, state.NightDurationSeconds, Tolerance);
            Assert.AreEqual(1f, state.WarningDurationSeconds, Tolerance);
            Assert.AreEqual(DayNightPhase.Day, state.Phase);
            Assert.IsTrue(state.IsDay);
            Assert.IsFalse(state.IsNight);
            Assert.IsTrue(state.IsWarning);
            Assert.AreEqual(1f, state.TimeUntilNightSeconds, Tolerance);
            Assert.AreEqual(1f, state.WarningRemainingSeconds, Tolerance);
        }

        [Test]
        public void ServerClockMatchesSinglePlayerClockAcrossFullTimeline()
        {
            var settings = new DayNightSettings(10f, 4f, 2f);
            var reference = new DayNightClock(settings);
            var server = new NetDayNightServerClock(10f, 4f, 2f);

            float[] steps =
            {
                0.5f, 2.5f, 4.9f, 0.1f, 1f, 1f, 2f, 3.99f, 0.01f, 0.5f,
                30f, 0.25f, 13.75f, 60f, 0.1f
            };

            for (int i = 0; i < steps.Length; i++)
            {
                reference.Tick(steps[i]);
                NetDayNightState state = server.Advance(steps[i]);

                AssertStateMatchesClock(state, reference);
                AssertStateMatchesClock(server.CurrentState, reference);
            }
        }

        [Test]
        public void StateFromClockPreservesWarningAndNightTiming()
        {
            var clock = new DayNightClock(new DayNightSettings(10f, 4f, 2f));

            clock.Tick(8.5f);
            NetDayNightState warningState = NetDayNightState.FromClock(clock);
            AssertStateMatchesClock(warningState, clock);
            Assert.IsTrue(warningState.IsWarning);
            Assert.AreEqual(1.5f, warningState.WarningRemainingSeconds, Tolerance);

            clock.Tick(2.5f);
            NetDayNightState nightState = NetDayNightState.FromClock(clock);
            AssertStateMatchesClock(nightState, clock);
            Assert.IsTrue(nightState.IsNight);
            Assert.AreEqual(1f, nightState.PhaseElapsedSeconds, Tolerance);
            Assert.AreEqual(3f, nightState.TimeUntilDaySeconds, Tolerance);
        }

        [Test]
        public void ClientSnapshotAgreesWithServerThroughEveryPhase()
        {
            var server = new NetDayNightServerClock(10f, 4f, 2f);
            var reference = new DayNightClock(new DayNightSettings(10f, 4f, 2f));

            float[] steps = { 3f, 4.5f, 1.5f, 1f, 3f, 7.5f };
            for (int i = 0; i < steps.Length; i++)
            {
                reference.Tick(steps[i]);
                server.Advance(steps[i]);

                NetDayNightState clientSnapshot = server.CurrentState;
                AssertStateMatchesClock(clientSnapshot, reference);
            }
        }

        [Test]
        public void LateJoinSnapshotCarriesFullClockAndDurations()
        {
            var server = new NetDayNightServerClock(10f, 4f, 2f);
            server.Advance(8.5f);

            NetDayNightState warningSnapshot = server.CurrentState;
            Assert.IsTrue(warningSnapshot.IsWarning);
            Assert.AreEqual(8.5f, warningSnapshot.CycleElapsedSeconds, Tolerance);
            Assert.AreEqual(10f, warningSnapshot.DayDurationSeconds, Tolerance);
            Assert.AreEqual(4f, warningSnapshot.NightDurationSeconds, Tolerance);
            Assert.AreEqual(2f, warningSnapshot.WarningDurationSeconds, Tolerance);
            Assert.AreEqual(1.5f, warningSnapshot.WarningRemainingSeconds, Tolerance);

            server.Advance(2.5f);
            NetDayNightState nightSnapshot = server.CurrentState;
            Assert.IsTrue(nightSnapshot.IsNight);
            Assert.AreEqual(11f, nightSnapshot.CycleElapsedSeconds, Tolerance);
            Assert.AreEqual(1f, nightSnapshot.PhaseElapsedSeconds, Tolerance);
            Assert.AreEqual(3f, nightSnapshot.TimeUntilDaySeconds, Tolerance);

            server.Advance(5.25f);
            NetDayNightState nextDaySnapshot = server.CurrentState;
            Assert.IsTrue(nextDaySnapshot.IsDay);
            Assert.IsFalse(nextDaySnapshot.IsWarning);
            Assert.AreEqual(2.25f, nextDaySnapshot.CycleElapsedSeconds, Tolerance);
            Assert.AreEqual(7.75f, nextDaySnapshot.TimeUntilNightSeconds, Tolerance);
        }

        [Test]
        public void SnapshotStaysFrozenAndOnlyServerAdvanceMovesTime()
        {
            var server = new NetDayNightServerClock(10f, 4f, 2f);
            server.Advance(3f);

            NetDayNightState snapshot = server.CurrentState;
            Assert.AreEqual(3f, snapshot.CycleElapsedSeconds, Tolerance);
            Assert.AreEqual(7f, snapshot.TimeUntilNightSeconds, Tolerance);
            Assert.AreEqual(snapshot, server.CurrentState);

            NetDayNightState next = server.Advance(2f);
            Assert.AreEqual(5f, next.CycleElapsedSeconds, Tolerance);
            Assert.AreEqual(3f, snapshot.CycleElapsedSeconds, Tolerance);
            Assert.AreNotEqual(snapshot, next);
            Assert.AreEqual(next, server.CurrentState);
        }

        [Test]
        public void StateChangesEveryTickSoReplicationDetectsClockMoves()
        {
            var server = new NetDayNightServerClock(10f, 4f, 2f);
            NetDayNightState previous = server.CurrentState;

            for (int i = 0; i < 5; i++)
            {
                NetDayNightState next = server.Advance(0.25f);
                Assert.AreNotEqual(previous, next);
                previous = next;
            }

            Assert.AreEqual(previous, server.Advance(0f));
            Assert.AreEqual(previous, server.Advance(-1f));
            Assert.AreEqual(previous, server.Advance(float.NaN));
        }
    }
}
