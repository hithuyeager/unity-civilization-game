using System.Collections.Generic;
using Civilization.Building;
using Civilization.Core;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Civilization.Player
{
    /// <summary>
    /// Basic third-person movement and camera-relative steering on land.
    /// </summary>
    [RequireComponent(typeof(CharacterController))]
    public class ThirdPersonLandMover : MonoBehaviour
    {
        [SerializeField] private float moveSpeed = 7f;
        [SerializeField] private float sprintMultiplier = 1.45f;
        [SerializeField] private float turnSpeed = 12f;
        [SerializeField] private float gravity = -20f;
        [SerializeField] private float jumpHeight = 1.6f;
        [SerializeField, Min(0f)] private float sprintEnergyDrainPerSecond = 10f;
        [SerializeField, Min(0f)] private float jumpEnergyCost = 10f;
        [SerializeField] private Transform cameraPivot;

        [SerializeField] private GameState state = new();

        private CharacterController _controller;
        private PlayerGatherer _playerGatherer;
        private Vector3 _initialStartPosition;
        private float _verticalVelocity;
        private bool _handlingDeath;

        public GameState State => state;

        private void Awake()
        {
            if (state == null)
            {
                state = new GameState();
            }

            state.EnsureInitialized();
            _initialStartPosition = transform.position;
            _controller = GetComponent<CharacterController>();
            _playerGatherer = GetComponent<PlayerGatherer>();
            if (cameraPivot == null && Camera.main != null)
            {
                cameraPivot = Camera.main.transform;
            }

            state.HealthChanged += HandleHealthChanged;
        }

        private void OnDestroy()
        {
            if (state != null)
            {
                state.HealthChanged -= HandleHealthChanged;
            }
        }

        private void Update()
        {
            Keyboard kb = Keyboard.current;
            if (kb == null)
            {
                return;
            }

            float horizontal = 0f;
            float vertical = 0f;
            if (kb.aKey.isPressed || kb.leftArrowKey.isPressed) horizontal -= 1f;
            if (kb.dKey.isPressed || kb.rightArrowKey.isPressed) horizontal += 1f;
            if (kb.wKey.isPressed || kb.upArrowKey.isPressed) vertical += 1f;
            if (kb.sKey.isPressed || kb.downArrowKey.isPressed) vertical -= 1f;

            Vector3 input = new Vector3(horizontal, 0f, vertical);
            if (input.sqrMagnitude > 1f)
            {
                input.Normalize();
            }

            Vector3 moveDir = input;
            if (cameraPivot != null)
            {
                Vector3 forward = cameraPivot.forward;
                Vector3 right = cameraPivot.right;
                forward.y = 0f;
                right.y = 0f;
                forward.Normalize();
                right.Normalize();
                moveDir = forward * input.z + right * input.x;
            }

            bool hasMovementInput = moveDir.sqrMagnitude > 0.001f;
            if (hasMovementInput)
            {
                Quaternion targetRot = Quaternion.LookRotation(moveDir);
                transform.rotation = Quaternion.Slerp(transform.rotation, targetRot, turnSpeed * Time.deltaTime);
            }

            if (_controller.isGrounded)
            {
                if (_verticalVelocity < 0f)
                {
                    _verticalVelocity = -2f;
                }

                if (kb.spaceKey.wasPressedThisFrame)
                {
                    _verticalVelocity = Mathf.Sqrt(jumpHeight * -2f * gravity);
                    state.SetEnergy(state.Energy - jumpEnergyCost);
                }
            }
            else
            {
                _verticalVelocity += gravity * Time.deltaTime;
            }

            float energyRatio = state.Energy / state.MaxEnergy;
            float speed = moveSpeed * (0.70f + 0.30f * energyRatio);
            bool sprinting = kb.leftShiftKey.isPressed && hasMovementInput && state.Energy > 0f;
            if (sprinting)
            {
                speed *= sprintMultiplier;
            }

            Vector3 positionBeforeMove = transform.position;
            Vector3 velocity = moveDir * speed;
            velocity.y = _verticalVelocity;

            _controller.Move(velocity * Time.deltaTime);
            state.Position = transform.position;

            Vector3 actualDisplacement = transform.position - positionBeforeMove;
            actualDisplacement.y = 0f;
            if (sprinting && actualDisplacement.sqrMagnitude > 0.0001f)
            {
                state.SetEnergy(state.Energy - sprintEnergyDrainPerSecond * Time.deltaTime);
            }
        }

        private void HandleHealthChanged(float currentHealth, float maximumHealth)
        {
            if (currentHealth <= 0f && !_handlingDeath)
            {
                HandleDeath();
            }
        }

        private void HandleDeath()
        {
            _handlingDeath = true;
            try
            {
                RemoveRawResourceLoss();

                Vector3 respawnPosition = _initialStartPosition;
                if (state.HasHome)
                {
                    HomeBuilding home = FindAnyObjectByType<HomeBuilding>();
                    if (home != null && home.TryGetRespawnPosition(_controller, out Vector3 homeRespawnPosition))
                    {
                        respawnPosition = homeRespawnPosition;
                    }
                }

                bool controllerWasEnabled = _controller != null && _controller.enabled;
                if (controllerWasEnabled)
                {
                    _controller.enabled = false;
                }

                transform.position = respawnPosition;
                if (controllerWasEnabled)
                {
                    _controller.enabled = true;
                }

                _verticalVelocity = 0f;
                state.Position = respawnPosition;
                state.SetHealth(state.MaxHealth);
                state.SetEnergy(state.MaxEnergy);

                GameSaveManager saveManager = GetComponent<GameSaveManager>();
                if (saveManager != null)
                {
                    saveManager.SaveNow();
                }
            }
            finally
            {
                _handlingDeath = false;
            }
        }

        private void RemoveRawResourceLoss()
        {
            if (_playerGatherer == null || _playerGatherer.Inventory == null)
            {
                Debug.LogError("Cannot apply death resource loss without a PlayerGatherer inventory.", this);
                return;
            }

            var resourceLoss = new Dictionary<string, int>();
            IReadOnlyList<ItemDefinition> definitions = _playerGatherer.ItemDefinitions;
            if (definitions == null)
            {
                Debug.LogError("Cannot apply death resource loss without ItemDefinitions.", this);
                return;
            }

            for (int i = 0; i < definitions.Count; i++)
            {
                ItemDefinition definition = definitions[i];
                if (definition == null || definition.Category != ItemCategory.Resource)
                {
                    continue;
                }

                int amount = _playerGatherer.Inventory.GetAmount(definition.Id);
                int loss = Mathf.FloorToInt(amount * 0.25f);
                if (loss > 0)
                {
                    resourceLoss.Add(definition.Id, loss);
                }
            }

            if (resourceLoss.Count > 0 && !_playerGatherer.Inventory.Spend(resourceLoss))
            {
                Debug.LogError("Failed to apply the raw-resource loss after player death.", this);
            }
        }
    }
}
