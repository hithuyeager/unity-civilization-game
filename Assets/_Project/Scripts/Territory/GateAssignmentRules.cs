using UnityEngine;

namespace Civilization.World
{
    /// <summary>
    /// Pure gate station, boss trigger, and boss display layout calculations.
    /// </summary>
    public static class GateAssignmentRules
    {
        public const int MaxGuardCount = 2;
        public const int BossScaleStepCount = 14;
        public const int BossScaleFinalStepIndex = BossScaleStepCount - 1;
        public const float BossScaleStepFactor = 0.82f;
        private const float MinimumConfiguredBossScale = 0.02f;
        private static readonly float[] ExtraOffsets = { 0f, 0.75f, 1.5f, 2.5f, 4f };

        public static int ExtraOffsetCount => ExtraOffsets.Length;

        public static float GetExtraOffset(int index)
        {
            return ExtraOffsets[index];
        }

        public static bool IsNearGate(Vector3 position, GateFrame frame, float interactionRange)
        {
            return TerritoryGeometry.FlatDistanceSquaredXZ(position, frame.Midpoint) <=
                   interactionRange * interactionRange;
        }

        /// <summary>
        /// Computes one guard's station on the outside of the gate opening.
        /// Slot 0 stands on the negative wall side and slot 1 on the positive side.
        /// </summary>
        public static bool TryCalculateGuardStation(
            GateFrame frame,
            int slotIndex,
            float npcScale,
            float guardClearance,
            out Vector3 position,
            out Quaternion rotation)
        {
            position = default;
            rotation = default;
            if (slotIndex < 0 || slotIndex >= MaxGuardCount)
            {
                return false;
            }

            float halfOpening = frame.ClearWidth * 0.5f;
            float guardRadius = npcScale * 0.5f;
            float lateralDistance = halfOpening + guardClearance + guardRadius;
            float outsideDistance = guardRadius + guardClearance;
            float side = slotIndex == 0 ? -1f : 1f;
            position = frame.Midpoint +
                       frame.Along * (side * lateralDistance) +
                       frame.Outward * outsideDistance;
            position.y = frame.Midpoint.y + npcScale;
            rotation = Quaternion.LookRotation(frame.Outward, Vector3.up);
            return true;
        }

        /// <summary>
        /// Computes the outside wall-check origin used by autonomous boss target validation.
        /// </summary>
        public static Vector3 CalculateBossTriggerWallCheckStart(
            Vector3 midpoint,
            Vector3 outward,
            float npcScale,
            float guardClearance)
        {
            float outsideDistance = npcScale * 0.5f + guardClearance;
            Vector3 wallCheckStart = midpoint + outward * outsideDistance;
            wallCheckStart.y = midpoint.y;
            return wallCheckStart;
        }

        /// <summary>
        /// Computes the largest scale up to one that fits the boss inside its configured size limits.
        /// </summary>
        public static bool TryCalculateBossDesiredScale(
            Bounds baseBounds,
            float bossMaxHeight,
            float bossMaxWidth,
            float bossMaxDepth,
            out float desiredScale)
        {
            if (baseBounds.size.x <= 0.001f ||
                baseBounds.size.y <= 0.001f ||
                baseBounds.size.z <= 0.001f)
            {
                desiredScale = 0f;
                return false;
            }

            desiredScale = Mathf.Min(
                1f,
                Mathf.Min(
                    bossMaxHeight / baseBounds.size.y,
                    bossMaxWidth / baseBounds.size.x,
                    bossMaxDepth / baseBounds.size.z));
            return desiredScale > 0.0001f && TerritoryGeometry.IsFinite(desiredScale);
        }

        public static float CalculateMinimumBossScale(float desiredScale, float configuredMinimumScale)
        {
            return Mathf.Min(desiredScale, Mathf.Max(MinimumConfiguredBossScale, configuredMinimumScale));
        }

        /// <summary>
        /// Returns the shrinking scale for one layout attempt; the final step uses the minimum scale.
        /// </summary>
        public static float CalculateBossScaleStep(
            float desiredScale,
            float minimumScale,
            int stepIndex)
        {
            if (stepIndex == BossScaleFinalStepIndex)
            {
                return minimumScale;
            }

            return Mathf.Max(
                minimumScale,
                desiredScale * Mathf.Pow(BossScaleStepFactor, stepIndex));
        }

