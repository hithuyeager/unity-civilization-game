using Civilization.World;
using UnityEngine;

namespace Civilization.Player
{
    /// <summary>
    /// Inspector-supplied tuning for safe Dragon landing and exit searches.
    /// </summary>
    public readonly struct DragonLandingSettings
    {
        public DragonLandingSettings(
            float mapPadding,
            float searchRadius,
            float searchStep,
            int searchDirections,
            float clearanceRadius,
            float clearanceHeight,
            float probeLift,
            float probeDistance,
            float groundProbeMinimumNormal,
            int groundHitBufferSize,
            int overlapBufferSize)
        {
            MapPadding = mapPadding;
            SearchRadius = searchRadius;
            SearchStep = searchStep;
            SearchDirections = searchDirections;
            ClearanceRadius = clearanceRadius;
            ClearanceHeight = clearanceHeight;
            ProbeLift = probeLift;
            ProbeDistance = probeDistance;
            GroundProbeMinimumNormal = groundProbeMinimumNormal;
            GroundHitBufferSize = groundHitBufferSize;
            OverlapBufferSize = overlapBufferSize;
        }

        public float MapPadding { get; }
        public float SearchRadius { get; }
        public float SearchStep { get; }
        public int SearchDirections { get; }
        public float ClearanceRadius { get; }
        public float ClearanceHeight { get; }
        public float ProbeLift { get; }
        public float ProbeDistance { get; }
        public float GroundProbeMinimumNormal { get; }
        public int GroundHitBufferSize { get; }
        public int OverlapBufferSize { get; }
    }

    /// <summary>
    /// Finds the nearest safe, grounded, unobstructed position for Dragon exits and flight landings.
    /// </summary>
    public sealed class DragonLandingResolver
    {
        private const float SurfaceOffset = 0.05f;

        private RaycastHit[] _groundHits;
        private Collider[] _overlapHits;

        /// <summary>
        /// Searches outward from the supplied horizontal position for the nearest safe ground.
        /// </summary>
        public bool TryFindNearestSafeGround(
            Vector3 origin,
            CharacterController controller,
            Transform ignoredRoot,
            HexGridManager gridManager,
            bool hasMapBounds,
            Bounds mapBounds,
            DragonLandingSettings settings,
            out Vector3 safePosition)
        {
            safePosition = default;
            if (float.IsNaN(origin.x) || float.IsNaN(origin.y) || float.IsNaN(origin.z) ||
                float.IsInfinity(origin.x) || float.IsInfinity(origin.y) || float.IsInfinity(origin.z))
            {
                return false;
            }

            EnsureBuffers(settings);

            int directionCount = Mathf.Max(4, settings.SearchDirections);
            float searchRadius = Mathf.Max(0f, settings.SearchRadius);
            float searchStep = Mathf.Max(0.25f, settings.SearchStep);
            int ringCount = Mathf.Max(0, Mathf.CeilToInt(searchRadius / searchStep));

            if (TryEvaluateCandidate(
                    origin.x,
                    origin.z,
                    origin,
                    controller,
                    ignoredRoot,
                    gridManager,
                    hasMapBounds,
                    mapBounds,
                    settings,
                    out safePosition))
            {
                return true;
            }

            float bestDistanceSquared = float.PositiveInfinity;
            Vector3 bestPosition = default;
            bool found = false;

            for (int ring = 1; ring <= ringCount; ring++)
            {
                float radius = Mathf.Min(searchRadius, ring * searchStep);
                for (int i = 0; i < directionCount; i++)
                {
                    float angle = (i / (float)directionCount) * Mathf.PI * 2f;
                    float x = origin.x + Mathf.Cos(angle) * radius;
                    float z = origin.z + Mathf.Sin(angle) * radius;
                    if (!TryEvaluateCandidate(
                            x,
                            z,
                            origin,
                            controller,
                            ignoredRoot,
                            gridManager,
                            hasMapBounds,
                            mapBounds,
                            settings,
                            out Vector3 candidate))
                    {
                        continue;
                    }

                    float dx = candidate.x - origin.x;
                    float dz = candidate.z - origin.z;
                    float distanceSquared = dx * dx + dz * dz;
                    if (distanceSquared < bestDistanceSquared)
                    {
                        bestDistanceSquared = distanceSquared;
                        bestPosition = candidate;
                        found = true;
                    }
                }

                if (found)
                {
                    safePosition = bestPosition;
                    return true;
                }
            }

            return false;
        }

        private void EnsureBuffers(DragonLandingSettings settings)
        {
            int groundBufferSize = Mathf.Clamp(settings.GroundHitBufferSize, 4, 128);
            if (_groundHits == null || _groundHits.Length != groundBufferSize)
            {
                _groundHits = new RaycastHit[groundBufferSize];
            }

            int overlapBufferSize = Mathf.Clamp(settings.OverlapBufferSize, 8, 256);
            if (_overlapHits == null || _overlapHits.Length != overlapBufferSize)
            {
                _overlapHits = new Collider[overlapBufferSize];
            }
        }

