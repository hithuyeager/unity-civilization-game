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

        private float _yaw;
        private Vector3 _currentVelocity;
        private bool _pointerInputBlocked;

        /// <summary>
        /// Prevents mouse look while a clickable UI panel owns the pointer.
        /// </summary>
        public void SetPointerInputBlocked(bool blocked)
        {
            _pointerInputBlocked = blocked;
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
            Vector3 desiredPos = target.position + rot * offset;
            transform.position = Vector3.SmoothDamp(transform.position, desiredPos, ref _currentVelocity, smoothTime);
            transform.LookAt(target.position + Vector3.up * 1.4f);
        }
    }
}
