using System.Collections.Generic;
using UnityEngine;

namespace Civilization.World
{
    /// <summary>
    /// Pure perimeter defense calculations: HP restoration, damage, repair selection, and breach queries.
    /// </summary>
    public static class PerimeterDefenseRules
    {
        private const float DamagedEpsilon = 0.0001f;
        private const float DistanceEpsilon = 0.000001f;

        public static float GetMaxHp(bool isGate, float wallMaxHp, float gateMaxHp)
        {
            return isGate ? gateMaxHp : wallMaxHp;
        }

        public static int CountIntact(IReadOnlyList<PerimeterSegmentState> segments)
        {
            if (segments == null)
            {
                return 0;
            }

            int count = 0;
            for (int i = 0; i < segments.Count; i++)
            {
                if (segments[i].Hp > 0f)
                {
                    count++;
                }
            }

            return count;
        }

        public static bool HasBreach(int totalSegments, int intactSegments)
        {
            return totalSegments > 0 && intactSegments < totalSegments;
        }

        public static bool IsDamaged(float hp, float maxHp)
        {
            return hp < maxHp - DamagedEpsilon;
        }

        public static bool IsValidDamageAmount(float amount)
        {
            return amount > 0f && TerritoryGeometry.IsFinite(amount);
        }

        public static float CalculateHpAfterDamage(float currentHp, float amount)
        {
            return Mathf.Max(0f, currentHp - amount);
        }

        public static bool IsValidSavedDamageEntry(int edgeIndex, float hp)
        {
            return edgeIndex >= 0 &&
                   edgeIndex < 6 &&
                   TerritoryGeometry.IsFinite(hp);
        }

        /// <summary>
        /// Restores a saved segment HP, rescaling by health fraction when a wall became a gate or vice versa.
        /// </summary>
        public static float GetRestoredHp(
            float savedHp,
            bool savedWasGate,
            bool isGate,
            float wallMaxHp,
            float gateMaxHp,
            float maxHp)
        {
            float hp = Mathf.Max(0f, savedHp);
            if (hp <= 0f)
            {
                return 0f;
            }

            if (savedWasGate != isGate)
            {
                float oldMaxHp = savedWasGate ? gateMaxHp : wallMaxHp;
                return Mathf.Clamp01(hp / oldMaxHp) * maxHp;
            }

            return Mathf.Clamp(hp, 0f, maxHp);
        }

        /// <summary>
        /// Finds the destroyed segment nearest to the supplied position with deterministic key tie breaks.
        /// </summary>
        public static bool TrySelectNearestBreach(
            Vector3 from,
            IReadOnlyList<PerimeterSegmentState> segments,
            out WallEdgeKey key,
            out Vector3 midpoint,
            out Vector3 outward)
        {
            key = default;
            midpoint = default;
            outward = default;
            if (segments == null || !TerritoryGeometry.IsFinite(from))
            {
                return false;
            }

            bool found = false;
            float bestDistanceSquared = float.PositiveInfinity;
            for (int i = 0; i < segments.Count; i++)
            {
                PerimeterSegmentState segment = segments[i];
                if (segment.Hp > 0f)
                {
                    continue;
                }

                Vector3 point = TerritoryGeometry.ClosestPointOnSegmentXZ(from, segment.Start, segment.End);
                float distanceSquared = TerritoryGeometry.FlatDistanceSquaredXZ(from, point);
                bool closer = distanceSquared < bestDistanceSquared - DistanceEpsilon;
                bool tieAndEarlier = Mathf.Abs(distanceSquared - bestDistanceSquared) <= DistanceEpsilon &&
                                     TerritoryGeometry.CompareWallKeys(segment.Key, key) < 0;
                if (!found || closer || tieAndEarlier)
                {
                    found = true;
                    bestDistanceSquared = distanceSquared;
                    key = segment.Key;
                    midpoint = segment.Midpoint;
                    outward = segment.Outward;
                }
            }

            return found;
        }

        /// <summary>
        /// Returns the nearest damaged or destroyed segment within the supplied range.
        /// Later segments win exact distance ties, matching the existing query contract.
        /// </summary>
        public static bool TrySelectNearestDamaged(
            Vector3 from,
            float maxDistance,
            IReadOnlyList<PerimeterSegmentState> segments,
            float wallMaxHp,
            float gateMaxHp,
            out WallSegmentStatus status)
        {
            bool found = false;
            float bestDistance = maxDistance;
            status = default;
            if (segments == null)
            {
                return false;
            }

            for (int i = 0; i < segments.Count; i++)
            {
                PerimeterSegmentState segment = segments[i];
                float maxHp = GetMaxHp(segment.IsGate, wallMaxHp, gateMaxHp);
                if (!IsDamaged(segment.Hp, maxHp))
                {
                    continue;
                }

                Vector3 point = TerritoryGeometry.ClosestPointOnSegmentXZ(from, segment.Start, segment.End);
                float candidateDistance = TerritoryGeometry.FlatDistanceXZ(from, point);
                if (candidateDistance <= bestDistance)
                {
                    bestDistance = candidateDistance;
                    status = new WallSegmentStatus
                    {
                        Found = true,
                        IsGate = segment.IsGate,
                        Hp = segment.Hp,
                        MaxHp = maxHp,
                        Distance = candidateDistance,
                        Midpoint = segment.Midpoint
                    };
                    found = true;
                }
            }

            return found;
        }

        /// <summary>
        /// Finds the nearest damaged or destroyed segment within repair range.
        /// Later segments win exact distance ties, matching the existing repair contract.
        /// </summary>
        public static bool TrySelectNearestRepair(
            Vector3 position,
            float repairRange,
            IReadOnlyList<PerimeterSegmentState> segments,
            float wallMaxHp,
            float gateMaxHp,
            out PerimeterSegmentState best)
        {
            best = null;
            if (segments == null)
            {
                return false;
            }

            float bestDistance = repairRange;
            for (int i = 0; i < segments.Count; i++)
            {
                PerimeterSegmentState segment = segments[i];
                float maxHp = GetMaxHp(segment.IsGate, wallMaxHp, gateMaxHp);
                if (!IsDamaged(segment.Hp, maxHp))
                {
                    continue;
                }

                Vector3 point = TerritoryGeometry.ClosestPointOnSegmentXZ(position, segment.Start, segment.End);
                float candidateDistance = TerritoryGeometry.FlatDistanceXZ(position, point);
                if (candidateDistance <= bestDistance)
                {
                    bestDistance = candidateDistance;
                    best = segment;
                }
            }

            return best != null;
        }

        /// <summary>
        /// Returns whether an intact perimeter segment blocks the XZ route between two points.
        /// </summary>
        public static bool IsRouteBlocked(
            Vector3 from,
            Vector3 to,
            IReadOnlyList<PerimeterSegmentState> segments)
        {
            if (!TerritoryGeometry.IsFinite(from) ||
                !TerritoryGeometry.IsFinite(to) ||
                segments == null)
            {
                return false;
            }

            for (int i = 0; i < segments.Count; i++)
            {
                PerimeterSegmentState segment = segments[i];
                if (segment.Hp <= 0f)
                {
                    continue;
                }

                if (TerritoryGeometry.SegmentsIntersectXZ(from, to, segment.Start, segment.End))
                {
                    return true;
                }
            }

            return false;
        }
    }
}
