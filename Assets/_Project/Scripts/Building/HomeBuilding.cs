using UnityEngine;

namespace Civilization.Building
{
    /// <summary>
    /// Marks a placed Home building.
    /// </summary>
    public sealed class HomeBuilding : MonoBehaviour
    {
        [SerializeField, Min(0f)] private float respawnClearance = 1f;

        /// <summary>
        /// Finds a grounded, unobstructed position outside this Home for the player.
        /// </summary>
        public bool TryGetRespawnPosition(CharacterController controller, out Vector3 position)
        {
            if (controller == null)
            {
                throw new System.ArgumentNullException(nameof(controller));
            }

            position = default;
            Collider homeCollider = GetComponent<Collider>();
            if (homeCollider == null)
            {
                return false;
            }

            Bounds homeBounds = homeCollider.bounds;
            Vector3 forward = transform.forward;
            forward.y = 0f;
            forward = forward.sqrMagnitude > 0.001f ? forward.normalized : Vector3.forward;

            for (int directionIndex = 0; directionIndex < 8; directionIndex++)
            {
                Vector3 direction = Quaternion.AngleAxis(directionIndex * 45f, Vector3.up) * forward;
                float projectedBounds = homeBounds.extents.x * Mathf.Abs(direction.x) +
                                        homeBounds.extents.z * Mathf.Abs(direction.z);
                float offset = projectedBounds + respawnClearance + controller.radius;

                for (int distanceStep = 0; distanceStep < 4; distanceStep++)
                {
                    Vector3 groundProbe = transform.position +
                                          direction * (offset + distanceStep * controller.radius * 2f);
                    if (!TryGetGroundPoint(groundProbe, homeBounds.min.y, homeCollider, controller,
                            out Vector3 groundPoint, out Collider groundCollider))
                    {
                        continue;
                    }

                    Vector3 candidate = new Vector3(
                        groundProbe.x,
                        groundPoint.y + controller.height * 0.5f - controller.center.y + controller.skinWidth,
                        groundProbe.z);
                    if (HasClearance(candidate, controller, homeCollider, groundCollider))
                    {
                        position = candidate;
                        return true;
                    }
                }
            }

            return false;
        }

        private static bool TryGetGroundPoint(
            Vector3 groundProbe,
            float homeGroundHeight,
            Collider homeCollider,
            CharacterController controller,
            out Vector3 groundPoint,
            out Collider groundCollider)
        {
            groundPoint = default;
            groundCollider = null;
            RaycastHit[] hits = Physics.RaycastAll(
                groundProbe + Vector3.up * 50f,
                Vector3.down,
                100f,
                Physics.DefaultRaycastLayers,
                QueryTriggerInteraction.Ignore);

            float closestDistance = float.PositiveInfinity;
            for (int i = 0; i < hits.Length; i++)
            {
                RaycastHit hit = hits[i];
                if (hit.collider == homeCollider || hit.collider == controller ||
                    hit.normal.y < 0.5f || hit.point.y > homeGroundHeight + 0.75f ||
                    hit.distance >= closestDistance)
                {
                    continue;
                }

                closestDistance = hit.distance;
                groundPoint = hit.point;
                groundCollider = hit.collider;
            }

            return groundCollider != null;
        }

        private static bool HasClearance(
            Vector3 position,
            CharacterController controller,
            Collider homeCollider,
            Collider groundCollider)
        {
            float radius = Mathf.Max(0.01f, controller.radius - controller.skinWidth);
            float halfSegment = Mathf.Max(0f, controller.height * 0.5f - radius);
            Vector3 capsuleCenter = position + controller.center;
            Collider[] overlaps = Physics.OverlapCapsule(
                capsuleCenter - Vector3.up * halfSegment,
                capsuleCenter + Vector3.up * halfSegment,
                radius,
                Physics.DefaultRaycastLayers,
                QueryTriggerInteraction.Ignore);

            for (int i = 0; i < overlaps.Length; i++)
            {
                Collider overlap = overlaps[i];
                if (overlap == homeCollider || overlap == groundCollider ||
                    overlap.transform == controller.transform ||
                    overlap.transform.IsChildOf(controller.transform))
                {
                    continue;
                }

                return false;
            }

            return true;
        }
    }
}
