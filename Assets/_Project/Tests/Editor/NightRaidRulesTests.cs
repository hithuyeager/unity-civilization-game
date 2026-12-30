using System.Collections.Generic;
using Civilization.DayNight;
using Civilization.World;
using NUnit.Framework;
using UnityEngine;

namespace Civilization.Tests
{
    public sealed class NightRaidRulesTests
    {
        private static NightRaidWallCandidate Wall(
            HexCoord hex,
            int edge,
            Vector3 start,
            Vector3 end,
            float hp = 100f)
        {
            Vector3 midpoint = (start + end) * 0.5f;
            return new NightRaidWallCandidate(
                new WallEdgeKey(hex, edge),
                false,
                hp,
                100f,
                start,
                end,
                midpoint);
        }

        private static NightRaidSpawnCandidate Candidate(
            Vector3 position,
            bool exterior = true,
            bool walkable = true,
            bool clear = true,
            bool insideMap = true)
        {
            return new NightRaidSpawnCandidate(
                position,
                exterior,
                walkable,
                clear,
                insideMap);
        }

        [Test]
        public void SettingsClampMinimumsAndInvalidRetry()
        {
            var clamped = new NightRaidSettings(0, 0, -3f);
            Assert.AreEqual(1, clamped.RequiredClanLevel);
            Assert.AreEqual(1, clamped.VampireCount);
            Assert.AreEqual(0f, clamped.SpawnRetrySeconds, 0.0001f);

            var invalid = new NightRaidSettings(2, 3, float.NaN);
            Assert.AreEqual(0f, invalid.SpawnRetrySeconds, 0.0001f);
        }

        [Test]
        public void SessionBeginsAtIdleAndResetsCleanly()
        {
            var session = new NightRaidSession(new NightRaidSettings(2, 3, 5f));
            Assert.AreEqual(NightRaidSessionPhase.Idle, session.Phase);
            Assert.IsFalse(session.Tick(5f));
        }

        [Test]
        public void EligibilityEvaluatesOnceFromClanLevelHomeAndIntactWalls()
        {
            Assert.IsTrue(NightRaidRules.IsEligible(2, true, 1, 2));
            Assert.IsTrue(NightRaidRules.IsEligible(3, true, 6, 2));
            Assert.IsFalse(NightRaidRules.IsEligible(1, true, 6, 2));
            Assert.IsFalse(NightRaidRules.IsEligible(2, false, 6, 2));
            Assert.IsFalse(NightRaidRules.IsEligible(2, true, 0, 2));
            Assert.IsTrue(NightRaidRules.IsEligible(3, true, 6, 3));
        }

        [Test]
        public void IneligibleNightNeverRequestsSpawn()
        {
            var session = new NightRaidSession(new NightRaidSettings(2, 3, 5f));

            Assert.IsFalse(session.BeginNight(false));
            Assert.AreEqual(NightRaidSessionPhase.Ineligible, session.Phase);
            Assert.IsFalse(session.IsPending);
            Assert.IsFalse(session.IsActive);
            Assert.IsFalse(session.Tick(1f));
            Assert.IsFalse(session.Tick(100f));
            Assert.IsFalse(session.NotifySpawnCommitted(3));
        }

        [Test]
        public void EligibleNightSpawnsImmediatelyThenRetriesAtInterval()
        {
            var session = new NightRaidSession(new NightRaidSettings(2, 3, 5f));

            Assert.IsTrue(session.BeginNight(true));
            Assert.IsTrue(session.IsPending);
            Assert.IsTrue(session.Tick(0.016f));

            session.NotifySpawnMissed();
            Assert.IsTrue(session.IsPending);
            Assert.IsFalse(session.Tick(4.9f));
            Assert.IsFalse(session.Tick(0.05f));
            Assert.IsTrue(session.Tick(0.1f));
        }