        /// <summary>
        /// Computes the candidate local position for one side/offset search grid cell.
        /// </summary>
        public static bool TryCalculateBossPlacementPosition(
            GateFrame frame,
            Bounds originBounds,
            float corridorHalfWidth,
            float bossClearance,
            int depthStep,
            int lateralStep,
            int sideIndex,
            out Vector3 position)
        {
            position = default;
            if (depthStep < 0 || depthStep >= ExtraOffsets.Length ||
                lateralStep < 0 || lateralStep >= ExtraOffsets.Length ||
                sideIndex < 0 || sideIndex > 1)
            {
                return false;
            }

            Vector3 extents = originBounds.extents;
            float halfAlong = Mathf.Abs(frame.Along.x) * extents.x +
                              Mathf.Abs(frame.Along.z) * extents.z;
            float halfDepth = Mathf.Abs(frame.Outward.x) * extents.x +
                              Mathf.Abs(frame.Outward.z) * extents.z;
            float inwardDistance = halfDepth + bossClearance + ExtraOffsets[depthStep];
            float lateralDistance = corridorHalfWidth + halfAlong +
                                    bossClearance + ExtraOffsets[lateralStep];
            float side = sideIndex == 0 ? 1f : -1f;
            Vector3 targetCenter = frame.Midpoint +
                                   frame.Along * (side * lateralDistance) -
                                   frame.Outward * inwardDistance;
            targetCenter.y = frame.Midpoint.y;
            position = targetCenter - new Vector3(
                originBounds.center.x,
                0f,
                originBounds.center.z);
            return true;
        }

        /// <summary>
        /// Shifts a candidate position vertically so the boss bounds rest on the gate's ground height.
        /// </summary>
        public static Vector3 AlignBossToGateGround(Vector3 position, float gateMidpointY, float candidateMinY)
        {
            position.y += gateMidpointY - candidateMinY;
            return position;
        }

        /// <summary>
        /// Returns whether the boss bounds stay completely outside the clear gate corridor.
        /// </summary>
        public static bool KeepsPassageClear(Bounds bounds, GateFrame frame, float corridorHalfWidth)
        {
            float lateralCenter = Vector3.Dot(bounds.center - frame.Midpoint, frame.Along);
            float halfAlong = Mathf.Abs(frame.Along.x) * bounds.extents.x +
                              Mathf.Abs(frame.Along.z) * bounds.extents.z;
            return Mathf.Abs(lateralCenter) - halfAlong >= corridorHalfWidth - 0.001f;
        }

        /// <summary>
        /// Encapsulates the eight transformed corners of a local bounds volume.
        /// </summary>
        public static bool TryTransformBounds(Matrix4x4 transform, Bounds localBounds, out Bounds worldBounds)
        {
            Vector3 localMin = localBounds.min;
            Vector3 localMax = localBounds.max;
            bool hasBounds = false;
            worldBounds = default;
            for (int cornerIndex = 0; cornerIndex < 8; cornerIndex++)
            {
                Vector3 corner = new Vector3(
                    (cornerIndex & 1) == 0 ? localMin.x : localMax.x,
                    (cornerIndex & 2) == 0 ? localMin.y : localMax.y,
                    (cornerIndex & 4) == 0 ? localMin.z : localMax.z);
                Vector3 transformedCorner = transform.MultiplyPoint3x4(corner);
                if (!hasBounds)
                {
                    worldBounds = new Bounds(transformedCorner, Vector3.zero);
                    hasBounds = true;
                }
                else
                {
                    worldBounds.Encapsulate(transformedCorner);
                }
            }

            return hasBounds;
        }

        public static bool IsBuildingName(string objectName)
        {
            return objectName == "Home" ||
                   objectName == "NPC House" ||
                   objectName == "Stable" ||
                   objectName == "Stable Barn";
        }

        /// <summary>
        /// Returns whether the remembered gate frame differs from the current one.
        /// </summary>
        public static bool HasFrameChanged(bool hasRememberedFrame, GateFrame remembered, GateFrame current)
        {
            return !hasRememberedFrame ||
                   remembered.Midpoint != current.Midpoint ||
                   remembered.Along != current.Along ||
                   remembered.Outward != current.Outward ||
                   !Mathf.Approximately(remembered.ClearWidth, current.ClearWidth);
        }
    }
}
