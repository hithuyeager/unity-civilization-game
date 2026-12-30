using System;
using System.Collections.Generic;
using Civilization.World;
using UnityEngine;

namespace Civilization.DayNight
{
    public enum NightRaidTargetKind
    {
        None,
        WallSegment,
        Defender,
        Player
    }

    public readonly struct NightRaidWallCandidate
    {
        public NightRaidWallCandidate(
            WallEdgeKey key,
            bool isGate,
            float hp,
            float maxHp,
            Vector3 start,
            Vector3 end,
            Vector3 midpoint)
        {
            Key = key;
            IsGate = isGate;
            Hp = hp;
            MaxHp = maxHp;
            Start = start;
            End = end;
            Midpoint = midpoint;
        }

        public WallEdgeKey Key { get; }
        public bool IsGate { get; }
        public float Hp { get; }
        public float MaxHp { get; }
        public Vector3 Start { get; }
        public Vector3 End { get; }
        public Vector3 Midpoint { get; }
        public bool IsIntact => Hp > 0f;
    }

    public readonly struct NightRaidDefenderCandidate
    {
        public NightRaidDefenderCandidate(DefenderHandle handle, Vector3 position)
        {
            Handle = handle;
            Position = position;
        }

        public DefenderHandle Handle { get; }
        public Vector3 Position { get; }
    }

    public readonly struct NightRaidTargetDecision
    {
        public NightRaidTargetDecision(
            NightRaidTargetKind kind,
            WallEdgeKey wallKey,
            DefenderHandle defenderHandle)
        {
            Kind = kind;
            WallKey = wallKey;
            DefenderHandle = defenderHandle;
        }

        public NightRaidTargetKind Kind { get; }
        public WallEdgeKey WallKey { get; }
        public DefenderHandle DefenderHandle { get; }

        public static NightRaidTargetDecision None =>
            new(NightRaidTargetKind.None, default, default);

        public static NightRaidTargetDecision ForWall(WallEdgeKey key) =>
            new(NightRaidTargetKind.WallSegment, key, default);

        public static NightRaidTargetDecision ForDefender(DefenderHandle handle) =>
            new(NightRaidTargetKind.Defender, default, handle);

        public static NightRaidTargetDecision ForPlayer() =>
            new(NightRaidTargetKind.Player, default, default);
    }

    /// <summary>
    /// Pure deterministic raid target selection with explicit priority and tie-break rules.
    /// </summary>
    public static class NightRaidTargeting
    {
        public static bool TrySelectNearestIntactWall(
            Vector3 from,
            IReadOnlyList<NightRaidWallCandidate> walls,
            out NightRaidWallCandidate best)
        {
            best = default;
            if (walls == null)
            {
                return false;
            }

            bool found = false;
            float bestDistanceSquared = float.PositiveInfinity;
            for (int i = 0; i < walls.Count; i++)
            {
                NightRaidWallCandidate candidate = walls[i];
                if (!candidate.IsIntact)
                {
                    continue;
                }

                Vector3 point = ClosestPointOnSegmentXZ(from, candidate.Start, candidate.End);
                float distanceSquared = FlatDistanceSquared(from, point);
                bool closer = distanceSquared < bestDistanceSquared - 0.000001f;
                bool tieAndEarlier = Mathf.Abs(distanceSquared - bestDistanceSquared) <= 0.000001f &&
                                     CompareWallKeys(candidate.Key, best.Key) < 0;
                if (!found || closer || tieAndEarlier)
                {
                    found = true;
                    bestDistanceSquared = distanceSquared;
                    best = candidate;
                }
            }

            return found;
        }

        public static bool TrySelectNearestDefender(
            Vector3 from,
            IReadOnlyList<NightRaidDefenderCandidate> defenders,
            out NightRaidDefenderCandidate best)
        {
            best = default;
            if (defenders == null)
            {
                return false;
            }

            bool found = false;
            float bestDistanceSquared = float.PositiveInfinity;
            for (int i = 0; i < defenders.Count; i++)
            {
                NightRaidDefenderCandidate candidate = defenders[i];
                float distanceSquared = FlatDistanceSquared(from, candidate.Position);
                bool closer = distanceSquared < bestDistanceSquared - 0.000001f;
                bool tieAndEarlier = Mathf.Abs(distanceSquared - bestDistanceSquared) <= 0.000001f &&
                                     CompareDefenderHandles(candidate.Handle, best.Handle) < 0;
                if (!found || closer || tieAndEarlier)
                {
                    found = true;
                    bestDistanceSquared = distanceSquared;
                    best = candidate;
                }
            }

            return found;
        }

        /// <summary>
        /// Selects the current raid target. Intact walls are attacked first from outside until a breach or
        /// the attacker is inside; then conscious reachable defenders, then a reachable grounded player,
        /// then any remaining intact wall.
        /// </summary>
        public static NightRaidTargetDecision SelectTarget(
            Vector3 attackerPosition,
            bool isInsideTerritory,
            bool hasBreach,
            IReadOnlyList<NightRaidWallCandidate> walls,
            IReadOnlyList<NightRaidDefenderCandidate> reachableDefenders,
            bool playerReachable)
        {
            bool hasIntactWall = TrySelectNearestIntactWall(attackerPosition, walls, out NightRaidWallCandidate wall);
            bool canAttackInterior = isInsideTerritory || hasBreach || !hasIntactWall;
            if (!canAttackInterior && hasIntactWall)
            {
                return NightRaidTargetDecision.ForWall(wall.Key);
            }

            if (TrySelectNearestDefender(attackerPosition, reachableDefenders, out NightRaidDefenderCandidate defender))
            {
                return NightRaidTargetDecision.ForDefender(defender.Handle);
            }

            if (playerReachable)
            {
                return NightRaidTargetDecision.ForPlayer();
            }

            if (hasIntactWall)
            {
                return NightRaidTargetDecision.ForWall(wall.Key);
            }

            return NightRaidTargetDecision.None;
        }

        public static int CompareWallKeys(WallEdgeKey first, WallEdgeKey second)
        {
            int compare = first.Hex.q.CompareTo(second.Hex.q);
            if (compare != 0)
            {
                return compare;
            }

            compare = first.Hex.r.CompareTo(second.Hex.r);
            if (compare != 0)
            {
                return compare;
            }

            return first.EdgeIndex.CompareTo(second.EdgeIndex);
        }

        public static int CompareDefenderHandles(DefenderHandle first, DefenderHandle second)
        {
            int compare = ((int)first.Kind).CompareTo((int)second.Kind);
            if (compare != 0)
            {
                return compare;
            }

            return string.CompareOrdinal(first.Id ?? string.Empty, second.Id ?? string.Empty);
        }

        public static Vector3 ClosestPointOnSegmentXZ(Vector3 point, Vector3 start, Vector3 end)
        {
            float dx = end.x - start.x;
            float dz = end.z - start.z;
            float lengthSquared = dx * dx + dz * dz;
            float t = 0f;
            if (lengthSquared > 0.000001f)
            {
                t = Mathf.Clamp01(((point.x - start.x) * dx + (point.z - start.z) * dz) / lengthSquared);
            }

            return new Vector3(start.x + dx * t, point.y, start.z + dz * t);
        }

        public static float FlatDistance(Vector3 first, Vector3 second)
        {
            float dx = first.x - second.x;
            float dz = first.z - second.z;
            return Mathf.Sqrt(dx * dx + dz * dz);
        }

        public static float FlatDistanceSquared(Vector3 first, Vector3 second)
        {
            float dx = first.x - second.x;
            float dz = first.z - second.z;
            return dx * dx + dz * dz;
        }
    }
}
