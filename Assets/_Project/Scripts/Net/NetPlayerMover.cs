using Civilization.Player;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Civilization.Net
{
    /// <summary>
    /// Owner sends WASD input and camera yaw to the server; the server moves the player.
    /// </summary>
    [RequireComponent(typeof(CharacterController))]
    public class NetPlayerMover : NetworkBehaviour
    {
        private const float MoveSpeed = 7f;
        private const float Gravity = -20f;
        private const float RotationSpeed = 720f;

        private CharacterController _controller;
        private SimpleFollowCamera _camera;
        private Vector2 _moveInput;
        private float _cameraYaw;
        private float _verticalVelocity;

        private void Awake()
        {
            _controller = GetComponent<CharacterController>();
        }

        public override void OnNetworkSpawn()
        {
            if (!IsOwner)
            {
                return;
            }

            _camera = FindAnyObjectByType<SimpleFollowCamera>();
            if (_camera != null)
            {
                _camera.SetTarget(transform);
            }
        }

        private void Update()
        {
            if (IsOwner)
            {
                SendOwnerInput();
            }

            if (IsServer)
            {
                MoveOnServer();
            }
        }

        private void SendOwnerInput()
        {
            Keyboard keyboard = Keyboard.current;
            if (keyboard == null)
            {
                return;
            }

            float x = (keyboard.dKey.isPressed ? 1f : 0f) - (keyboard.aKey.isPressed ? 1f : 0f);
            float y = (keyboard.wKey.isPressed ? 1f : 0f) - (keyboard.sKey.isPressed ? 1f : 0f);
            float yaw = _camera != null ? _camera.transform.eulerAngles.y : 0f;

            SubmitInputRpc(new Vector2(x, y), yaw);
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Owner)]
        private void SubmitInputRpc(Vector2 input, float cameraYaw)
        {
            _moveInput = Vector2.ClampMagnitude(input, 1f);
            _cameraYaw = cameraYaw;
        }

        private void MoveOnServer()
        {
            Quaternion yawRotation = Quaternion.Euler(0f, _cameraYaw, 0f);
            Vector3 moveDirection = yawRotation * new Vector3(_moveInput.x, 0f, _moveInput.y);
            if (moveDirection.sqrMagnitude > 1f)
            {
                moveDirection.Normalize();
            }

            if (_controller.isGrounded && _verticalVelocity < 0f)
            {
                _verticalVelocity = -2f;
            }

            _verticalVelocity += Gravity * Time.deltaTime;

            Vector3 velocity = moveDirection * MoveSpeed + Vector3.up * _verticalVelocity;
            _controller.Move(velocity * Time.deltaTime);

            if (moveDirection.sqrMagnitude > 0.0001f)
            {
                Quaternion targetRotation = Quaternion.LookRotation(moveDirection, Vector3.up);
                transform.rotation = Quaternion.RotateTowards(
                    transform.rotation,
                    targetRotation,
                    RotationSpeed * Time.deltaTime);
            }
        }
    }
}