        [Test]
        public void SpawnCommitRequiresCompleteWaveAndActivatesRaid()
        {
            var session = new NightRaidSession(new NightRaidSettings(2, 3, 5f));
            session.BeginNight(true);
            session.Tick(0.016f);

            Assert.IsFalse(session.NotifySpawnCommitted(0));
            Assert.IsFalse(session.NotifySpawnCommitted(2));
            Assert.IsFalse(session.NotifySpawnCommitted(4));
            Assert.IsTrue(session.IsPending);

            Assert.IsTrue(session.NotifySpawnCommitted(3));
            Assert.IsTrue(session.IsActive);
            Assert.AreEqual(3, session.SpawnedCount);
            Assert.IsFalse(session.Tick(10f));

            session.EndNight();
            Assert.AreEqual(NightRaidSessionPhase.Idle, session.Phase);
            Assert.AreEqual(0, session.SpawnedCount);
            Assert.IsFalse(session.IsActive);
        }

        [Test]
        public void CommitAndBreachRulesHandleBoundaries()
        {
            Assert.IsFalse(NightRaidRules.CanCommitSpawn(0, 0));
            Assert.IsFalse(NightRaidRules.CanCommitSpawn(0, 3));
            Assert.IsFalse(NightRaidRules.CanCommitSpawn(3, 0));
            Assert.IsTrue(NightRaidRules.CanCommitSpawn(3, 3));
            Assert.IsFalse(NightRaidRules.CanCommitSpawn(2, 3));

            Assert.IsFalse(NightRaidRules.HasBreach(0, 0));
            Assert.IsFalse(NightRaidRules.HasBreach(6, 6));
            Assert.IsTrue(NightRaidRules.HasBreach(6, 5));
            Assert.IsTrue(NightRaidRules.HasBreach(6, 0));
        }

        [Test]
        public void SpawnSelectorFiltersEveryInvalidReason()
        {
            var candidates = new List<NightRaidSpawnCandidate>
            {
                Candidate(new Vector3(0f, 0f, 0f), exterior: false),
                Candidate(new Vector3(10f, 0f, 0f), walkable: false),
                Candidate(new Vector3(20f, 0f, 0f), clear: false),
                Candidate(new Vector3(30f, 0f, 0f), insideMap: false),
                Candidate(new Vector3(float.NaN, 0f, 0f)),
                Candidate(new Vector3(1f, 0f, 0f)),
                Candidate(new Vector3(5f, 0f, 0f)),
                Candidate(new Vector3(9f, 0f, 0f))
            };
            var selected = new List<Vector3>();

            Assert.IsTrue(NightRaidSpawnSelector.TrySelect(candidates, 3, 2f, selected));
            Assert.AreEqual(3, selected.Count);
            Assert.AreEqual(new Vector3(1f, 0f, 0f), selected[0]);
            Assert.AreEqual(new Vector3(5f, 0f, 0f), selected[1]);
            Assert.AreEqual(new Vector3(9f, 0f, 0f), selected[2]);
        }

        [Test]
        public void SpawnSelectorIsAllOrNothingAndDeterministic()
        {
            var candidates = new List<NightRaidSpawnCandidate>
            {
                Candidate(new Vector3(0f, 0f, 0f)),
                Candidate(new Vector3(1f, 0f, 0f)),
                Candidate(new Vector3(10f, 5f, 0f))
            };
            var tooCrowded = new List<NightRaidSpawnCandidate>
            {
                Candidate(new Vector3(0f, 0f, 0f)),
                Candidate(new Vector3(1f, 0f, 0f)),
                Candidate(new Vector3(1.5f, 0f, 0f))
            };
            var selected = new List<Vector3>();

            Assert.IsFalse(NightRaidSpawnSelector.TrySelect(candidates, 3, 2f, selected));
            Assert.AreEqual(0, selected.Count);

            var reported = new List<Vector3> { new Vector3(99f, 0f, 99f) };
            Assert.IsFalse(NightRaidSpawnSelector.TrySelect(tooCrowded, 2, 2f, reported));
            Assert.AreEqual(0, reported.Count);

            var repeats = new List<NightRaidSpawnCandidate>
            {
                Candidate(new Vector3(-2f, 0f, 0f)),
                Candidate(new Vector3(1f, 0f, 0f)),
                Candidate(new Vector3(3f, 0f, 0f)),
                Candidate(new Vector3(4f, 0f, 0f))
            };
            var first = new List<Vector3>();
            var second = new List<Vector3>();
            Assert.IsTrue(NightRaidSpawnSelector.TrySelect(repeats, 2, 2f, first));
            Assert.IsTrue(NightRaidSpawnSelector.TrySelect(repeats, 2, 2f, second));
            CollectionAssert.AreEqual(first, second);
            Assert.AreEqual(new Vector3(-2f, 0f, 0f), first[0]);
            Assert.AreEqual(new Vector3(1f, 0f, 0f), first[1]);
        }

