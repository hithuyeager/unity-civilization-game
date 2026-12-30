using UnityEngine;
using UnityEngine.InputSystem;

namespace Civilization.Player
{
    /// <summary>
    /// Simple orbit/follow camera for testing Step 1 without extra rig dependencies.
    /// </summary>
    public class SimpleFollowCamera : MonoBehaviour
    {
        [SerializeField] private Transform target;
        [SerializeField] private Vector3 offset = new Vector3(0f, 5f, -9f);
        [SerializeField] private float yawSpeed = 120f;
        [SerializeField] private float smoothTime = 0.12f;
        [SerializeField] private float lookAtHeight = 1.4f;

        [Header("Collision")]
        [SerializeField] private LayerMask collisionMask = ~0;
        [SerializeField, Min(0f)] private float collisionRadius = 0.3f;
        [SerializeField, Min(0f)] private float collisionPadding = 0.2f;
        [SerializeField, Min(0f)] private float minimumDistance = 1.2f;
        [SerializeField, Min(4)] private int collisionBufferSize = 32;

        private float _yaw;
        private Vector3 _currentVelocity;
        private bool _pointerInputBlocked;
        private RaycastHit[] _collisionHits;

        public Transform Target => target;
        public float SmoothTime => smoothTime;
        public float MinimumDistance => minimumDistance;

        public void SetTarget(Transform t)
        {
            target = t;
            SnapToTarget();
        }

        /// <summary>
        /// Prevents mouse look while a clickable UI panel owns the pointer.
        /// </summary>
        public void SetPointerInputBlocked(bool blocked)
        {
            _pointerInputBlocked = blocked;
        }

        /// <summary>
        /// Immediately places the camera at its collision-resolved follow position without resetting target or smoothing configuration.
        /// </summary>
        public void SnapToTarget()
        {
            if (target == null)
            {
                return;
            }

            Quaternion rotation = Quaternion.Euler(0f, _yaw, 0f);
            Vector3 pivot = target.position + Vector3.up * lookAtHeight;
            Vector3 desiredPosition = target.position + rotation * offset;
            transform.position = ResolveCollision(pivot, desiredPosition);
            _currentVelocity = Vector3.zero;
            transform.LookAt(pivot);
        }

        private void LateUpdate()
        {
            if (target == null)
            {
                return;
            }

            Mouse mouse = Mouse.current;
            if (!_pointerInputBlocked && mouse != null && mouse.rightButton.isPressed)
            {
                _yaw += mouse.delta.ReadValue().x * yawSpeed * Time.deltaTime;
            }

            Quaternion rot = Quaternion.Euler(0f, _yaw, 0f);
            Vector3 pivot = target.position + Vector3.up * lookAtHeight;
            Vector3 desiredPos = target.position + rot * offset;
            Vector3 resolvedDesired = ResolveCollision(pivot, desiredPos);
            transform.position = Vector3.SmoothDamp(
                transform.position,
                resolvedDesired,
                ref _currentVelocity,
                Mathf.Max(0f, smoothTime));
            transform.position = ResolveCollision(pivot, transform.position);
            transform.LookAt(pivot);
        }

        private Vector3 ResolveCollision(Vector3 pivot, Vector3 desiredPosition)
        {
            Vector3 toDesired = desiredPosition - pivot;
            float distance = toDesired.magnitude;
            if (distance <= 0.0001f)
            {
                return desiredPosition;
            }

            Vector3 direction = toDesired / distance;
            float radius = Mathf.Max(0f, collisionRadius);
            if (radius <= 0f)
            {
                return desiredPosition;
            }

            EnsureCollisionBuffer();
            int hitCount = Physics.SphereCastNonAlloc(
                pivot,
                radius,
                direction,
                _collisionHits,
                distance,
                collisionMask,
                QueryTriggerInteraction.Ignore);

            float nearestDistance = distance;
            for (int i = 0; i < hitCount; i++)
            {
                RaycastHit hit = _collisionHits[i];
                Collider hitCollider = hit.collider;
                if (hitCollider == null || IsTargetCollider(hitCollider))
                {
                    continue;
                }

                float hitDistance = Mathf.Max(0f, hit.distance);
                float allowedDistance;
                if (hitDistance <= minimumDistance)
                {
                    allowedDistance = hitDistance;
                }
                else
                {
                    allowedDistance = Mathf.Max(minimumDistance, hitDistance - collisionPadding);
                }

                if (allowedDistance < nearestDistance)
                {
                    nearestDistance = allowedDistance;
                }
            }

            return pivot + direction * Mathf.Clamp(nearestDistance, 0f, distance);
        }

        private bool IsTargetCollider(Collider collider)
        {
            if (target == null || collider == null)
            {
                return false;
            }

            Transform colliderTransform = collider.transform;
            return colliderTransform == target ||
                   colliderTransform.IsChildOf(target) ||
                   target.IsChildOf(colliderTransform);
        }

        private void EnsureCollisionBuffer()
        {
            int bufferSize = Mathf.Max(4, collisionBufferSize);
            if (_collisionHits == null || _collisionHits.Length != bufferSize)
            {
                _collisionHits = new RaycastHit[bufferSize];
            }
        }
    }
}
