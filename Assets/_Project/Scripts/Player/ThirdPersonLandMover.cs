using System;
using System.Collections.Generic;
using Civilization.Building;
using Civilization.Core;
using Civilization.Monsters;
using Civilization.World;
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
        private const float NetworkDragonGroundMoveSpeed = 10f;
        private const float NetworkDragonFlightMoveSpeed = 14f;
        private const float NetworkDragonAscendSpeed = 7f;
        private const float NetworkDragonDescendSpeed = 7f;
        private const float NetworkDragonForcedGlideDescentSpeed = 6f;
        private const float NetworkDragonTakeoffLiftSpeed = 4f;
        private const float NetworkDragonMaxFlightAltitude = 30f;
        private const float NetworkDragonLandingTriggerHeight = 0.35f;
        private const float NetworkDragonTurnSpeed = 12f;
        private const float NetworkDragonGravity = -20f;
        private const float NetworkDragonMapBoundaryPadding = 6f;
        private const string NetworkDragonMapPlaneName = "Plane (1)";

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
        private bool _networkDragonActive;
        private bool _networkDragonMounted;
        private DragonFlightPhase _networkDragonPhase = DragonFlightPhase.Stored;
        private float _networkDragonFlightLiftVelocity;
        private float _networkDragonLandingRetryTimer;
        private Bounds _dragonMapBounds;
        private bool _hasDragonMapBounds;
        private HexGridManager _dragonGridManager;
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
        /// Applies the server-replicated Dragon call, mount and flight state to movement rules.
        /// </summary>
        public void SetNetworkDragonState(bool active, bool mounted, DragonFlightPhase phase)
        {
            DragonFlightPhase previousPhase = _networkDragonPhase;
            bool wasMounted = _networkDragonMounted;
            _networkDragonActive = active;
            _networkDragonMounted = active && mounted;
            _networkDragonPhase = active ? phase : DragonFlightPhase.Stored;
            if (_networkDragonMounted != wasMounted)
            {
                _verticalVelocity = 0f;
                _networkDragonFlightLiftVelocity = 0f;
                _networkDragonLandingRetryTimer = 0f;
                if (_networkDragonMounted)
                {
                    _dodgeRemaining = 0f;
                }
            }

            if (_networkDragonMounted &&
                _networkDragonPhase == DragonFlightPhase.Flying &&
                previousPhase == DragonFlightPhase.MountedGrounded)
            {
                _networkDragonFlightLiftVelocity = NetworkDragonTakeoffLiftSpeed;
                _verticalVelocity = _networkDragonFlightLiftVelocity;
            }

            if (_networkDragonPhase == DragonFlightPhase.MountedGrounded &&
                previousPhase != DragonFlightPhase.MountedGrounded)
            {
                _verticalVelocity = 0f;
                _networkDragonFlightLiftVelocity = 0f;
                _networkDragonLandingRetryTimer = 0f;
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
        public bool IsDragonActive =>
            (_dragonController != null && _dragonController.IsActive) || _networkDragonActive;

        /// <summary>
        /// Gets whether the player is currently mounted on the Dragon.
        /// </summary>
        public bool IsDragonMounted =>
            (_dragonController != null && _dragonController.IsMounted) || _networkDragonMounted;

        /// <summary>
        /// Gets whether the player is airborne while mounted on the Dragon.
        /// </summary>
        public bool IsDragonAirborne =>
            (_dragonController != null && _dragonController.IsAirborne) ||
            _networkDragonPhase == DragonFlightPhase.Flying ||
            _networkDragonPhase == DragonFlightPhase.ForcedGlide;

        /// <summary>
        /// Raised on the owning client when the networked Dragon is close enough to request landing.
        /// </summary>
        public event Action NetworkDragonLandingRequested;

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
                if (_dragonController != null)
                {
                    _verticalVelocity = 0f;
                    state.Position = transform.position;
                    AdvanceHomeTeleportCast();
                    return;
                }

                switch (_networkDragonPhase)
                {
                    case DragonFlightPhase.Flying:
                        UpdateNetworkDragonFlyingMovement();
                        break;
                    case DragonFlightPhase.ForcedGlide:
                        UpdateNetworkDragonForcedGlideMovement();
                        break;
                    default:
                        UpdateNetworkDragonGroundedMovement();
                        break;
                }

                AdvanceHomeTeleportCast();
                state.Position = transform.position;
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

        private void UpdateNetworkDragonGroundedMovement()
        {
            float deltaTime = Time.deltaTime;
            if (deltaTime <= 0f)
            {
                return;
            }

            Vector3 moveDirection = ReadNetworkDragonCameraRelativeMoveInput();
            bool hasInput = moveDirection.sqrMagnitude > 0.0001f;
            if (hasInput)
            {
                Quaternion targetRotation = Quaternion.LookRotation(moveDirection);
                transform.rotation = Quaternion.Slerp(
                    transform.rotation,
                    targetRotation,
                    Mathf.Clamp01(NetworkDragonTurnSpeed * deltaTime));
            }

            if (_controller != null && _controller.isGrounded)
            {
                if (_verticalVelocity < 0f)
                {
                    _verticalVelocity = -2f;
                }
            }
            else
            {
                _verticalVelocity += NetworkDragonGravity * deltaTime;
            }

            Vector3 velocity = moveDirection * NetworkDragonGroundMoveSpeed;
            velocity.y = _verticalVelocity;
            Vector3 displacement = velocity * deltaTime;
            if (_controller != null && _controller.enabled)
            {
                _controller.Move(displacement);
            }
            else
            {
                transform.position += displacement;
            }

            ClampNetworkDragonToMapBounds();
        }

        private void UpdateNetworkDragonFlyingMovement()
        {
            float deltaTime = Time.deltaTime;
            if (deltaTime <= 0f)
            {
                return;
            }

            Keyboard keyboard = Keyboard.current;
            Vector3 moveDirection = ReadNetworkDragonCameraRelativeMoveInput();
            if (moveDirection.sqrMagnitude > 0.0001f)
            {
                Quaternion targetRotation = Quaternion.LookRotation(moveDirection);
                transform.rotation = Quaternion.Slerp(
                    transform.rotation,
                    targetRotation,
                    Mathf.Clamp01(NetworkDragonTurnSpeed * deltaTime));
            }

            float verticalVelocity;
            if (keyboard != null && keyboard.spaceKey.isPressed)
            {
                verticalVelocity = NetworkDragonAscendSpeed;
                _networkDragonFlightLiftVelocity = 0f;
            }
            else if (keyboard != null && keyboard.leftCtrlKey.isPressed)
            {
                verticalVelocity = -NetworkDragonDescendSpeed;
                _networkDragonFlightLiftVelocity = 0f;
            }
            else if (_networkDragonFlightLiftVelocity > 0f)
            {
                _networkDragonFlightLiftVelocity = Mathf.MoveTowards(
                    _networkDragonFlightLiftVelocity,
                    0f,
                    12f * deltaTime);
                verticalVelocity = _networkDragonFlightLiftVelocity;
            }
            else
            {
                verticalVelocity = 0f;
            }

            Vector3 velocity = moveDirection * NetworkDragonFlightMoveSpeed;
            velocity.y = verticalVelocity;
            MoveNetworkDragonCharacter(velocity * deltaTime);
            ClampNetworkDragonFlightPosition();

            if (verticalVelocity < 0f && IsNetworkDragonCloseToLandingSurface())
            {
                NetworkDragonLandingRequested?.Invoke();
            }
        }

        private void UpdateNetworkDragonForcedGlideMovement()
        {
            float deltaTime = Time.deltaTime;
            if (deltaTime <= 0f)
            {
                return;
            }

            Vector3 moveDirection = ReadNetworkDragonCameraRelativeMoveInput();
            if (moveDirection.sqrMagnitude > 0.0001f)
            {
                Quaternion targetRotation = Quaternion.LookRotation(moveDirection);
                transform.rotation = Quaternion.Slerp(
                    transform.rotation,
                    targetRotation,
                    Mathf.Clamp01(NetworkDragonTurnSpeed * deltaTime));
            }

            Vector3 velocity = moveDirection * (NetworkDragonFlightMoveSpeed * 0.85f);
            velocity.y = -Mathf.Max(0.01f, NetworkDragonForcedGlideDescentSpeed);
            MoveNetworkDragonCharacter(velocity * deltaTime);
            ClampNetworkDragonFlightPosition();

            if (IsNetworkDragonCloseToLandingSurface())
            {
                _networkDragonLandingRetryTimer -= deltaTime;
                if (_networkDragonLandingRetryTimer <= 0f)
                {
                    NetworkDragonLandingRequested?.Invoke();
                    _networkDragonLandingRetryTimer = 0.25f;
                }
            }
        }

        private void MoveNetworkDragonCharacter(Vector3 displacement)
        {
            if (_controller != null && _controller.enabled)
            {
                _controller.Move(displacement);
            }
            else
            {
                transform.position += displacement;
            }
        }

        private void ClampNetworkDragonFlightPosition()
        {
            ClampNetworkDragonToMapBounds();

            float maxY = GetNetworkDragonMaxFlightTransformY();
            if (transform.position.y > maxY)
            {
                MoveNetworkDragonToPosition(new Vector3(transform.position.x, maxY, transform.position.z));
                if (_networkDragonFlightLiftVelocity > 0f)
                {
                    _networkDragonFlightLiftVelocity = 0f;
                }
            }
        }

        private float GetNetworkDragonGroundReferenceY()
        {
            if (_hasDragonMapBounds)
            {
                return _dragonMapBounds.max.y;
            }

            if (_dragonGridManager == null)
            {
                _dragonGridManager = FindAnyObjectByType<HexGridManager>();
            }

            return _dragonGridManager != null ? HexGridManager.RegionGroundY : 0f;
        }

        private float GetNetworkDragonGroundedTransformY()
        {
            if (_controller != null)
            {
                return GetNetworkDragonGroundReferenceY() +
                       _controller.height * 0.5f -
                       _controller.center.y;
            }

            return GetNetworkDragonGroundReferenceY() + 0.5f;
        }

        private float GetNetworkDragonMaxFlightTransformY()
        {
            return GetNetworkDragonGroundedTransformY() +
                   Mathf.Max(0f, NetworkDragonMaxFlightAltitude);
        }

        private bool IsNetworkDragonCloseToLandingSurface()
        {
            return transform.position.y <=
                   GetNetworkDragonGroundedTransformY() +
                   Mathf.Max(0f, NetworkDragonLandingTriggerHeight);
        }

        private Vector3 ReadNetworkDragonCameraRelativeMoveInput()
        {
            Keyboard keyboard = Keyboard.current;
            if (keyboard == null)
            {
                return Vector3.zero;
            }

            float horizontal = 0f;
            float vertical = 0f;
            if (keyboard.aKey.isPressed || keyboard.leftArrowKey.isPressed) horizontal -= 1f;
            if (keyboard.dKey.isPressed || keyboard.rightArrowKey.isPressed) horizontal += 1f;
            if (keyboard.wKey.isPressed || keyboard.upArrowKey.isPressed) vertical += 1f;
            if (keyboard.sKey.isPressed || keyboard.downArrowKey.isPressed) vertical -= 1f;

            Vector3 input = new Vector3(horizontal, 0f, vertical);
            if (input.sqrMagnitude <= 0.0001f)
            {
                return Vector3.zero;
            }

            if (input.sqrMagnitude > 1f)
            {
                input.Normalize();
            }

            if (cameraPivot == null)
            {
                return input.normalized;
            }

            Vector3 forward = cameraPivot.forward;
            Vector3 right = cameraPivot.right;
            forward.y = 0f;
            right.y = 0f;
            if (forward.sqrMagnitude < 0.0001f)
            {
                forward = Vector3.forward;
            }
            else
            {
                forward.Normalize();
            }

            if (right.sqrMagnitude < 0.0001f)
            {
                right = Vector3.right;
            }
            else
            {
                right.Normalize();
            }

            Vector3 moveDirection = forward * input.z + right * input.x;
            return moveDirection.sqrMagnitude > 1f ? moveDirection.normalized : moveDirection;
        }

        private void ClampNetworkDragonToMapBounds()
        {
            if (!_hasDragonMapBounds)
            {
                CacheNetworkDragonMapBounds();
                if (!_hasDragonMapBounds)
                {
                    return;
                }
            }

            Vector3 position = transform.position;
            float minX = _dragonMapBounds.min.x + NetworkDragonMapBoundaryPadding;
            float maxX = _dragonMapBounds.max.x - NetworkDragonMapBoundaryPadding;
            float minZ = _dragonMapBounds.min.z + NetworkDragonMapBoundaryPadding;
            float maxZ = _dragonMapBounds.max.z - NetworkDragonMapBoundaryPadding;
            if (minX >= maxX || minZ >= maxZ)
            {
                return;
            }

            float clampedX = Mathf.Clamp(position.x, minX, maxX);
            float clampedZ = Mathf.Clamp(position.z, minZ, maxZ);
            if (Mathf.Abs(clampedX - position.x) > 0.0001f ||
                Mathf.Abs(clampedZ - position.z) > 0.0001f)
            {
                MoveNetworkDragonToPosition(new Vector3(clampedX, position.y, clampedZ));
            }
        }

        private void MoveNetworkDragonToPosition(Vector3 position)
        {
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

            state.Position = position;
        }

        private void CacheNetworkDragonMapBounds()
        {
            if (!string.IsNullOrEmpty(NetworkDragonMapPlaneName))
            {
                GameObject plane = GameObject.Find(NetworkDragonMapPlaneName);
                Renderer planeRenderer = plane != null ? plane.GetComponent<Renderer>() : null;
                if (planeRenderer != null)
                {
                    _dragonMapBounds = planeRenderer.bounds;
                    _hasDragonMapBounds = _dragonMapBounds.size.x > 0f && _dragonMapBounds.size.z > 0f;
                    if (_hasDragonMapBounds)
                    {
                        return;
                    }
                }
            }

            if (_dragonGridManager == null)
            {
                _dragonGridManager = FindAnyObjectByType<HexGridManager>();
            }

            if (_dragonGridManager != null &&
                _dragonGridManager.Tiles != null &&
                _dragonGridManager.Tiles.Count > 0)
            {
                bool initialized = false;
                Bounds bounds = default;
                float radius = Mathf.Max(1f, _dragonGridManager.HexRadius);
                foreach (KeyValuePair<HexCoord, HexTileData> entry in _dragonGridManager.Tiles)
                {
                    Vector3 center = _dragonGridManager.HexToWorld(entry.Key);
                    Bounds tileBounds = new Bounds(center, new Vector3(radius * 2f, 1f, radius * 2f));
                    if (!initialized)
                    {
                        bounds = tileBounds;
                        initialized = true;
                    }
                    else
                    {
                        bounds.Encapsulate(tileBounds);
                    }
                }

                if (initialized)
                {
                    _dragonMapBounds = bounds;
                    _hasDragonMapBounds = true;
                }
            }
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
