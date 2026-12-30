using UnityEngine;

namespace Civilization.World
{
    /// <summary>
    /// Pure XZ-plane geometry calculations shared by territory, wall, and gate rules.
    /// </summary>
    public static class TerritoryGeometry
    {
        private const float Epsilon = 0.000001f;

        public static bool IsFinite(float value)
        {
            return !float.IsNaN(value) && !float.IsInfinity(value);
        }

        public static bool IsFinite(Vector3 value)
        {
            return IsFinite(value.x) && IsFinite(value.y) && IsFinite(value.z);
        }

        public static Vector3 ClosestPointOnSegmentXZ(Vector3 point, Vector3 start, Vector3 end)
        {
            float dx = end.x - start.x;
            float dz = end.z - start.z;
            float lengthSquared = dx * dx + dz * dz;
            float t = 0f;
            if (lengthSquared > Epsilon)
            {
                t = Mathf.Clamp01(((point.x - start.x) * dx + (point.z - start.z) * dz) / lengthSquared);
            }

            return new Vector3(start.x + dx * t, point.y, start.z + dz * t);
        }

        public static float FlatDistanceXZ(Vector3 first, Vector3 second)
        {
            float dx = first.x - second.x;
            float dz = first.z - second.z;
            return Mathf.Sqrt(dx * dx + dz * dz);
        }

        public static float FlatDistanceSquaredXZ(Vector3 first, Vector3 second)
        {
            float dx = first.x - second.x;
            float dz = first.z - second.z;
            return dx * dx + dz * dz;
        }

        public static bool SegmentsIntersectXZ(
            Vector3 firstStart,
            Vector3 firstEnd,
            Vector3 secondStart,
            Vector3 secondEnd)
        {
            float firstStartX = firstStart.x;
            float firstStartZ = firstStart.z;
            float firstDx = firstEnd.x - firstStartX;
            float firstDz = firstEnd.z - firstStartZ;
            float secondStartX = secondStart.x;
            float secondStartZ = secondStart.z;
            float secondDx = secondEnd.x - secondStartX;
            float secondDz = secondEnd.z - secondStartZ;

            float denominator = firstDx * secondDz - firstDz * secondDx;
            if (Mathf.Abs(denominator) > Epsilon)
            {
                float offsetX = secondStartX - firstStartX;
                float offsetZ = secondStartZ - firstStartZ;
                float firstT = (offsetX * secondDz - offsetZ * secondDx) / denominator;
                float secondT = (offsetX * firstDz - offsetZ * firstDx) / denominator;
                return firstT >= -Epsilon &&
                       firstT <= 1f + Epsilon &&
                       secondT >= -Epsilon &&
                       secondT <= 1f + Epsilon;
            }

            float cross = (secondStartX - firstStartX) * firstDz - (secondStartZ - firstStartZ) * firstDx;
            if (Mathf.Abs(cross) > Epsilon)
            {
                return false;
            }

            float firstLengthSquared = firstDx * firstDx + firstDz * firstDz;
            if (firstLengthSquared <= Epsilon)
            {
                return false;
            }

            float t0 = ((secondStartX - firstStartX) * firstDx + (secondStartZ - firstStartZ) * firstDz) / firstLengthSquared;
            float t1 = ((secondEnd.x - firstStartX) * firstDx + (secondEnd.z - firstStartZ) * firstDz) / firstLengthSquared;
            float minT = Mathf.Min(t0, t1);
            float maxT = Mathf.Max(t0, t1);
            return maxT >= -Epsilon && minT <= 1f + Epsilon;
        }

        /// <summary>
        /// Computes the world-space edge geometry for one flat-top hex edge.
        /// </summary>
        public static void GetHexEdgeGeometry(
            Vector3 center,
            float radius,
            int edgeIndex,
            out Vector3 start,
            out Vector3 end,
            out Vector3 midpoint,
            out Vector3 outward)
        {
            float startAngle = edgeIndex * 60f * Mathf.Deg2Rad;
            float endAngle = (edgeIndex + 1) * 60f * Mathf.Deg2Rad;
            start = center + new Vector3(
                Mathf.Cos(startAngle) * radius,
                0f,
                Mathf.Sin(startAngle) * radius);
            end = center + new Vector3(
                Mathf.Cos(endAngle) * radius,
                0f,
                Mathf.Sin(endAngle) * radius);
            midpoint = (start + end) * 0.5f;
            outward = midpoint - center;
            outward.y = 0f;
            if (outward.sqrMagnitude < 0.0001f)
            {
                outward = Vector3.forward;
            }
            else
            {
                outward.Normalize();
            }
        }

        /// <summary>
        /// Computes the gate opening frame from a segment's edge geometry.
        /// </summary>
        public static bool TryCalculateGateFrame(
            Vector3 start,
            Vector3 end,
            Vector3 midpoint,
            Vector3 outward,
            float gateWidth,
            out Vector3 frameMidpoint,
            out Vector3 alongWall,
            out Vector3 frameOutward,
            out float clearWidth)
        {
            Vector3 direction = end - start;
            direction.y = 0f;
            frameMidpoint = midpoint;
            alongWall = direction.sqrMagnitude > Epsilon
                ? direction.normalized
                : Vector3.right;
            frameOutward = outward;
            frameOutward.y = 0f;
            frameOutward = frameOutward.sqrMagnitude > Epsilon
                ? frameOutward.normalized
                : Vector3.forward;
            clearWidth = Mathf.Min(gateWidth, direction.magnitude * 0.5f);
            return true;
        }

        /// <summary>
        /// Deterministic wall-key ordering used for nearest-segment tie breaks.
        /// </summary>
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
    }
}
