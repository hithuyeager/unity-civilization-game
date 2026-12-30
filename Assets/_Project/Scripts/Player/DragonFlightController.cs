using System;
using System.Collections.Generic;
using Civilization.DayNight;
using Civilization.Monsters;
using Civilization.World;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Civilization.Player
{
    /// <summary>
    /// Owns the captured Dragon's runtime presence, input, movement, fire burst, and visual lifecycle.
    /// Runtime state is intentionally not stored in GameState or the save schema.
    /// </summary>
    [DefaultExecutionOrder(-50)]
    public sealed class DragonFlightController : MonoBehaviour
    {
        private const float EnergyEpsilon = 0.0001f;

        [Header("References")]
        [SerializeField] private ThirdPersonLandMover playerMover;
        [SerializeField] private HexGridManager gridManager;
        [SerializeField] private SimpleFollowCamera followCamera;
        [SerializeField] private GateAssignmentManager gateAssignmentManager;
        [SerializeField] private BossSpawner bossSpawner;
        [SerializeField] private Transform cameraPivot;
        [SerializeField] private GameObject dragonVisualPrefab;

        [Header("Flight Rules")]
        [SerializeField, Min(0.01f)] private float flightDurationSeconds = 60f;
        [SerializeField, Range(0f, 1f)] private float lowEnergyWarningThreshold = 0.25f;
        [SerializeField, Min(0f)] private float depletedLockoutSeconds = 10f;
        [SerializeField, Range(0f, 1f)] private float landingRechargePerSecond = 0.10f;
        [SerializeField, Range(0f, 1f)] private float shotEnergyCost = 0.15f;
        [SerializeField, Min(0f)] private float shotCooldownSeconds = 2f;

        [Header("Movement")]
        [SerializeField, Min(0f)] private float groundMoveSpeed = 10f;
        [SerializeField, Min(0f)] private float flightMoveSpeed = 14f;
        [SerializeField, Min(0f)] private float ascendSpeed = 7f;
        [SerializeField, Min(0f)] private float descendSpeed = 7f;
        [SerializeField, Min(0f)] private float forcedGlideDescentSpeed = 6f;
        [SerializeField, Min(0f)] private float takeoffLiftSpeed = 4f;
        [SerializeField, Min(0f)] private float maxFlightAltitude = 30f;
        [SerializeField, Min(0f)] private float turnSpeed = 12f;
        [SerializeField] private float gravity = -20f;
        [SerializeField, Min(0f)] private float landingTriggerHeight = 0.35f;
        [SerializeField, Min(0f)] private float callDistance = 3f;
        [SerializeField, Min(0f)] private float dismountSideOffset = 1.8f;

        [Header("Fire Burst")]
        [SerializeField, Min(0.1f)] private float fireRange = 18f;
        [SerializeField, Min(0f)] private float fireDamage = 25f;
        [SerializeField] private LayerMask fireTargetMask = ~0;
        [SerializeField, Min(4)] private int fireOverlapBufferSize = 64;
        [SerializeField, Min(0.01f)] private float fireVisualDuration = 0.18f;
        [SerializeField] private Color fireVisualColor = new Color(1f, 0.45f, 0.1f, 1f);

        [Header("Map and Safe Ground")]
        [SerializeField] private string mapPlaneName = "Plane (1)";
        [SerializeField, Min(0f)] private float mapBoundaryPadding = 6f;
        [SerializeField, Min(0f)] private float landingMapPadding = 6f;
        [SerializeField, Min(0f)] private float landingSearchRadius = 90f;
        [SerializeField, Min(0.25f)] private float landingSearchStep = 2.5f;
        [SerializeField, Min(4)] private int landingSearchDirections = 12;
        [SerializeField, Min(0.05f)] private float landingClearanceRadius = 1f;
        [SerializeField, Min(0.1f)] private float landingClearanceHeight = 2.2f;
        [SerializeField, Min(0f)] private float landingProbeLift = 1f;
        [SerializeField, Min(1f)] private float landingProbeDistance = 220f;
        [SerializeField, Range(0f, 1f)] private float landingGroundNormal = 0.7f;
        [SerializeField, Min(4)] private int landingGroundBufferSize = 16;
        [SerializeField, Min(8)] private int landingOverlapBufferSize = 64;
        [SerializeField, Min(0f)] private float placementConflictRadius = 4.5f;

        [Header("Visuals")]
        [SerializeField] private Vector3 mountedVisualOffset = new Vector3(0f, -0.45f, 0.25f);
        [SerializeField] private Vector3 mountedVisualScale = new Vector3(2.4f, 1f, 3.2f);
        [SerializeField] private Vector3 calledVisualOffset = new Vector3(0f, -0.35f, 0f);

        private DragonFlightSession _session;
        private DragonLandingResolver _landingResolver;
        private CharacterController _controller;
        private GameState _state;
        private GameObject _dragonVisual;
        private GameObject _fireVfx;
        private Material _fireVfxMaterial;
        private readonly HashSet<WildMonster> _fireTargets = new();
        private readonly HashSet<VampireRaider> _fireVampireTargets = new();
        private Collider[] _fireOverlapHits;
        private Bounds _mapBounds;
        private bool _hasMapBounds;
        private Vector3 _calledDragonPosition;
        private float _verticalVelocity;
        private float _flightLiftVelocity;
        private float _fireVfxRemaining;
        private float _landingRetryTimer;

        public DragonFlightSession Session => _session;
        public DragonFlightPhase Phase => _session != null ? _session.Phase : DragonFlightPhase.Stored;
        public float Energy => _session != null ? _session.Energy : 0f;
        public float LockoutRemaining => _session != null ? _session.LockoutRemaining : 0f;
        public float CooldownRemaining => _session != null ? _session.CooldownRemaining : 0f;
        public bool IsActive => _session != null && _session.HasActiveDragon;
        public bool IsMounted => _session != null && _session.IsMounted;
        public bool IsAirborne => _session != null && _session.IsAirborneMounted;
        public bool IsGliding => _session != null && _session.IsGliding;
        public bool IsLockedOut => _session != null && _session.IsLockedOut;
        public bool IsLowEnergy => _session != null && _session.IsLowEnergy;
        public bool HasCapturedDragon =>
            _state != null && _state.IsBossCaptured(BossIds.Dragon);
        public bool CanCallDragon
        {
            get
            {
                if (_session == null || _session.Phase != DragonFlightPhase.Stored)
                {
                    return false;
                }

                if (_state == null ||
                    !_state.IsBossCaptured(BossIds.Dragon) ||
                    _state.Health <= 0f)
                {
                    return false;
                }

                if (playerMover != null && playerMover.IsMounted)
                {
                    return false;
                }

                return !IsGateBlocked();
            }
        }

        public float MaxFlightAltitude => maxFlightAltitude;
        public float FireRange => fireRange;
        public float FireDamage => fireDamage;
        public GameObject DragonVisual => _dragonVisual;

        private void Awake()
        {
            if (playerMover == null)
            {
                playerMover = GetComponent<ThirdPersonLandMover>();
            }

            _controller = GetComponent<CharacterController>();
            if (gateAssignmentManager == null)
            {
                gateAssignmentManager = GetComponent<GateAssignmentManager>();
            }

            if (gridManager == null)
            {
                gridManager = FindAnyObjectByType<HexGridManager>();
            }

            if (bossSpawner == null)
            {
                bossSpawner = FindAnyObjectByType<BossSpawner>();
            }

            if (followCamera == null)
            {
                followCamera = FindAnyObjectByType<SimpleFollowCamera>();
            }

            if (cameraPivot == null)
            {
                if (Camera.main != null)
                {
                    cameraPivot = Camera.main.transform;
                }
                else if (followCamera != null)
                {
                    cameraPivot = followCamera.transform;
                }
            }

            _state = playerMover != null ? playerMover.State : null;
            _session = new DragonFlightSession(new DragonFlightSettings(
                flightDurationSeconds,
                lowEnergyWarningThreshold,
                depletedLockoutSeconds,
                landingRechargePerSecond,
                shotEnergyCost,
                shotCooldownSeconds));
            _landingResolver = new DragonLandingResolver();
            if (_state == null)
            {
                _state = new GameState();
                _state.EnsureInitialized();
            }

            CacheMapBounds();
            EnsureFireBuffer();
            if (playerMover != null)
            {
                playerMover.Teleported += HandlePlayerTeleported;
            }
        }

        private void OnDestroy()
        {
            if (playerMover != null)
            {
                playerMover.Teleported -= HandlePlayerTeleported;
            }

            DestroyDragonVisual();
            DestroyFireVisual();
        }

        private void Update()
        {
            if (_session == null)
            {
                return;
            }

            float deltaTime = Time.deltaTime;
            _session.Tick(deltaTime);
            UpdateFireVisual(deltaTime);

            if (!_hasMapBounds)
            {
                CacheMapBounds();
            }

            HandleInput();

            switch (_session.Phase)
            {
                case DragonFlightPhase.MountedGrounded:
                    UpdateGroundedMovement(deltaTime);
                    break;
                case DragonFlightPhase.Flying:
                    UpdateFlyingMovement(deltaTime);
                    break;
                case DragonFlightPhase.ForcedGlide:
                    UpdateForcedGlideMovement(deltaTime);
                    break;
            }

            if (_state != null && _session.IsMounted)
            {
                _state.Position = transform.position;
            }
        }

        /// <summary>
        /// Calls the captured Dragon to the nearest safe ground if every eligibility rule passes.
        /// </summary>
        public bool TryCallDragon()
        {
            if (_session == null || _session.Phase != DragonFlightPhase.Stored)
            {
                return false;
            }

            if (!HasCapturedDragon)
            {
                ShowRefused("Capture the Dragon first");
                return false;
            }

            if (_state != null && _state.Health <= 0f)
            {
                ShowRefused("Cannot call Dragon while dead");
                return false;
            }

            if (playerMover != null && playerMover.IsMounted)
            {
                ShowRefused("Dismount your horse first");
                return false;
            }

            if (TryGetGateBlockReason(out string gateReason))
            {
                ShowRefused(gateReason);
                return false;
            }

            if (!TryResolveCallPosition(out Vector3 safePosition))
            {
                ShowRefused("No safe ground for the Dragon");
                return false;
            }

            if (!_session.TryBeginCall())
            {
                return false;
            }

            _calledDragonPosition = safePosition;
            _verticalVelocity = 0f;
            _flightLiftVelocity = 0f;
            CreateCalledDragonVisual();
            return true;
        }

        /// <summary>
        /// Dismisses a called, unmounted Dragon without resetting energy or timers.
        /// </summary>
        public bool TryDismissDragon()
        {
            if (_session == null || _session.Phase != DragonFlightPhase.Called)
            {
                return false;
            }

            if (!_session.TryDismissCall())
            {
                return false;
            }

            DestroyDragonVisual();
            return true;
        }

        /// <summary>
        /// Mounts a called Dragon and attaches its runtime visual to the player.
        /// </summary>
        public bool TryMountDragon()
        {
            if (_session == null || _session.Phase != DragonFlightPhase.Called)
            {
                return false;
            }

            if (!_session.TryMount())
            {
                return false;
            }

            Vector3 targetPosition = _calledDragonPosition;
            float dx = transform.position.x - targetPosition.x;
            float dz = transform.position.z - targetPosition.z;
            if (dx * dx + dz * dz > 0.0625f ||
                Mathf.Abs(transform.position.y - targetPosition.y) > 0.5f)
            {
                MovePlayerToPosition(targetPosition);
            }

            AttachDragonVisualToPlayer();
            _verticalVelocity = 0f;
            _flightLiftVelocity = 0f;
            return true;
        }

        /// <summary>
        /// Dismounts a landed Dragon and resolves the nearest safe ground for the player exit.
        /// </summary>
        public bool TryDismountDragon()
        {
            if (_session == null || _session.Phase != DragonFlightPhase.MountedGrounded)
            {
                return false;
            }

            Vector3 dragonGroundPosition = transform.position;
            Vector3 exitPosition = dragonGroundPosition;
            bool hasExitPosition = false;
            Vector3 right = transform.right;
            right.y = 0f;
            if (right.sqrMagnitude > 0.001f)
            {
                right.Normalize();
                Vector3 preferredExit = dragonGroundPosition + right * dismountSideOffset;
                hasExitPosition = TryResolveSafeGround(preferredExit, out exitPosition);
            }

            if (!hasExitPosition)
            {
                hasExitPosition = TryResolveSafeGround(dragonGroundPosition, out exitPosition);
            }

            if (!hasExitPosition)
            {
                ShowRefused("No safe ground to dismount");
                return false;
            }

            if (!_session.TryDismount())
            {
                return false;
            }

            _calledDragonPosition = dragonGroundPosition;
            DetachDragonVisualToCalledPosition();
            MovePlayerToPosition(exitPosition);
            _verticalVelocity = 0f;
            _flightLiftVelocity = 0f;
            return true;
        }

        /// <summary>
        /// Starts powered flight from a landed, mounted, unlocked, energized Dragon.
        /// </summary>
        public bool TryTakeOff()
        {
            if (_session == null || !_session.TryTakeOff())
            {
                return false;
            }

            _flightLiftVelocity = Mathf.Max(0f, takeoffLiftSpeed);
            _verticalVelocity = _flightLiftVelocity;
            return true;
        }

        /// <summary>
        /// Fires one burst if allowed, spending energy atomically before resolving hostile targets.
        /// </summary>
        public bool TryFireDragon()
        {
            if (_session == null || !_session.IsMounted)
            {
                return false;
            }

            if (!_session.TryFire())
            {
                ShowFireRefusal();
                return false;
            }

            ResolveFireBurst();
            return true;
        }

        /// <summary>
        /// Resets the Dragon to stored with full energy and destroys runtime objects for a fresh load/new game.
        /// </summary>
        public void ResetForLoad()
        {
            CleanupRuntimePreserveTimers();
            _session?.ResetToStoredFull();
            _landingRetryTimer = 0f;

            if (IsPlayerClearlyAirborne())
            {
                if (TryResolveSafeGround(transform.position, out Vector3 safePosition))
                {
                    MovePlayerToPosition(safePosition);
                }
            }

            followCamera?.SnapToTarget();
        }

        /// <summary>
        /// Returns the Dragon to storage on death/teleport while preserving energy, lockout, and cooldown.
        /// </summary>
        public void CleanupRuntimePreserveTimers()
        {
            _session?.ReturnToStored();
            DestroyDragonVisual();
            DestroyFireVisual();
            _verticalVelocity = 0f;
            _flightLiftVelocity = 0f;
            _landingRetryTimer = 0f;
            _calledDragonPosition = default;
        }

        /// <summary>
        /// Returns whether a building placement would conflict with the currently active Dragon.
        /// </summary>
        public bool IsPositionNearActiveDragon(Vector3 worldPosition)
        {
            return IsPositionNearActiveDragon(worldPosition, placementConflictRadius);
        }

        public bool IsPositionNearActiveDragon(Vector3 worldPosition, float clearance)
        {
            if (_session == null || !_session.HasActiveDragon)
            {
                return false;
            }

            Vector3 dragonPosition = _session.IsMounted
                ? transform.position
                : _calledDragonPosition;
            float dx = worldPosition.x - dragonPosition.x;
            float dz = worldPosition.z - dragonPosition.z;
            float radius = Mathf.Max(0f, clearance);
            return dx * dx + dz * dz <= radius * radius;
        }

        private void HandleInput()
        {
            Keyboard keyboard = Keyboard.current;
            if (keyboard == null)
            {
                return;
            }

            if (keyboard.xKey.wasPressedThisFrame)
            {
                switch (_session.Phase)
                {
                    case DragonFlightPhase.Stored:
                        TryCallDragon();
                        break;
                    case DragonFlightPhase.Called:
                        TryDismissDragon();
                        break;
                    default:
                        ShowRefused("Land and dismount the Dragon first");
                        break;
                }
            }

            if (keyboard.zKey.wasPressedThisFrame)
            {
                switch (_session.Phase)
                {
                    case DragonFlightPhase.Called:
                        TryMountDragon();
                        break;
                    case DragonFlightPhase.MountedGrounded:
                        TryDismountDragon();
                        break;
                    case DragonFlightPhase.Flying:
                    case DragonFlightPhase.ForcedGlide:
                        ShowRefused("Land before dismounting");
                        break;
                    case DragonFlightPhase.Stored:
                        if (HasCapturedDragon)
                        {
                            ShowRefused("Call the Dragon first (X)");
                        }
                        break;
                }
            }

            if (keyboard.spaceKey.wasPressedThisFrame &&
                _session.Phase == DragonFlightPhase.MountedGrounded)
            {
                if (_session.IsLockedOut)
                {
                    ShowRefused($"Dragon is resting ({_session.LockoutRemaining:0.0}s)");
                }
                else if (_session.Energy <= EnergyEpsilon)
                {
                    ShowRefused("Dragon is out of energy");
                }
                else if (!TryTakeOff())
                {
                    ShowRefused("Dragon cannot take off yet");
                }
            }

            if (keyboard.jKey.wasPressedThisFrame && _session.IsMounted)
            {
                TryFireDragon();
            }
        }

        private void UpdateGroundedMovement(float deltaTime)
        {
            if (deltaTime <= 0f)
            {
                return;
            }

            Vector3 moveDirection = ReadCameraRelativeMoveInput();
            bool hasInput = moveDirection.sqrMagnitude > 0.0001f;
            if (hasInput)
            {
                Quaternion targetRotation = Quaternion.LookRotation(moveDirection);
                transform.rotation = Quaternion.Slerp(
                    transform.rotation,
                    targetRotation,
                    Mathf.Clamp01(turnSpeed * deltaTime));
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
                _verticalVelocity += gravity * deltaTime;
            }

            Vector3 velocity = moveDirection * groundMoveSpeed;
            velocity.y = _verticalVelocity;
            MoveCharacter(velocity * deltaTime);
            ClampToMapBounds();
        }

        private void UpdateFlyingMovement(float deltaTime)
        {
            if (deltaTime <= 0f)
            {
                return;
            }

            Keyboard keyboard = Keyboard.current;
            Vector3 moveDirection = ReadCameraRelativeMoveInput();
            if (moveDirection.sqrMagnitude > 0.0001f)
            {
                Quaternion targetRotation = Quaternion.LookRotation(moveDirection);
                transform.rotation = Quaternion.Slerp(
                    transform.rotation,
                    targetRotation,
                    Mathf.Clamp01(turnSpeed * deltaTime));
            }

            float verticalVelocity;
            if (keyboard != null && keyboard.spaceKey.isPressed)
            {
                verticalVelocity = ascendSpeed;
                _flightLiftVelocity = 0f;
            }
            else if (keyboard != null && keyboard.leftCtrlKey.isPressed)
            {
                verticalVelocity = -descendSpeed;
                _flightLiftVelocity = 0f;
            }
            else if (_flightLiftVelocity > 0f)
            {
                _flightLiftVelocity = Mathf.MoveTowards(
                    _flightLiftVelocity,
                    0f,
                    12f * deltaTime);
                verticalVelocity = _flightLiftVelocity;
            }
            else
            {
                verticalVelocity = 0f;
            }

            Vector3 velocity = moveDirection * flightMoveSpeed;
            velocity.y = verticalVelocity;
            MoveCharacter(velocity * deltaTime);
            ClampFlightPosition();

            if (verticalVelocity < 0f && IsCloseToLandingSurface())
            {
                TryLandOnNearestSafeGround();
            }
        }

        private void UpdateForcedGlideMovement(float deltaTime)
        {
            if (deltaTime <= 0f)
            {
                return;
            }

            Vector3 moveDirection = ReadCameraRelativeMoveInput();
            if (moveDirection.sqrMagnitude > 0.0001f)
            {
                Quaternion targetRotation = Quaternion.LookRotation(moveDirection);
                transform.rotation = Quaternion.Slerp(
                    transform.rotation,
                    targetRotation,
                    Mathf.Clamp01(turnSpeed * deltaTime));
            }

            Vector3 velocity = moveDirection * (flightMoveSpeed * 0.85f);
            velocity.y = -Mathf.Max(0.01f, forcedGlideDescentSpeed);
            MoveCharacter(velocity * deltaTime);
            ClampFlightPosition();

            if (IsCloseToLandingSurface())
            {
                _landingRetryTimer -= deltaTime;
                if (_landingRetryTimer <= 0f)
                {
                    if (!TryLandOnNearestSafeGround())
                    {
                        _landingRetryTimer = 0.25f;
                    }
                }
            }
        }

        private bool TryLandOnNearestSafeGround()
        {
            if (_session == null || !_session.IsAirborneMounted)
            {
                return false;
            }

            if (!TryResolveSafeGround(transform.position, out Vector3 safePosition))
            {
                return false;
            }

            if (!_session.TryLand())
            {
                return false;
            }

            MovePlayerToPosition(safePosition);
            _calledDragonPosition = safePosition;
            _verticalVelocity = 0f;
            _flightLiftVelocity = 0f;
            _landingRetryTimer = 0f;
            return true;
        }

        private Vector3 ReadCameraRelativeMoveInput()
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

        private void MoveCharacter(Vector3 displacement)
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

        private void MovePlayerToPosition(Vector3 position)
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

            if (_state != null)
            {
                _state.Position = position;
            }
        }

        private void ClampToMapBounds()
        {
            if (!_hasMapBounds)
            {
                return;
            }

            Vector3 position = transform.position;
            float minX = _mapBounds.min.x + mapBoundaryPadding;
            float maxX = _mapBounds.max.x - mapBoundaryPadding;
            float minZ = _mapBounds.min.z + mapBoundaryPadding;
            float maxZ = _mapBounds.max.z - mapBoundaryPadding;
            if (minX >= maxX || minZ >= maxZ)
            {
                return;
            }

            float clampedX = Mathf.Clamp(position.x, minX, maxX);
            float clampedZ = Mathf.Clamp(position.z, minZ, maxZ);
            if (Mathf.Abs(clampedX - position.x) > 0.0001f ||
                Mathf.Abs(clampedZ - position.z) > 0.0001f)
            {
                MovePlayerToPosition(new Vector3(clampedX, position.y, clampedZ));
            }
        }

        private void ClampFlightPosition()
        {
            ClampToMapBounds();

            float maxY = GetMaxFlightTransformY();
            if (transform.position.y > maxY)
            {
                MovePlayerToPosition(new Vector3(transform.position.x, maxY, transform.position.z));
                if (_flightLiftVelocity > 0f)
                {
                    _flightLiftVelocity = 0f;
                }
            }
        }

        private float GetGroundReferenceY()
        {
            if (_hasMapBounds)
            {
                return _mapBounds.max.y;
            }

            return gridManager != null ? HexGridManager.RegionGroundY : 0f;
        }

        private float GetGroundedTransformY()
        {
            if (_controller != null)
            {
                return GetGroundReferenceY() + _controller.height * 0.5f - _controller.center.y;
            }

            return GetGroundReferenceY() + 0.5f;
        }

        private float GetMaxFlightTransformY()
        {
            return GetGroundedTransformY() + Mathf.Max(0f, maxFlightAltitude);
        }

        private bool IsCloseToLandingSurface()
        {
            return transform.position.y <= GetGroundedTransformY() + Mathf.Max(0f, landingTriggerHeight);
        }

        private bool TryResolveCallPosition(out Vector3 safePosition)
        {
            Vector3 forward = transform.forward;
            forward.y = 0f;
            forward = forward.sqrMagnitude > 0.001f ? forward.normalized : Vector3.forward;
            Vector3 preferred = transform.position + forward * Mathf.Max(0f, callDistance);
            if (TryResolveSafeGround(preferred, out safePosition))
            {
                return true;
            }

            return TryResolveSafeGround(transform.position, out safePosition);
        }

        private bool TryResolveSafeGround(Vector3 origin, out Vector3 safePosition)
        {
            DragonLandingSettings settings = new DragonLandingSettings(
                landingMapPadding,
                landingSearchRadius,
                landingSearchStep,
                landingSearchDirections,
                landingClearanceRadius,
                landingClearanceHeight,
                landingProbeLift,
                landingProbeDistance,
                landingGroundNormal,
                landingGroundBufferSize,
                landingOverlapBufferSize);
            return _landingResolver.TryFindNearestSafeGround(
                origin,
                _controller,
                transform,
                gridManager,
                _hasMapBounds,
                _mapBounds,
                settings,
                out safePosition);
        }

        private void CacheMapBounds()
        {
            if (!string.IsNullOrEmpty(mapPlaneName))
            {
                GameObject plane = GameObject.Find(mapPlaneName);
                Renderer planeRenderer = plane != null ? plane.GetComponent<Renderer>() : null;
                if (planeRenderer != null)
                {
                    _mapBounds = planeRenderer.bounds;
                    _hasMapBounds = _mapBounds.size.x > 0f && _mapBounds.size.z > 0f;
                    if (_hasMapBounds)
                    {
                        return;
                    }
                }
            }

            if (gridManager != null && gridManager.Tiles != null && gridManager.Tiles.Count > 0)
            {
                bool initialized = false;
                Bounds bounds = default;
                float radius = Mathf.Max(1f, gridManager.HexRadius);
                foreach (KeyValuePair<HexCoord, HexTileData> entry in gridManager.Tiles)
                {
                    Vector3 center = gridManager.HexToWorld(entry.Key);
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
                    _mapBounds = bounds;
                    _hasMapBounds = true;
                }
            }
        }

        private bool IsGateBlocked()
        {
            if (_state != null &&
                string.Equals(
                    (_state.GateBossId ?? "").Trim(),
                    BossIds.Dragon,
                    StringComparison.Ordinal))
            {
                return true;
            }

            return gateAssignmentManager != null &&
                   gateAssignmentManager.IsBossRestingOrDown(BossIds.Dragon);
        }

        private bool TryGetGateBlockReason(out string reason)
        {
            reason = "";
            if (_state != null &&
                string.Equals(
                    (_state.GateBossId ?? "").Trim(),
                    BossIds.Dragon,
                    StringComparison.Ordinal))
            {
                reason = "Dragon is assigned to the gate";
                return true;
            }

            if (gateAssignmentManager != null &&
                gateAssignmentManager.IsBossRestingOrDown(BossIds.Dragon))
            {
                reason = "Dragon is resting at the gate";
                return true;
            }

            return false;
        }

        private void HandlePlayerTeleported()
        {
            CleanupRuntimePreserveTimers();
            followCamera?.SnapToTarget();
        }

        private bool IsPlayerClearlyAirborne()
        {
            if (_controller == null)
            {
                return false;
            }

            Vector3 rayOrigin = transform.position + Vector3.up * 0.5f;
            return !Physics.Raycast(
                rayOrigin,
                Vector3.down,
                out _,
                2.5f,
                Physics.DefaultRaycastLayers,
                QueryTriggerInteraction.Ignore);
        }

        private void CreateCalledDragonVisual()
        {
            DestroyDragonVisual();
            Vector3 visualPosition = _calledDragonPosition + calledVisualOffset;
            Quaternion visualRotation = Quaternion.Euler(0f, transform.eulerAngles.y, 0f);
            _dragonVisual = CreateDragonVisual(visualPosition, visualRotation, null);
        }

        private void AttachDragonVisualToPlayer()
        {
            if (_dragonVisual == null)
            {
                _dragonVisual = CreateDragonVisual(
                    transform.position + mountedVisualOffset,
                    transform.rotation,
                    transform);
            }

            if (_dragonVisual == null)
            {
                return;
            }

            _dragonVisual.transform.SetParent(transform, false);
            _dragonVisual.transform.localPosition = mountedVisualOffset;
            _dragonVisual.transform.localRotation = Quaternion.identity;
            _dragonVisual.transform.localScale = mountedVisualScale;
        }

        private void DetachDragonVisualToCalledPosition()
        {
            if (_dragonVisual == null)
            {
                return;
            }

            _dragonVisual.transform.SetParent(null, true);
            _dragonVisual.transform.SetPositionAndRotation(
                _calledDragonPosition + calledVisualOffset,
                Quaternion.Euler(0f, transform.eulerAngles.y, 0f));
            _dragonVisual.transform.localScale = mountedVisualScale;
        }

        private GameObject CreateDragonVisual(Vector3 position, Quaternion rotation, Transform parent)
        {
            GameObject visual = null;
            if (dragonVisualPrefab != null)
            {
                visual = Instantiate(dragonVisualPrefab, position, rotation, parent);
            }
            else if (bossSpawner != null &&
                     bossSpawner.TryCreateCapturedBossDisplay(BossIds.Dragon, parent, out GameObject display))
            {
                visual = display;
                visual.transform.SetPositionAndRotation(position, rotation);
            }
            else
            {
                visual = GameObject.CreatePrimitive(PrimitiveType.Cube);
                visual.transform.SetPositionAndRotation(position, rotation);
                visual.transform.SetParent(parent, true);
                Renderer fallbackRenderer = visual.GetComponent<Renderer>();
                if (fallbackRenderer != null)
                {
                    fallbackRenderer.material.color = new Color(0.62f, 0.14f, 0.1f);
                }
            }

            visual.name = "Dragon Runtime Visual";
            Collider[] colliders = visual.GetComponentsInChildren<Collider>(true);
            for (int i = 0; i < colliders.Length; i++)
            {
                Collider collider = colliders[i];
                if (collider == null)
                {
                    continue;
                }

                collider.enabled = false;
                DestroyRuntimeObject(collider);
            }

            MonoBehaviour[] behaviours = visual.GetComponentsInChildren<MonoBehaviour>(true);
            for (int i = 0; i < behaviours.Length; i++)
            {
                if (behaviours[i] != null)
                {
                    behaviours[i].enabled = false;
                }
            }

            visual.transform.localScale = mountedVisualScale;
            return visual;
        }

        private void DestroyDragonVisual()
        {
            if (_dragonVisual == null)
            {
                return;
            }

            DestroyRuntimeObject(_dragonVisual);
            _dragonVisual = null;
        }

        private void ResolveFireBurst()
        {
            EnsureFireBuffer();
            _fireTargets.Clear();
            _fireVampireTargets.Clear();

            Vector3 origin = transform.position;
            int hitCount = Physics.OverlapSphereNonAlloc(
                origin,
                fireRange,
                _fireOverlapHits,
                fireTargetMask,
                QueryTriggerInteraction.Ignore);

            Vector3 forward = transform.forward;
            forward.y = 0f;
            forward = forward.sqrMagnitude > 0.001f ? forward.normalized : Vector3.forward;
            Vector3 nearestTargetPoint = origin + forward * Mathf.Min(fireRange, 8f);
            float nearestDistanceSquared = float.PositiveInfinity;
            bool damagedAnyTarget = false;

            for (int i = 0; i < hitCount; i++)
            {
                Collider hit = _fireOverlapHits[i];
                if (hit == null)
                {
                    continue;
                }

                WildMonster monster = hit.GetComponentInParent<WildMonster>();
                if (monster != null)
                {
                    if (!_fireTargets.Add(monster))
                    {
                        continue;
                    }

                    if (!DragonFireRules.IsHostileTarget(monster.Data, monster.IsDead))
                    {
                        continue;
                    }

                    Vector3 monsterPosition = monster.transform.position;
                    float monsterDx = monsterPosition.x - origin.x;
                    float monsterDz = monsterPosition.z - origin.z;
                    float monsterDistanceSquared = monsterDx * monsterDx + monsterDz * monsterDz;
                    if (monsterDistanceSquared > fireRange * fireRange)
                    {
                        continue;
                    }

                    monster.TakeDamage(fireDamage);
                    damagedAnyTarget = true;
                    if (monsterDistanceSquared < nearestDistanceSquared)
                    {
                        nearestDistanceSquared = monsterDistanceSquared;
                        nearestTargetPoint = monsterPosition;
                    }

                    continue;
                }

                VampireRaider vampire = hit.GetComponentInParent<VampireRaider>();
                if (vampire == null ||
                    !vampire.IsAlive ||
                    !_fireVampireTargets.Add(vampire))
                {
                    continue;
                }

                Vector3 targetPosition = vampire.transform.position;
                float dx = targetPosition.x - origin.x;
                float dz = targetPosition.z - origin.z;
                float distanceSquared = dx * dx + dz * dz;
                if (distanceSquared > fireRange * fireRange)
                {
                    continue;
                }

                vampire.TakeDamage(fireDamage);
                damagedAnyTarget = true;
                if (distanceSquared < nearestDistanceSquared)
                {
                    nearestDistanceSquared = distanceSquared;
                    nearestTargetPoint = targetPosition;
                }
            }

            SpawnFireVisual(origin, nearestTargetPoint, damagedAnyTarget);
        }

        private void SpawnFireVisual(Vector3 origin, Vector3 targetPoint, bool hitTarget)
        {
            DestroyFireVisual();

            Vector3 direction = targetPoint - origin;
            direction.y = 0f;
            if (direction.sqrMagnitude < 0.001f)
            {
                direction = transform.forward;
                direction.y = 0f;
            }

            direction = direction.sqrMagnitude > 0.001f ? direction.normalized : Vector3.forward;
            float length = hitTarget ? Mathf.Clamp(Vector3.Distance(origin, targetPoint), 2f, fireRange) : Mathf.Min(6f, fireRange);
            Vector3 center = origin + direction * (length * 0.5f);
            center.y = origin.y + 0.15f;

            _fireVfx = GameObject.CreatePrimitive(PrimitiveType.Cube);
            _fireVfx.name = "Dragon Fire Burst";
            Collider collider = _fireVfx.GetComponent<Collider>();
            if (collider != null)
            {
                collider.enabled = false;
                DestroyRuntimeObject(collider);
            }

            _fireVfx.transform.position = center;
            _fireVfx.transform.rotation = Quaternion.LookRotation(direction, Vector3.up);
            _fireVfx.transform.localScale = new Vector3(0.35f, 0.35f, Mathf.Max(0.5f, length));
            Renderer fireRenderer = _fireVfx.GetComponent<Renderer>();
            if (fireRenderer != null)
            {
                _fireVfxMaterial = fireRenderer.material;
                _fireVfxMaterial.color = fireVisualColor;
            }

            _fireVfxRemaining = Mathf.Max(0.01f, fireVisualDuration);
        }

        private void UpdateFireVisual(float deltaTime)
        {
            if (_fireVfx == null)
            {
                return;
            }

            _fireVfxRemaining -= deltaTime;
            if (_fireVfxRemaining <= 0f)
            {
                DestroyFireVisual();
            }
        }

        private void DestroyFireVisual()
        {
            if (_fireVfx != null)
            {
                DestroyRuntimeObject(_fireVfx);
                _fireVfx = null;
            }

            if (_fireVfxMaterial != null)
            {
                DestroyRuntimeObject(_fireVfxMaterial);
                _fireVfxMaterial = null;
            }

            _fireVfxRemaining = 0f;
        }

        private void EnsureFireBuffer()
        {
            int bufferSize = Mathf.Max(4, fireOverlapBufferSize);
            if (_fireOverlapHits == null || _fireOverlapHits.Length != bufferSize)
            {
                _fireOverlapHits = new Collider[bufferSize];
            }
        }

        private void ShowFireRefusal()
        {
            if (_session.IsGliding)
            {
                ShowRefused("Dragon is gliding - cannot fire");
            }
            else if (_session.IsLockedOut)
            {
                ShowRefused($"Dragon is resting ({_session.LockoutRemaining:0.0}s)");
            }
            else if (_session.CooldownRemaining > 0f)
            {
                ShowRefused($"Dragon fire recharging ({_session.CooldownRemaining:0.0}s)");
            }
            else
            {
                ShowRefused("Not enough Dragon energy");
            }
        }

        private static void ShowRefused(string message)
        {
            Civilization.UI.PlayerVitalsHud.ShowRefusedAction(message);
        }

        private static void DestroyRuntimeObject(UnityEngine.Object value)
        {
            if (value == null)
            {
                return;
            }

            if (Application.isPlaying)
            {
                Destroy(value);
            }
            else
            {
                DestroyImmediate(value);
            }
        }
    }
}
