using System;
using System.Collections.Generic;
using Civilization.Building;
using Civilization.Core;
using Civilization.Monsters;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Civilization.Player
{
    public interface IMoverEnergyProvider
    {
        float Energy { get; }
        float MaxEnergy { get; }
        void SpendEnergy(float amount);
    }

    /// <summary>
    /// Basic third-person movement and camera-relative steering on land.
    /// </summary>
    [RequireComponent(typeof(CharacterController))]
    public class ThirdPersonLandMover : MonoBehaviour
    {
        private const float HomeTeleportCastDuration = 5f;
        private const float HomeInteractionRange = 3.5f;
        private const float NetworkMountedMoveSpeed = 14f;
        private const float NetworkMountedJumpHeight = 3.5f;

        [SerializeField] private float moveSpeed = 7f;
        [SerializeField] private float mountedMoveSpeed = 12f;
        [SerializeField] private float sprintMultiplier = 1.45f;
        [SerializeField] private float turnSpeed = 12f;
        [SerializeField] private float gravity = -20f;
        [SerializeField] private float jumpHeight = 1.6f;
        [SerializeField] private float mountedJumpHeight = 2.8f;
        [SerializeField, Min(0f)] private float sprintEnergyDrainPerSecond = 10f;
        [SerializeField, Min(0f)] private float jumpEnergyCost = 10f;
        [SerializeField] private Transform cameraPivot;

        [SerializeField] private GameState state = new();

        private CharacterController _controller;
        private PlayerGatherer _playerGatherer;
        private BuildManager _buildManager;
        private GameSaveManager _saveManager;
        private DragonFlightController _dragonController;
        private HomeBuilding _cachedHome;
        private Collider _cachedHomeCollider;
        private Vector3 _initialStartPosition;
        private float _verticalVelocity;
        private float _homeTeleportCastRemaining;
        private float _lastObservedHealth;
        private bool _handlingDeath;
        private bool _isNearHome;
        private Vector3 _dodgeDirection;
        private float _dodgeSpeed;
        private float _dodgeRemaining;
        private bool _isMounted;
        private bool _networkMountedControl;
        private string _mountedHorseId = "";
        private IMoverEnergyProvider _energyProvider;
        private float _pendingSprintEnergyDrain;
        private float _sprintDrainFlushTimer;

        public GameState State => state;

        public void SetEnergyProvider(IMoverEnergyProvider provider)
        {
            _energyProvider = provider;
            _pendingSprintEnergyDrain = 0f;
            _sprintDrainFlushTimer = 0f;
        }

        /// <summary>
        /// Lets the multiplayer layer drive mounted state from the server instead of the local V key.
        /// </summary>
        public void SetNetworkMountedControl(bool enabled)
        {
            _networkMountedControl = enabled;
        }

        /// <summary>
        /// Applies the server-replicated mounted state to movement, jump and sprint rules.
        /// </summary>
        public void SetNetworkMounted(bool mounted)
        {
            if (_isMounted == mounted)
            {
                return;
            }

            _isMounted = mounted;
            if (mounted)
            {
                _dodgeRemaining = 0f;
                _mountedHorseId = "network";
            }
            else
            {
                _mountedHorseId = "";
            }
        }

        /// <summary>
        /// Gets whether the player is currently riding an owned horse.
        /// </summary>
        public bool IsMounted => _isMounted;

        /// <summary>
        /// Gets the stable ID of the horse currently being ridden.
        /// </summary>
        public string MountedHorseId => _mountedHorseId;

        /// <summary>
        /// Gets whether the player can currently mount an owned horse at the Stable.
        /// </summary>
        public DragonFlightController DragonController => _dragonController;

        /// <summary>
        /// Gets whether the captured Dragon is currently called or mounted.
        /// </summary>
        public bool IsDragonActive => _dragonController != null && _dragonController.IsActive;

        /// <summary>
        /// Gets whether the player is currently mounted on the Dragon.
        /// </summary>
        public bool IsDragonMounted => _dragonController != null && _dragonController.IsMounted;

        /// <summary>
        /// Gets whether the player is airborne while mounted on the Dragon.
        /// </summary>
        public bool IsDragonAirborne => _dragonController != null && _dragonController.IsAirborne;

        public bool CanMountHorse =>
            !_isMounted &&
            !IsDragonActive &&
            state != null &&
            state.HasStable &&
            _buildManager != null &&
            _buildManager.IsNearStable(transform.position) &&
            TryGetFirstOwnedHorseId(out _);

        /// <summary>
        /// Raised after the player is moved by death respawn or Home teleport.
        /// </summary>
        public event Action Teleported;

        /// <summary>
        /// Gets whether the player is currently casting a Home teleport.
        /// </summary>
        public bool IsHomeTeleportCasting => _homeTeleportCastRemaining > 0f;

        /// <summary>
        /// Gets the remaining Home teleport cast time in seconds.
        /// </summary>
        public float HomeTeleportCastRemaining => Mathf.Max(0f, _homeTeleportCastRemaining);

        /// <summary>
        /// Gets whether the player is close enough to interact with the Home.
        /// </summary>
        public bool IsNearHome => _isNearHome;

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
            _buildManager = GetComponent<BuildManager>();
            _saveManager = GetComponent<GameSaveManager>();
            _dragonController = GetComponent<DragonFlightController>();
            _lastObservedHealth = state.Health;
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
            UpdateHomeProximity();

            Keyboard kb = Keyboard.current;
            if (kb == null)
            {
                AdvanceHomeTeleportCast();
                return;
            }

            if (kb.tKey.wasPressedThisFrame)
            {
                BeginHomeTeleport();
            }

            bool dragonActive = IsDragonActive;
            if (!dragonActive && kb.fKey.wasPressedThisFrame && _isNearHome)
            {
                RestoreAtHome();
            }

            if (!_networkMountedControl && !dragonActive && kb.vKey.wasPressedThisFrame)
            {
                if (_isMounted)
                {
                    DismountHorse();
                }
                else
                {
                    TryMountHorse();
                }
            }

            if (IsDragonMounted)
            {
                _dodgeRemaining = 0f;
                _verticalVelocity = 0f;
                state.Position = transform.position;
                AdvanceHomeTeleportCast();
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

            bool isDodging = _dodgeRemaining > 0f;
            if (isDodging)
            {
                moveDir = _dodgeDirection;
            }

            bool hasMovementInput = moveDir.sqrMagnitude > 0.001f;
            if (hasMovementInput)
            {
                Quaternion targetRot = Quaternion.LookRotation(moveDir);
                transform.rotation = Quaternion.Slerp(transform.rotation, targetRot, turnSpeed * Time.deltaTime);
            }

            bool jumpedThisFrame = false;
            if (_controller.isGrounded)
            {
                if (_verticalVelocity < 0f)
                {
                    _verticalVelocity = -2f;
                }

                if (!isDodging && kb.spaceKey.wasPressedThisFrame)
                {
                    float activeJumpHeight = _isMounted
                        ? (_networkMountedControl ? NetworkMountedJumpHeight : mountedJumpHeight)
                        : jumpHeight;
                    _verticalVelocity = Mathf.Sqrt(activeJumpHeight * -2f * gravity);
                    if (!_isMounted)
                    {
                        SpendEnergy(jumpEnergyCost);
                    }
                    jumpedThisFrame = true;
                }
            }
            else
            {
                _verticalVelocity += gravity * Time.deltaTime;
            }

            float speed;
            bool sprinting = false;
            if (isDodging)
            {
                speed = _dodgeSpeed;
                _dodgeRemaining = Mathf.Max(0f, _dodgeRemaining - Time.deltaTime);
            }
            else if (_isMounted)
            {
                speed = _networkMountedControl ? NetworkMountedMoveSpeed : mountedMoveSpeed;
            }
            else
            {
                float currentEnergy = CurrentEnergy;
                float maxEnergy = CurrentMaxEnergy;
                float energyRatio = maxEnergy > 0f ? currentEnergy / maxEnergy : 0f;
                speed = moveSpeed * (0.70f + 0.30f * energyRatio);
                sprinting = kb.leftShiftKey.isPressed && hasMovementInput && currentEnergy > 0f;
                if (sprinting)
                {
                    speed *= sprintMultiplier;
                }
            }

            Vector3 positionBeforeMove = transform.position;
            Vector3 velocity = moveDir * speed;
            velocity.y = _verticalVelocity;

            _controller.Move(velocity * Time.deltaTime);
            state.Position = transform.position;

            Vector3 movementDisplacement = transform.position - positionBeforeMove;
            Vector3 actualDisplacement = movementDisplacement;
            actualDisplacement.y = 0f;
            CancelHomeTeleportIfMoved(movementDisplacement, jumpedThisFrame);

            if (sprinting && actualDisplacement.sqrMagnitude > 0.0001f)
            {
                float drain = sprintEnergyDrainPerSecond * Time.deltaTime;
                if (_energyProvider == null)
                {
                    state.SetEnergy(state.Energy - drain);
                }
                else
                {
                    _pendingSprintEnergyDrain += drain;
                    _sprintDrainFlushTimer += Time.deltaTime;
                    if (_sprintDrainFlushTimer >= 0.2f)
                    {
                        FlushPendingSprintEnergyDrain();
                    }
                }
            }
            else
            {
                FlushPendingSprintEnergyDrain();
            }

            AdvanceHomeTeleportCast();
        }

        private float CurrentEnergy => _energyProvider != null ? _energyProvider.Energy : state.Energy;

        private float CurrentMaxEnergy => _energyProvider != null ? _energyProvider.MaxEnergy : state.MaxEnergy;

        private void SpendEnergy(float amount)
        {
            if (_energyProvider != null)
            {
                _energyProvider.SpendEnergy(amount);
                return;
            }

            state.SetEnergy(state.Energy - amount);
        }

        private void FlushPendingSprintEnergyDrain()
        {
            if (_energyProvider == null || _pendingSprintEnergyDrain <= 0f)
            {
                _pendingSprintEnergyDrain = 0f;
                _sprintDrainFlushTimer = 0f;
                return;
            }

            _energyProvider.SpendEnergy(_pendingSprintEnergyDrain);
            _pendingSprintEnergyDrain = 0f;
            _sprintDrainFlushTimer = 0f;
        }

        /// <summary>
        /// Gets the current camera-relative movement direction, or facing if there is no input.
        /// </summary>
        public Vector3 GetDodgeDirection()
        {
            Vector3 input = Vector3.zero;
            Keyboard kb = Keyboard.current;
            if (kb != null)
            {
                float horizontal = 0f;
                float vertical = 0f;
                if (kb.aKey.isPressed || kb.leftArrowKey.isPressed) horizontal -= 1f;
                if (kb.dKey.isPressed || kb.rightArrowKey.isPressed) horizontal += 1f;
                if (kb.wKey.isPressed || kb.upArrowKey.isPressed) vertical += 1f;
                if (kb.sKey.isPressed || kb.downArrowKey.isPressed) vertical -= 1f;
                input = new Vector3(horizontal, 0f, vertical);
                if (input.sqrMagnitude > 1f)
                {
                    input.Normalize();
                }
            }

            Vector3 direction = input;
            if (cameraPivot != null)
            {
                Vector3 forward = cameraPivot.forward;
                Vector3 right = cameraPivot.right;
                forward.y = 0f;
                right.y = 0f;
                forward.Normalize();
                right.Normalize();
                direction = forward * input.z + right * input.x;
            }

            if (direction.sqrMagnitude < 0.001f)
            {
                direction = transform.forward;
                direction.y = 0f;
            }

            return direction.sqrMagnitude > 0.001f ? direction.normalized : Vector3.forward;
        }

        /// <summary>
        /// Starts a short collision-checked dodge in the supplied horizontal direction.
        /// </summary>
        public void StartDodge(Vector3 direction, float speed, float duration)
        {
            if (duration <= 0f || speed <= 0f)
            {
                return;
            }

            direction.y = 0f;
            if (direction.sqrMagnitude < 0.0001f)
            {
                direction = transform.forward;
                direction.y = 0f;
            }

            if (direction.sqrMagnitude < 0.0001f)
            {
                direction = Vector3.forward;
            }

            _dodgeDirection = direction.normalized;
            _dodgeSpeed = speed;
            _dodgeRemaining = duration;
            transform.rotation = Quaternion.LookRotation(_dodgeDirection);
        }

        /// <summary>
        /// Dismounts the ridden horse anywhere and restores it to the Stable.
        /// </summary>
        public void DismountHorse()
        {
            if (!_isMounted)
            {
                return;
            }

            _isMounted = false;
            _mountedHorseId = "";
            _buildManager?.RefreshHorseRidingVisuals(state);
        }

        private void TryMountHorse()
        {
            if (!CanMountHorse || !TryGetFirstOwnedHorseId(out string horseId))
            {
                return;
            }

            _isMounted = true;
            _mountedHorseId = horseId;
            _dodgeRemaining = 0f;
            _buildManager?.RefreshHorseRidingVisuals(state);
        }

        private bool TryGetFirstOwnedHorseId(out string horseId)
        {
            horseId = "";
            if (state == null || state.OwnedHorses == null)
            {
                return false;
            }

            for (int i = 0; i < state.OwnedHorses.Count; i++)
            {
                MonsterData horse = state.OwnedHorses[i];
                if (horse != null && !string.IsNullOrWhiteSpace(horse.Id))
                {
                    horseId = horse.Id;
                    return true;
                }
            }

            return false;
        }

        private void CancelHomeTeleportIfMoved(Vector3 movementDisplacement, bool jumpedThisFrame)
        {
            Vector3 horizontalDisplacement = movementDisplacement;
            horizontalDisplacement.y = 0f;
            if (IsHomeTeleportCasting &&
                (horizontalDisplacement.sqrMagnitude > 0.0001f ||
                 jumpedThisFrame ||
                 (!_controller.isGrounded && Mathf.Abs(movementDisplacement.y) > 0.05f)))
            {
                CancelHomeTeleport();
            }
        }

        private void HandleHealthChanged(float currentHealth, float maximumHealth)
        {
            if (currentHealth < _lastObservedHealth)
            {
                CancelHomeTeleport();
            }

            _lastObservedHealth = currentHealth;
            if (currentHealth <= 0f && !_handlingDeath)
            {
                HandleDeath();
            }
        }

        private void UpdateHomeProximity()
        {
            HomeBuilding home = state.HasHome && _buildManager != null ? _buildManager.Home : null;
            if (_cachedHome != home)
            {
                _cachedHome = home;
                _cachedHomeCollider = home != null ? home.GetComponent<Collider>() : null;
            }

            _isNearHome = false;
            if (_cachedHomeCollider == null)
            {
                return;
            }

            Vector3 closestPoint = _cachedHomeCollider.ClosestPoint(transform.position);
            _isNearHome = (closestPoint - transform.position).sqrMagnitude <=
                          HomeInteractionRange * HomeInteractionRange;
        }

        private void BeginHomeTeleport()
        {
            if (IsHomeTeleportCasting || !TryGetHomeRespawnPosition(out _))
            {
                return;
            }

            _homeTeleportCastRemaining = HomeTeleportCastDuration;
        }

        private void AdvanceHomeTeleportCast()
        {
            if (!IsHomeTeleportCasting)
            {
                return;
            }

            _homeTeleportCastRemaining = Mathf.Max(
                0f,
                _homeTeleportCastRemaining - Time.deltaTime);
            if (_homeTeleportCastRemaining <= 0f)
            {
                CompleteHomeTeleport();
            }
        }

        private void CompleteHomeTeleport()
        {
            if (!TryGetHomeRespawnPosition(out Vector3 homePosition))
            {
                CancelHomeTeleport();
                return;
            }

            CancelHomeTeleport();
            TeleportToPosition(homePosition);
            _saveManager?.SaveNow();
        }

        private bool TryGetHomeRespawnPosition(out Vector3 position)
        {
            position = default;
            HomeBuilding home = _buildManager != null ? _buildManager.Home : null;
            return state.HasHome &&
                   home != null &&
                   home.TryGetRespawnPosition(_controller, out position);
        }

        private void CancelHomeTeleport()
        {
            _homeTeleportCastRemaining = 0f;
        }

        private void RestoreAtHome()
        {
            state.SetHealth(state.MaxHealth);
            state.SetEnergy(state.MaxEnergy);
            _saveManager?.SaveNow();
        }

        private void TeleportToPosition(Vector3 position)
        {
            DismountHorse();

            bool controllerWasEnabled = _controller != null && _controller.enabled;
            try
            {
                if (controllerWasEnabled)
                {
                    _controller.enabled = false;
                }

                transform.position = position;
            }
            finally
            {
                if (controllerWasEnabled)
                {
                    _controller.enabled = true;
                }
            }

            _verticalVelocity = 0f;
            state.Position = position;
            Teleported?.Invoke();
        }

        private void HandleDeath()
        {
            _handlingDeath = true;
            try
            {
                CancelHomeTeleport();
                RemoveRawResourceLoss();

                Vector3 respawnPosition = _initialStartPosition;
                if (state.HasHome && TryGetHomeRespawnPosition(out Vector3 homeRespawnPosition))
                {
                    respawnPosition = homeRespawnPosition;
                }

                TeleportToPosition(respawnPosition);
                state.SetHealth(state.MaxHealth);
                state.SetEnergy(state.MaxEnergy);

                _saveManager?.SaveNow();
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