        [Test]
        public void ExteriorAttackerTargetsNearestIntactWallOverDefendersAndPlayer()
        {
            var walls = new List<NightRaidWallCandidate>
            {
                Wall(new HexCoord(0, 0), 0, new Vector3(10f, 0f, -5f), new Vector3(10f, 0f, 5f)),
                Wall(new HexCoord(0, 0), 1, new Vector3(20f, 0f, -5f), new Vector3(20f, 0f, 5f))
            };
            var defenderCandidates = new List<NightRaidDefenderCandidate>
            {
                new NightRaidDefenderCandidate(
                    DefenderHandle.ForGuard("guard-1"),
                    new Vector3(12f, 0f, 0f))
            };

            NightRaidTargetDecision decision = NightRaidTargeting.SelectTarget(
                new Vector3(9f, 0f, 0f),
                isInsideTerritory: false,
                hasBreach: false,
                walls,
                defenderCandidates,
                playerReachable: true);

            Assert.AreEqual(NightRaidTargetKind.WallSegment, decision.Kind);
            Assert.AreEqual(new WallEdgeKey(new HexCoord(0, 0), 0), decision.WallKey);
        }

        [Test]
        public void InsideOrBreachedAttackerTargetsDefenderThenPlayerThenWall()
        {
            var walls = new List<NightRaidWallCandidate>
            {
                Wall(new HexCoord(0, 0), 0, new Vector3(10f, 0f, -5f), new Vector3(10f, 0f, 5f))
            };
            var guard = new DefenderHandle(DefenderKind.Guard, "guard-1");
            var defenders = new List<NightRaidDefenderCandidate>
            {
                new NightRaidDefenderCandidate(guard, new Vector3(1f, 0f, 0f))
            };

            NightRaidTargetDecision insideDefender = NightRaidTargeting.SelectTarget(
                Vector3.zero,
                isInsideTerritory: true,
                hasBreach: false,
                walls,
                defenders,
                playerReachable: true);
            Assert.AreEqual(NightRaidTargetKind.Defender, insideDefender.Kind);
            Assert.AreEqual(guard, insideDefender.DefenderHandle);

            NightRaidTargetDecision breachPlayer = NightRaidTargeting.SelectTarget(
                new Vector3(9f, 0f, 0f),
                isInsideTerritory: false,
                hasBreach: true,
                walls,
                new List<NightRaidDefenderCandidate>(),
                playerReachable: true);
            Assert.AreEqual(NightRaidTargetKind.Player, breachPlayer.Kind);

            NightRaidTargetDecision fallbackWall = NightRaidTargeting.SelectTarget(
                new Vector3(9f, 0f, 0f),
                isInsideTerritory: false,
                hasBreach: true,
                walls,
                new List<NightRaidDefenderCandidate>(),
                playerReachable: false);
            Assert.AreEqual(NightRaidTargetKind.WallSegment, fallbackWall.Kind);
        }

        [Test]
        public void DestroyedWallsAreIgnoredAndNoTargetsReturnsNone()
        {
            var walls = new List<NightRaidWallCandidate>
            {
                Wall(new HexCoord(0, 0), 0, new Vector3(10f, 0f, -5f), new Vector3(10f, 0f, 5f), hp: 0f)
            };
            var defenders = new List<NightRaidDefenderCandidate>();

            NightRaidTargetDecision inside = NightRaidTargeting.SelectTarget(
                Vector3.zero,
                isInsideTerritory: true,
                hasBreach: true,
                walls,
                defenders,
                playerReachable: false);
            Assert.AreEqual(NightRaidTargetKind.None, inside.Kind);

            NightRaidTargetDecision exterior = NightRaidTargeting.SelectTarget(
                new Vector3(8f, 0f, 0f),
                isInsideTerritory: false,
                hasBreach: false,
                walls,
                defenders,
                playerReachable: false);
            Assert.AreEqual(NightRaidTargetKind.None, exterior.Kind);
        }