        private bool TryEvaluateCandidate(
            float x,
            float z,
            Vector3 origin,
            CharacterController controller,
            Transform ignoredRoot,
            HexGridManager gridManager,
            bool hasMapBounds,
            Bounds mapBounds,
            DragonLandingSettings settings,
            out Vector3 position)
        {
            position = default;

            if (hasMapBounds)
            {
                float padding = Mathf.Max(0f, settings.MapPadding);
                if (x < mapBounds.min.x + padding ||
                    x > mapBounds.max.x - padding ||
                    z < mapBounds.min.z + padding ||
                    z > mapBounds.max.z - padding)
                {
                    return false;
                }
            }

            if (IsWaterAt(new Vector3(x, origin.y, z), gridManager))
            {
                return false;
            }

            float probeLift = Mathf.Max(1f, settings.ProbeLift);
            float probeDistance = Mathf.Max(probeLift + 1f, settings.ProbeDistance);
            float startY = origin.y + probeLift;
            if (hasMapBounds)
            {
                startY = Mathf.Max(startY, mapBounds.max.y + probeLift);
            }

            Vector3 rayStart = new Vector3(x, startY, z);
            int hitCount = Physics.RaycastNonAlloc(
                rayStart,
                Vector3.down,
                _groundHits,
                probeDistance,
                Physics.DefaultRaycastLayers,
                QueryTriggerInteraction.Ignore);

            float minimumNormal = Mathf.Clamp(settings.GroundProbeMinimumNormal, 0f, 1f);
            float farthestDistance = float.NegativeInfinity;
            Collider groundCollider = null;
            Vector3 groundPoint = default;

            for (int i = 0; i < hitCount; i++)
            {
                RaycastHit hit = _groundHits[i];
                Collider collider = hit.collider;
                if (collider == null ||
                    hit.normal.y < minimumNormal ||
                    IsIgnoredCollider(collider, ignoredRoot))
                {
                    continue;
                }

                // Pick the lowest surface along the ray so roofs and resource nodes cannot be selected as ground.
                if (hit.distance > farthestDistance)
                {
                    farthestDistance = hit.distance;
                    groundCollider = collider;
                    groundPoint = hit.point;
                }
            }

            if (groundCollider == null)
            {
                return false;
            }

            if (hasMapBounds)
            {
                float padding = Mathf.Max(0f, settings.MapPadding);
                if (groundPoint.x < mapBounds.min.x + padding ||
                    groundPoint.x > mapBounds.max.x - padding ||
                    groundPoint.z < mapBounds.min.z + padding ||
                    groundPoint.z > mapBounds.max.z - padding)
                {
                    return false;
                }
            }

            if (IsWaterAt(groundPoint, gridManager))
            {
                return false;
            }

            float transformY;
            if (controller != null)
            {
                transformY = groundPoint.y +
                             controller.height * 0.5f -
                             controller.center.y +
                             controller.skinWidth;
            }
            else
            {
                transformY = groundPoint.y + Mathf.Max(0.1f, settings.ClearanceHeight * 0.5f);
            }

            position = new Vector3(groundPoint.x, transformY, groundPoint.z);

            float clearanceRadius = Mathf.Max(0.05f, settings.ClearanceRadius);
            float clearanceHeight = Mathf.Max(clearanceRadius * 2f, settings.ClearanceHeight);
            float capsuleRadius = Mathf.Min(clearanceRadius, clearanceHeight * 0.5f);
            float halfSegment = Mathf.Max(0f, clearanceHeight * 0.5f - capsuleRadius);
            Vector3 capsuleCenter = new Vector3(
                groundPoint.x,
                groundPoint.y + clearanceHeight * 0.5f + SurfaceOffset,
                groundPoint.z);

            int overlapCount = Physics.OverlapCapsuleNonAlloc(
                capsuleCenter - Vector3.up * halfSegment,
                capsuleCenter + Vector3.up * halfSegment,
                capsuleRadius,
                _overlapHits,
                Physics.DefaultRaycastLayers,
                QueryTriggerInteraction.Ignore);

            for (int i = 0; i < overlapCount; i++)
            {
                Collider overlap = _overlapHits[i];
                if (overlap == null ||
                    overlap == groundCollider ||
                    IsIgnoredCollider(overlap, ignoredRoot))
                {
                    continue;
                }

                return false;
            }

            return true;
        }

        private static bool IsWaterAt(Vector3 position, HexGridManager gridManager)
        {
            if (gridManager == null)
            {
                return false;
            }

            HexCoord coord = gridManager.WorldToHex(position);
            return gridManager.Tiles.TryGetValue(coord, out HexTileData tile) &&
                   tile.Biome == BiomeType.RiverLake;
        }

        private static bool IsIgnoredCollider(Collider collider, Transform ignoredRoot)
        {
            if (collider == null)
            {
                return true;
            }

            if (ignoredRoot == null)
            {
                return false;
            }

            Transform colliderTransform = collider.transform;
            return colliderTransform == ignoredRoot ||
                   colliderTransform.IsChildOf(ignoredRoot) ||
                   ignoredRoot.IsChildOf(colliderTransform);
        }
    }
}