        [Test]
        public void TieBreaksUseWallKeyAndDefenderHandleRegardlessOfOrder()
        {
            var firstWall = Wall(new HexCoord(1, 0), 2, new Vector3(5f, 0f, -1f), new Vector3(5f, 0f, 1f));
            var secondWall = Wall(new HexCoord(0, 1), 0, new Vector3(-5f, 0f, -1f), new Vector3(-5f, 0f, 1f));

            NightRaidTargetDecision forward = NightRaidTargeting.SelectTarget(
                Vector3.zero,
                isInsideTerritory: false,
                hasBreach: false,
                new List<NightRaidWallCandidate> { firstWall, secondWall },
                new List<NightRaidDefenderCandidate>(),
                playerReachable: false);
            NightRaidTargetDecision reversed = NightRaidTargeting.SelectTarget(
                Vector3.zero,
                isInsideTerritory: false,
                hasBreach: false,
                new List<NightRaidWallCandidate> { secondWall, firstWall },
                new List<NightRaidDefenderCandidate>(),
                playerReachable: false);

            Assert.AreEqual(NightRaidTargetKind.WallSegment, forward.Kind);
            Assert.AreEqual(new WallEdgeKey(new HexCoord(0, 1), 0), forward.WallKey);
            Assert.AreEqual(forward.WallKey, reversed.WallKey);

            var guardB = new DefenderHandle(DefenderKind.Guard, "guard-b");
            var guardA = new DefenderHandle(DefenderKind.Guard, "guard-a");
            var boss = new DefenderHandle(DefenderKind.Boss, "boss");
            var forwardDefenders = new List<NightRaidDefenderCandidate>
            {
                new NightRaidDefenderCandidate(guardB, new Vector3(2f, 0f, 0f)),
                new NightRaidDefenderCandidate(boss, new Vector3(-2f, 0f, 0f)),
                new NightRaidDefenderCandidate(guardA, new Vector3(0f, 0f, 2f))
            };
            var reversedDefenders = new List<NightRaidDefenderCandidate>
            {
                new NightRaidDefenderCandidate(guardA, new Vector3(0f, 0f, 2f)),
                new NightRaidDefenderCandidate(guardB, new Vector3(2f, 0f, 0f)),
                new NightRaidDefenderCandidate(boss, new Vector3(-2f, 0f, 0f))
            };
            var noWalls = new List<NightRaidWallCandidate>();

            NightRaidTargetDecision forwardDefender = NightRaidTargeting.SelectTarget(
                Vector3.zero,
                isInsideTerritory: true,
                hasBreach: false,
                noWalls,
                forwardDefenders,
                playerReachable: false);
            NightRaidTargetDecision reversedDefender = NightRaidTargeting.SelectTarget(
                Vector3.zero,
                isInsideTerritory: true,
                hasBreach: false,
                noWalls,
                reversedDefenders,
                playerReachable: false);

            Assert.AreEqual(NightRaidTargetKind.Defender, forwardDefender.Kind);
            Assert.AreEqual(guardA, forwardDefender.DefenderHandle);
            Assert.AreEqual(forwardDefender.DefenderHandle, reversedDefender.DefenderHandle);
        }

        [Test]
        public void GeometryHelpersMeasureFlatDistanceAndClosestPoint()
        {
            Vector3 closest = NightRaidTargeting.ClosestPointOnSegmentXZ(
                new Vector3(3f, 7f, 4f),
                new Vector3(0f, 0f, 0f),
                new Vector3(10f, 0f, 0f));
            Assert.AreEqual(new Vector3(3f, 7f, 0f), closest);

            Vector3 clamped = NightRaidTargeting.ClosestPointOnSegmentXZ(
                new Vector3(-5f, 0f, 2f),
                new Vector3(0f, 0f, 0f),
                new Vector3(10f, 0f, 0f));
            Assert.AreEqual(new Vector3(0f, 0f, 0f), clamped);

            Assert.AreEqual(5f, NightRaidTargeting.FlatDistance(
                new Vector3(0f, 10f, 0f),
                new Vector3(3f, -5f, 4f)), 0.0001f);
            Assert.AreEqual(25f, NightRaidTargeting.FlatDistanceSquared(
                new Vector3(0f, 0f, 0f),
                new Vector3(3f, 99f, 4f)), 0.0001f);
        }
    }
}
