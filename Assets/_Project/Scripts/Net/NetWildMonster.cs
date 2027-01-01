using System.Collections.Generic;
using UnityEngine;
using Unity.Collections;
using Unity.Netcode;
using Civilization.Clan;
using Civilization.Monsters;
using Civilization.World;

namespace Civilization.Net
{
    /// <summary>
    /// Server-run wild monster that replicates its species, health and transform to every peer,
    /// including late joiners. Only the server simulates roaming, chasing, attacking and drops.
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(NetworkObject))]
    public sealed class NetWildMonster : NetworkBehaviour
    {
        private const string CubeVisualName = "VisualCube";
        private const string SphereVisualName = "VisualSphere";
        private const float MaxSpawnTargetAttempts = 12f;
        private const float ReachedTargetSqr = 0.01f;
        private const float CaptureThreshold = 0.35f;
        private const float HabitatSampleSpacing = 0.5f;
        private const float BossVisualScale = 5f;
        private const float BossAttackRange = 6f;
        private const float BossAttackInterval = 2.5f;
        private const float BossAggroRange = 25f;
        private const float BossLeashRange = 40f;
        private const float BossChaseSpeed = 6f;
        private const float GateDefenseRangeFromPost = 15f;
        private const float GateDefenseAttackDamage = 80f;
        private const float GateDefenseAttackInterval = 3f;
        private const float GateDefenseAttackDistance = 5f;
        private const float GateDefenseMoveSpeed = 6f;
        private const float GateDefenseFlightHeight = 4f;
        private const float GateDefenseHealFractionPerSecond = 0.05f;
        private const float GateDefenseHealDelaySeconds = 10f;
        private const float GateGuardDownSeconds = 10f;
        private const float GateBossDownSeconds = 300f;
        private const float GateDefenseBaseMaxHp = 500f;
        private const float DogDefenderAttackDamage = 5f;
        private const float DogDefenderAttackInterval = 1.5f;

        private enum BossState
        {
            Idle,
            Chasing,
            Returning
        }

        private enum GateDefenseMode
        {
            Idle,
            Chasing,
            Returning
        }

        public readonly struct WallSegment2D
        {
            public WallSegment2D(Vector2 start, Vector2 end)
            {
                Start = start;
                End = end;
            }

            public Vector2 Start { get; }
            public Vector2 End { get; }
        }

        private readonly NetworkVariable<int> _species = new NetworkVariable<int>(
            (int)MonsterSpecies.Dog,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server);

        private readonly NetworkVariable<float> _hp = new NetworkVariable<float>(
            NetCombatRules.DefaultMaxHp,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server);

        private readonly NetworkVariable<float> _maxHp = new NetworkVariable<float>(
            NetCombatRules.DefaultMaxHp,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server);

        private readonly NetworkVariable<bool> _isBoss = new NetworkVariable<bool>(
            false,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server);

        private readonly NetworkVariable<FixedString64Bytes> _bossId =
            new NetworkVariable<FixedString64Bytes>(
                default,
                NetworkVariableReadPermission.Everyone,
                NetworkVariableWritePermission.Server);

        private readonly NetworkVariable<FixedString64Bytes> _bossDisplayName =
            new NetworkVariable<FixedString64Bytes>(
                default,
                NetworkVariableReadPermission.Everyone,
                NetworkVariableWritePermission.Server);

        private readonly NetworkVariable<bool> _isGateDisplay = new NetworkVariable<bool>(
            false,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server);

        private readonly NetworkVariable<Vector3> _gateDisplayPosition =
            new NetworkVariable<Vector3>(
                default,
                NetworkVariableReadPermission.Everyone,
                NetworkVariableWritePermission.Server);

        private readonly NetworkVariable<Quaternion> _gateDisplayRotation =
            new NetworkVariable<Quaternion>(
                Quaternion.identity,
                NetworkVariableReadPermission.Everyone,
                NetworkVariableWritePermission.Server);

        private readonly NetworkVariable<Vector3> _gateDisplayScale =
            new NetworkVariable<Vector3>(
                Vector3.one,
                NetworkVariableReadPermission.Everyone,
                NetworkVariableWritePermission.Server);

        private readonly NetworkVariable<bool> _gateDefenseActive = new NetworkVariable<bool>(
            false,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server);

        private readonly NetworkVariable<ulong> _gateDefenseOwnerClientId =
            new NetworkVariable<ulong>(
                0UL,
                NetworkVariableReadPermission.Everyone,
                NetworkVariableWritePermission.Server);

        private readonly NetworkVariable<int> _gateDefenseState = new NetworkVariable<int>(
            0,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server);

        private bool _configuredIsBoss;
        private bool _configuredGateDisplay;
        private BossDefinition _configuredBoss;
        private string _configuredBossId = string.Empty;
        private string _configuredBossDisplayName = string.Empty;
        private float _bossAttackTimer;
        private MonsterSpecies _configuredSpecies = MonsterSpecies.Dog;
        private float _configuredMaxHp = NetCombatRules.DefaultMaxHp;
        private float _configuredRoamingRadius = NetCombatRules.DefaultRoamingRadius;
        private float _configuredAttackDamage = NetCombatRules.DogAttackDamage;
        private float _configuredWindUpSeconds = NetCombatRules.DogWindUpSeconds;
        private float _configuredAttackRange = NetCombatRules.DogAttackRange;
        private float _configuredChaseRange = NetCombatRules.DogChaseRange;
        private float _configuredGiveUpRange = NetCombatRules.DogGiveUpRange;
        private float _configuredChaseSpeedMultiplier = NetCombatRules.DogChaseSpeedMultiplier;
        private float _configuredAttackCooldownSeconds = NetCombatRules.DogAttackCooldownSeconds;
        private BossState _bossState = BossState.Idle;
        private Bounds _playfieldBounds;
        private bool _hasPlayfieldBounds;

        private Vector3 _spawnPosition;
        private Vector3 _targetPosition;
        private float _groundY;
        private float _pauseTimer;
        private float _fleeTimer;
        private bool _isFleeing;
        private bool _isDead;
        private bool _isCaptured;
        private Vector3 _fleeFromPosition;
        private bool _isWindingUp;
        private float _windUpRemaining;
        private float _attackCooldownRemaining;
        private NetPlayerCombat _target;
        private NetNpc _defenderGuardTarget;
        private NetWildMonster _defenderDragonTarget;
        private HexGridManager _habitatGrid;
        private NetLandManager _landManager;
        private GateDefenseSession _gateDefenseSession;
        private DefenderHandle _gateDefenseHandle;
        private GateDefenseMode _gateDefenseMode = GateDefenseMode.Idle;
        private NetPlayerCombat _gateTargetPlayer;
        private NetWildMonster _gateTargetMonster;
        private NetVampireRaider _gateTargetVampire;
        private float _gateAttackCooldownRemaining;
        private Vector3 _gatePostPosition;
        private Quaternion _gatePostRotation = Quaternion.identity;
        private Vector3 _gatePostScale = Vector3.one;
        private bool _hasForestHabitat;

        private Renderer _cubeRenderer;
        private Renderer _sphereRenderer;
        private Material _cubeMaterial;
        private Material _sphereMaterial;
        private Renderer _fallbackRenderer;

        public MonsterSpecies Species => (MonsterSpecies)_species.Value;
        public float CurrentHp => _hp.Value;
        public float MaxHp => _maxHp.Value;
        public bool IsAlive => IsSpawned && !_isDead && !_isCaptured && _hp.Value > 0f;
        public bool IsBoss => _isBoss.Value || _configuredIsBoss;
        public string BossId => !string.IsNullOrEmpty(_configuredBossId)
            ? _configuredBossId
            : _bossId.Value.ToString();
        public string BossDisplayName => !string.IsNullOrEmpty(_configuredBossDisplayName)
            ? _configuredBossDisplayName
            : _bossDisplayName.Value.ToString();
        public BossDefinition BossDefinition => _configuredBoss;
        public bool IsGateDisplay => _isGateDisplay.Value || _configuredGateDisplay;
        public bool IsGateDefender => IsGateDisplay && _gateDefenseActive.Value;
        public ulong GateDefenseOwnerClientId => _gateDefenseOwnerClientId.Value;
        public float GateDefenseHp => _hp.Value;
        public float GateDefenseMaxHp => _maxHp.Value;
        public string GateDefenseStateDisplay
        {
            get
            {
                switch (_gateDefenseState.Value)
                {
                    case 1:
                        return "Chasing";
                    case 2:
                        return "Returning";
                    case 3:
                        return "Down";
                    default:
                        return "Idle";
                }
            }
        }

        public event System.Action<NetWildMonster> Lost;
        public event System.Action<NetWildMonster> Defeated;

        public bool CanBeCaptured =>
            IsServer &&
            IsSpawned &&
            !IsBoss &&
            !_isDead &&
            !_isCaptured &&
            Species != MonsterSpecies.Horse &&
            _maxHp.Value > 0f &&
            (double)_hp.Value / _maxHp.Value <= (double)CaptureThreshold;

        public float BossCaptureThreshold => _configuredBoss != null
            ? Mathf.Clamp01(_configuredBoss.CaptureThreshold)
            : CaptureThreshold;

        public bool CanBeBossCaptured()
        {
            if (!IsServer ||
                !IsSpawned ||
                !IsBoss ||
                _isDead ||
                _isCaptured ||
                _maxHp.Value <= 0f ||
                _hp.Value <= 0f)
            {
                return false;
            }

            double ratio = (double)_hp.Value / _maxHp.Value;
            return ratio < (double)BossCaptureThreshold;
        }

        public bool IsHorseCapturable(float hpThreshold)
        {
            if (!IsServer ||
                !IsSpawned ||
                IsBoss ||
                _isDead ||
                _isCaptured ||
                Species != MonsterSpecies.Horse ||
                _maxHp.Value <= 0f ||
                _hp.Value <= 0f)
            {
                return false;
            }

            double ratio = (double)_hp.Value / _maxHp.Value;
            return ratio < (double)Mathf.Clamp01(hpThreshold);
        }

        /// <summary>
        /// Server-only horse capture roll. A failed roll kills the horse and notifies the spawner.
        /// </summary>
        public bool TryCaptureHorse(float hpThreshold, float successChance)
        {
            if (!IsHorseCapturable(hpThreshold))
            {
                return false;
            }

            float chance = Mathf.Clamp01(successChance);
            bool captured = chance >= 1f ||
                            (chance > 0f && UnityEngine.Random.value < chance);
            if (!captured)
            {
                _hp.Value = 0f;
                _isDead = true;
                _isFleeing = false;
                _isWindingUp = false;
                _target = null;
                ClearDefenderTarget();
                Lost?.Invoke(this);
                if (NetworkObject != null && NetworkObject.IsSpawned)
                {
                    NetworkObject.Despawn(true);
                }

                return false;
            }

            _isCaptured = true;
            _isFleeing = false;
            _isWindingUp = false;
            _target = null;
            ClearDefenderTarget();
            if (NetworkObject != null && NetworkObject.IsSpawned)
            {
                NetworkObject.Despawn(true);
            }

            return true;
        }

        /// <summary>
        /// Server-only capture entry point. Removes the monster immediately so no other player can capture it.
        /// </summary>
        public bool TryCapture()
        {
            if (IsBoss || !CanBeCaptured)
            {
                return false;
            }

            _isCaptured = true;
            _isFleeing = false;
            _isWindingUp = false;
            _target = null;
            ClearDefenderTarget();
            if (NetworkObject != null && NetworkObject.IsSpawned)
            {
                NetworkObject.Despawn(true);
            }

            return true;
        }

        /// <summary>
        /// Server-only boss capture entry point. Removes the boss immediately so no other player can capture it.
        /// </summary>
        public bool TryCaptureBoss()
        {
            if (!CanBeBossCaptured())
            {
                return false;
            }

            _isCaptured = true;
            _isFleeing = false;
            _isWindingUp = false;
            _target = null;
            ClearDefenderTarget();
            _bossAttackTimer = 0f;
            _bossState = BossState.Idle;
            if (NetworkObject != null && NetworkObject.IsSpawned)
            {
                NetworkObject.Despawn(true);
            }

            return true;
        }

        private void Awake()
        {
            CacheVisuals();
        }

        /// <summary>
        /// Server-only configuration called after instantiation and before NetworkObject.Spawn().
        /// </summary>
        public void Configure(
            MonsterSpecies species,
            float maxHp,
            float roamingRadius,
            Bounds playfieldBounds,
            float attackDamage,
            float windUpSeconds,
            float attackRange,
            float chaseRange,
            float giveUpRange,
            float chaseSpeedMultiplier,
            float attackCooldownSeconds)
        {
            _configuredSpecies = species;
            _configuredMaxHp = Mathf.Max(0.01f, maxHp);
            _configuredRoamingRadius = Mathf.Max(0f, roamingRadius);
            _configuredAttackDamage = Mathf.Max(0f, attackDamage);
            _configuredWindUpSeconds = Mathf.Max(0.01f, windUpSeconds);
            _configuredAttackRange = Mathf.Max(0f, attackRange);
            _configuredChaseRange = Mathf.Max(0f, chaseRange);
            _configuredGiveUpRange = Mathf.Max(_configuredChaseRange, giveUpRange);
            _configuredChaseSpeedMultiplier = Mathf.Max(0f, chaseSpeedMultiplier);
            _configuredAttackCooldownSeconds = Mathf.Max(0f, attackCooldownSeconds);
            _playfieldBounds = playfieldBounds;
            _hasPlayfieldBounds =
                playfieldBounds.size.x > NetCombatRules.BoundaryPadding * 2f &&
                playfieldBounds.size.z > NetCombatRules.BoundaryPadding * 2f;
        }

        /// <summary>
        /// Server-only configuration for an aggressive BossDefinition-driven boss.
        /// </summary>
        public void ConfigureBoss(BossDefinition definition)
        {
            if (definition == null)
            {
                throw new System.ArgumentNullException(nameof(definition));
            }

            _configuredIsBoss = true;
            _configuredBoss = definition;
            _configuredBossId = string.IsNullOrWhiteSpace(definition.Id)
                ? "boss"
                : definition.Id.Trim();
            _configuredBossDisplayName = string.IsNullOrWhiteSpace(definition.DisplayName)
                ? _configuredBossId
                : definition.DisplayName.Trim();
            _configuredSpecies = MonsterSpecies.Dog;
            _configuredMaxHp = Mathf.Max(0.01f, definition.MaxHp);
            _configuredRoamingRadius = 0f;
            _configuredAttackDamage = Mathf.Max(0f, definition.AttackDamage);
            _configuredWindUpSeconds = 0.01f;
            _configuredAttackRange = BossAttackRange;
            _configuredChaseRange = BossAggroRange;
            _configuredGiveUpRange = BossLeashRange;
            _configuredChaseSpeedMultiplier = 1f;
            _configuredAttackCooldownSeconds = BossAttackInterval;
            _hasPlayfieldBounds = false;
        }

        /// <summary>
        /// Server-only configuration for a passive captured boss displayed at a gate.
        /// </summary>
        public void ConfigureGateBoss(BossDefinition definition)
        {
            ConfigureBoss(definition);
            _configuredGateDisplay = true;
            DisableGateDisplayColliders();
        }

        /// <summary>
        /// Server-only activation of the assigned gate defender rules for this gate boss.
        /// </summary>
        public void ServerConfigureGateDefense(ulong ownerClientId)
        {
            if (!IsServer || !IsSpawned || !IsGateDisplay)
            {
                return;
            }

            if (_gateDefenseActive.Value && _gateDefenseOwnerClientId.Value == ownerClientId)
            {
                return;
            }

            _gateDefenseOwnerClientId.Value = ownerClientId;
            _gateDefenseActive.Value = true;
            _gatePostPosition = transform.position;
            _gatePostRotation = transform.rotation;
            _gatePostScale = transform.localScale;
            InitializeGateDefenseSession();
            _gateAttackCooldownRemaining = 0f;
            ClearGateTarget();
            ApplyGateDefensePostPose();
            PublishGateDefenseSnapshot();
        }

        /// <summary>
        /// Server-only check for whether a player may damage this defender.
        /// </summary>
        public bool ServerCanBeAttackedBy(ulong attackerClientId)
        {
            return IsServer &&
                   IsSpawned &&
                   IsGateDefender &&
                   IsAlive &&
                   attackerClientId != _gateDefenseOwnerClientId.Value;
        }

        /// <summary>
        /// Server-only: returns the defender handle and position for a vampire raider target.
        /// </summary>
        public bool ServerTryGetVampireDefender(out DefenderHandle handle, out Vector3 position)
        {
            handle = default;
            position = transform.position;
            if (!IsServer || !IsSpawned || !IsGateDefender || !IsAlive)
            {
                return false;
            }

            if (_gateDefenseSession == null)
            {
                InitializeGateDefenseSession();
            }

            if (_gateDefenseSession == null || _gateDefenseSession.IsDown(_gateDefenseHandle))
            {
                return false;
            }

            handle = _gateDefenseHandle;
            return true;
        }

        /// <summary>
        /// Server-only: applies vampire raider damage to this gate defender.
        /// </summary>
        public bool ServerApplyVampireDamage(float amount)
        {
            if (!IsServer || !IsSpawned || !IsGateDefender || !IsAlive ||
                amount <= 0f || float.IsNaN(amount) || float.IsInfinity(amount))
            {
                return false;
            }

            if (_gateDefenseSession == null)
            {
                InitializeGateDefenseSession();
            }

            if (_gateDefenseSession == null || _gateDefenseSession.IsDown(_gateDefenseHandle))
            {
                return false;
            }

            TakeDamage(amount, _gateDefenseOwnerClientId.Value);
            return true;
        }

        /// <summary>
        /// Server-only gate display pose; replicated to every client and late joiner.
        /// </summary>
        public void ServerSetGatePose(Vector3 position, Quaternion rotation, float scale)
        {
            if (!IsServer || !IsGateDisplay)
            {
                return;
            }

            _gatePostPosition = position;
            _gatePostRotation = rotation;
            _gatePostScale = Vector3.one * Mathf.Max(0.0001f, scale);
            _gateDisplayPosition.Value = position;
            _gateDisplayRotation.Value = rotation;
            _gateDisplayScale.Value = _gatePostScale;
            ApplyGatePose();
        }

        /// <summary>
        /// Returns the visual bounds in this gate display's local space.
        /// </summary>
        public bool TryGetGateLocalBounds(out Bounds localBounds)
        {
            localBounds = default;
            Renderer[] renderers = GetComponentsInChildren<Renderer>(false);
            Matrix4x4 worldToLocal = transform.worldToLocalMatrix;
            bool hasBounds = false;
            for (int i = 0; i < renderers.Length; i++)
            {
                Renderer renderer = renderers[i];
                if (renderer == null ||
                    !renderer.enabled ||
                    !renderer.gameObject.activeInHierarchy)
                {
                    continue;
                }

                if (!GateAssignmentRules.TryTransformBounds(
                        worldToLocal,
                        renderer.bounds,
                        out Bounds rendererBounds))
                {
                    continue;
                }

                if (!hasBounds)
                {
                    localBounds = rendererBounds;
                    hasBounds = true;
                }
                else
                {
                    localBounds.Encapsulate(rendererBounds);
                }
            }

            return hasBounds;
        }

        private void ApplyGatePose()
        {
            if (!IsGateDisplay)
            {
                return;
            }

            transform.SetPositionAndRotation(
                _gateDisplayPosition.Value,
                _gateDisplayRotation.Value);
            transform.localScale = _gateDisplayScale.Value;
        }

        private void HandleGatePoseChanged(Vector3 previous, Vector3 current)
        {
            ApplyGatePose();
        }

        private void HandleGateRotationChanged(Quaternion previous, Quaternion current)
        {
            ApplyGatePose();
        }

        private void HandleGateDisplayChanged(bool previous, bool current)
        {
            if (current)
            {
                DisableGateDisplayColliders();
                ApplyGatePose();
            }
        }

        private void DisableGateDisplayColliders()
        {
            Collider[] colliders = GetComponentsInChildren<Collider>(true);
            for (int i = 0; i < colliders.Length; i++)
            {
                if (colliders[i] != null)
                {
                    colliders[i].enabled = false;
                }
            }
        }

        /// <summary>
        /// Server-only configuration that confines this monster to unowned Forest traversal and walls.
        /// </summary>
        public void ConfigureHorseHabitat(HexGridManager gridManager, NetLandManager landManager)
        {
            _habitatGrid = gridManager;
            _landManager = landManager;
            _hasForestHabitat = gridManager != null;
        }

        public override void OnNetworkSpawn()
        {
            _species.OnValueChanged += HandleSpeciesChanged;
            _hp.OnValueChanged += HandleHpChanged;
            _isBoss.OnValueChanged += HandleBossChanged;
            _isGateDisplay.OnValueChanged += HandleGateDisplayChanged;
            _gateDisplayPosition.OnValueChanged += HandleGatePoseChanged;
            _gateDisplayRotation.OnValueChanged += HandleGateRotationChanged;
            _gateDisplayScale.OnValueChanged += HandleGatePoseChanged;

            if (IsServer)
            {
                if (_landManager == null)
                {
                    _landManager = FindAnyObjectByType<NetLandManager>();
                }

                _isBoss.Value = _configuredIsBoss;
                if (_configuredGateDisplay)
                {
                    _gateDisplayPosition.Value = transform.position;
                    _gateDisplayRotation.Value = transform.rotation;
                    _gateDisplayScale.Value = transform.localScale;
                }

                _isGateDisplay.Value = _configuredGateDisplay;
                if (_configuredGateDisplay)
                {
                    _gatePostPosition = transform.position;
                    _gatePostRotation = transform.rotation;
                    _gatePostScale = transform.localScale;
                }

                if (_configuredIsBoss)
                {
                    _bossId.Value = new FixedString64Bytes(_configuredBossId ?? string.Empty);
                    _bossDisplayName.Value = new FixedString64Bytes(_configuredBossDisplayName ?? string.Empty);
                }

                _species.Value = (int)_configuredSpecies;
                _maxHp.Value = _configuredMaxHp;
                _hp.Value = _configuredMaxHp;
                _groundY = transform.position.y;
                if (_configuredIsBoss)
                {
                    _spawnPosition = transform.position;
                    _targetPosition = _spawnPosition;
                    _bossAttackTimer = 0f;
                    _bossState = BossState.Idle;
                    _target = null;
                }
                else
                {
                    _spawnPosition = ClampToPlayfield(transform.position);
                    _spawnPosition.y = _groundY;
                    transform.position = _spawnPosition;
                    _targetPosition = ChooseRoamTarget();
                }
            }

            ApplyPresentation();
            if (IsGateDisplay)
            {
                DisableGateDisplayColliders();
                ApplyGatePose();
            }
        }

        public override void OnNetworkDespawn()
        {
            _species.OnValueChanged -= HandleSpeciesChanged;
            _hp.OnValueChanged -= HandleHpChanged;
            _isBoss.OnValueChanged -= HandleBossChanged;
            _isGateDisplay.OnValueChanged -= HandleGateDisplayChanged;
            _gateDisplayPosition.OnValueChanged -= HandleGatePoseChanged;
            _gateDisplayRotation.OnValueChanged -= HandleGateRotationChanged;
            _gateDisplayScale.OnValueChanged -= HandleGatePoseChanged;
        }

        public override void OnDestroy()
        {
            if (_cubeMaterial != null)
            {
                Destroy(_cubeMaterial);
            }

            if (_sphereMaterial != null)
            {
                Destroy(_sphereMaterial);
            }

            base.OnDestroy();
        }

        private void Update()
        {
            if (!IsServer || !IsSpawned)
            {
                return;
            }

            float deltaTime = Time.deltaTime;
            if (IsGateDisplay)
            {
                if (IsGateDefender)
                {
                    UpdateGateDefense(deltaTime);
                }

                return;
            }

            if (!IsAlive)
            {
                return;
            }

            if (IsBoss)
            {
                UpdateBossCombat(deltaTime);
                return;
            }

            if (_isFleeing)
            {
                _fleeTimer -= deltaTime;
                if (_fleeTimer <= 0f)
                {
                    _isFleeing = false;
                    _targetPosition = ChooseRoamTarget();
                    _pauseTimer = Random.Range(0.35f, 1.25f);
                }
            }

            if (!_isFleeing &&
                _configuredSpecies == MonsterSpecies.Dog &&
                !IsBelowFleeThreshold() &&
                UpdateDogCombat(deltaTime))
            {
                return;
            }

            if (!_isFleeing && _pauseTimer > 0f)
            {
                _pauseTimer -= deltaTime;
                return;
            }

            float speed = NetCombatRules.WildMoveSpeed *
                          (_isFleeing ? NetCombatRules.FleeSpeedMultiplier : 1f);
            Vector3 nextPosition = ClampToPlayfield(Vector3.MoveTowards(
                transform.position,
                _targetPosition,
                speed * deltaTime));
            if (!IsPathAllowed(transform.position, nextPosition))
            {
                _targetPosition = _isFleeing ? ChooseFleeTargetPosition() : ChooseRoamTarget();
                return;
            }

            Vector3 displacement = nextPosition - transform.position;
            transform.position = nextPosition;
            if (displacement.sqrMagnitude > 0.000001f)
            {
                transform.rotation = Quaternion.LookRotation(displacement);
            }

            if ((transform.position - _targetPosition).sqrMagnitude <= ReachedTargetSqr)
            {
                if (_isFleeing)
                {
                    _targetPosition = ChooseFleeTargetPosition();
                }
                else
                {
                    _pauseTimer = Random.Range(0.35f, 1.25f);
                    _targetPosition = ChooseRoamTarget();
                }
            }
        }

        /// <summary>
        /// Server-only damage entry point. The killer receives the monster's drop in their bag.
        /// </summary>
        public void TakeDamage(float amount, ulong killerClientId)
        {
            if (!IsServer || !IsSpawned || _isDead || amount <= 0f ||
                float.IsNaN(amount) || float.IsInfinity(amount))
            {
                return;
            }

            if (IsGateDefender)
            {
                ApplyGateDefenseDamage(amount);
                return;
            }

            if (IsGateDisplay)
            {
                return;
            }

            float remaining = Mathf.Max(0f, _hp.Value - amount);
            _hp.Value = remaining;
            if (IsBoss)
            {
                if (remaining <= 0f)
                {
                    DieBoss();
                }

                return;
            }

            if (remaining <= 0f)
            {
                Die(killerClientId);
                return;
            }

            _pauseTimer = 0f;
            if (_configuredSpecies != MonsterSpecies.Dog || IsBelowFleeThreshold())
            {
                StartFleeing(killerClientId);
            }
            else
            {
                _isWindingUp = false;
                _windUpRemaining = 0f;
            }
        }

        public void TakeDamageFromDefender(float amount, ulong killerClientId, NetNpc guard)
        {
            bool canRetaliate = CanRetaliateAgainstDefender(amount);
            TakeDamage(amount, killerClientId);
            if (canRetaliate && CanContinueDogRetaliation())
            {
                RegisterDefenderAttacker(guard, null);
            }
        }

        public void TakeDamageFromDefender(float amount, ulong killerClientId, NetWildMonster gateDragon)
        {
            bool canRetaliate = CanRetaliateAgainstDefender(amount);
            TakeDamage(amount, killerClientId);
            if (canRetaliate && CanContinueDogRetaliation())
            {
                RegisterDefenderAttacker(null, gateDragon);
            }
        }

        private bool CanRetaliateAgainstDefender(float amount)
        {
            return IsServer &&
                   IsSpawned &&
                   !_isDead &&
                   !_isCaptured &&
                   !_isFleeing &&
                   amount > 0f &&
                   !float.IsNaN(amount) &&
                   !float.IsInfinity(amount) &&
                   _configuredSpecies == MonsterSpecies.Dog &&
                   !IsBoss &&
                   !IsGateDisplay &&
                   _hp.Value > 0f &&
                   !IsBelowFleeThreshold();
        }

        private bool CanContinueDogRetaliation()
        {
            return !_isDead &&
                   !_isFleeing &&
                   _hp.Value > 0f &&
                   _configuredSpecies == MonsterSpecies.Dog &&
                   !IsBelowFleeThreshold();
        }

        private bool IsBelowFleeThreshold()
        {
            return _configuredSpecies == MonsterSpecies.Dog &&
                   _maxHp.Value > 0f &&
                   _hp.Value / _maxHp.Value <= NetCombatRules.DogFleeThreshold;
        }

        private void Die(ulong killerClientId)
        {
            if (_isDead)
            {
                return;
            }

            _isDead = true;
            _isFleeing = false;
            _isWindingUp = false;
            _target = null;
            ClearDefenderTarget();
            if (_configuredSpecies == MonsterSpecies.Horse)
            {
                Lost?.Invoke(this);
            }
            else
            {
                AwardDrop(killerClientId);
            }

            if (NetworkObject != null && NetworkObject.IsSpawned)
            {
                NetworkObject.Despawn(true);
            }
        }

        private void DieBoss()
        {
            if (_isDead)
            {
                return;
            }

            _isDead = true;
            _isFleeing = false;
            _isWindingUp = false;
            _target = null;
            _bossAttackTimer = 0f;
            _bossState = BossState.Idle;
            Defeated?.Invoke(this);
            if (NetworkObject != null && NetworkObject.IsSpawned)
            {
                NetworkObject.Despawn(true);
            }
        }

        private void UpdateBossCombat(float deltaTime)
        {
            Vector3 home = new Vector3(_spawnPosition.x, _groundY, _spawnPosition.z);
            if (_bossState == BossState.Returning)
            {
                UpdateBossReturning(home, deltaTime);
                return;
            }

            if (FlatDistance(transform.position, home) > BossLeashRange)
            {
                BeginBossReturn();
                return;
            }

            NetPlayerCombat nearest = FindNearestLivingPlayer(BossAggroRange, out _);
            if (nearest == null)
            {
                _target = null;
                _bossState = BossState.Idle;
                _bossAttackTimer = 0f;
                return;
            }

            if (!ReferenceEquals(_target, nearest))
            {
                _target = nearest;
                _bossAttackTimer = 0f;
            }

            _bossState = BossState.Chasing;
            Vector3 targetPosition = _target.transform.position;
            float distance = FlatDistance(transform.position, targetPosition);
            bool blockedByWall = IsMovementBlockedByWall(transform.position, targetPosition);
            FaceTarget(targetPosition);

            if (distance <= BossAttackRange)
            {
                if (blockedByWall)
                {
                    _bossAttackTimer = 0f;
                    return;
                }

                _bossAttackTimer += deltaTime;
                if (_bossAttackTimer >= BossAttackInterval)
                {
                    _bossAttackTimer = 0f;
                    if (_target != null &&
                        _target.IsAlive &&
                        FlatDistance(transform.position, _target.transform.position) <= BossAttackRange &&
                        !IsMovementBlockedByWall(transform.position, _target.transform.position))
                    {
                        _target.ApplyDamage(_configuredAttackDamage);
                    }
                }

                return;
            }

            _bossAttackTimer = 0f;
            if (deltaTime <= 0f)
            {
                return;
            }

            Vector3 chaseTarget = new Vector3(targetPosition.x, _groundY, targetPosition.z);
            Vector3 nextPosition = Vector3.MoveTowards(
                transform.position,
                chaseTarget,
                BossChaseSpeed * deltaTime);
            nextPosition.y = _groundY;
            if (IsMovementBlockedByWall(transform.position, nextPosition))
            {
                return;
            }

            Vector3 displacement = nextPosition - transform.position;
            transform.position = nextPosition;
            if (displacement.sqrMagnitude > 0.000001f)
            {
                transform.rotation = Quaternion.LookRotation(displacement);
            }
        }

        private void BeginBossReturn()
        {
            _bossState = BossState.Returning;
            _target = null;
            _bossAttackTimer = 0f;
            _isWindingUp = false;
            _windUpRemaining = 0f;
        }

        private void UpdateBossReturning(Vector3 home, float deltaTime)
        {
            Vector3 position = transform.position;
            float step = BossChaseSpeed * deltaTime;
            float distance = FlatDistance(position, home);
            if (distance <= Mathf.Max(0.05f, step))
            {
                if (IsMovementBlockedByWall(position, home))
                {
                    return;
                }

                Vector3 displacement = home - position;
                displacement.y = 0f;
                transform.position = home;
                if (displacement.sqrMagnitude > 0.000001f)
                {
                    transform.rotation = Quaternion.LookRotation(displacement);
                }

                _target = null;
                _bossState = BossState.Idle;
                _bossAttackTimer = 0f;
                if (_hp.Value < _maxHp.Value)
                {
                    _hp.Value = _maxHp.Value;
                }

                return;
            }

            if (step <= 0f)
            {
                return;
            }

            Vector3 nextPosition = Vector3.MoveTowards(position, home, step);
            nextPosition.y = _groundY;
            if (IsMovementBlockedByWall(position, nextPosition))
            {
                return;
            }

            Vector3 movement = nextPosition - position;
            transform.position = nextPosition;
            if (movement.sqrMagnitude > 0.000001f)
            {
                transform.rotation = Quaternion.LookRotation(movement);
            }
        }

        private void InitializeGateDefenseSession()
        {
            _gateDefenseHandle = DefenderHandle.ForBoss(BossId);
            _gateDefenseSession = new GateDefenseSession(
                GateDefenseHealFractionPerSecond,
                GateDefenseHealDelaySeconds,
                GateGuardDownSeconds,
                GateBossDownSeconds);
            float scaledMaxHp = ClanCombatScaling.ScaleDefenderHealth(
                GateDefenseBaseMaxHp,
                GetGateOwnerClanLevel());
            _gateDefenseSession.RegisterOrUpdateMaxHp(_gateDefenseHandle, scaledMaxHp);
            _gateDefenseMode = GateDefenseMode.Idle;
        }

        private void SyncGateDefenseMaxHp()
        {
            if (_gateDefenseSession == null)
            {
                return;
            }

            float scaledMaxHp = ClanCombatScaling.ScaleDefenderHealth(
                GateDefenseBaseMaxHp,
                GetGateOwnerClanLevel());
            _gateDefenseSession.SetMaxHp(_gateDefenseHandle, scaledMaxHp);
        }

        private int GetGateOwnerClanLevel()
        {
            NetPlayerCombat owner = FindGateOwnerPlayer();
            return owner != null
                ? owner.ClanLevel
                : ClanCombatScaling.MinClanLevel;
        }

        private NetPlayerCombat FindGateOwnerPlayer()
        {
            ulong ownerClientId = _gateDefenseOwnerClientId.Value;
            NetworkManager manager = NetworkManager.Singleton;
            if (manager != null &&
                manager.ConnectedClients.TryGetValue(ownerClientId, out NetworkClient client) &&
                client != null &&
                client.PlayerObject != null)
            {
                NetPlayerCombat owner = client.PlayerObject.GetComponent<NetPlayerCombat>();
                if (owner != null)
                {
                    return owner;
                }
            }

            NetPlayerCombat[] players = FindObjectsByType<NetPlayerCombat>(FindObjectsInactive.Exclude);
            for (int i = 0; i < players.Length; i++)
            {
                NetPlayerCombat player = players[i];
                if (player != null && player.IsSpawned && player.OwnerClientId == ownerClientId)
                {
                    return player;
                }
            }

            return null;
        }

        private void PublishGateDefenseSnapshot()
        {
            if (_gateDefenseSession == null ||
                !_gateDefenseSession.TryGetHealth(_gateDefenseHandle, out GateDefenseSession.HealthSnapshot snapshot))
            {
                return;
            }

            if (!Mathf.Approximately(_maxHp.Value, snapshot.MaxHp))
            {
                _maxHp.Value = snapshot.MaxHp;
            }

            if (!Mathf.Approximately(_hp.Value, snapshot.CurrentHp))
            {
                _hp.Value = snapshot.CurrentHp;
            }

            int state = snapshot.IsDown
                ? 3
                : (int)_gateDefenseMode;
            if (_gateDefenseState.Value != state)
            {
                _gateDefenseState.Value = state;
            }
        }

        private void ApplyGateDefenseDamage(float amount)
        {
            if (_gateDefenseSession == null)
            {
                InitializeGateDefenseSession();
            }

            if (_gateDefenseSession == null)
            {
                return;
            }

            GateDefenseSession.DamageResult result =
                _gateDefenseSession.ApplyDamage(_gateDefenseHandle, amount);
            if (!result.Applied)
            {
                return;
            }

            if (result.KnockedOut)
            {
                NotifyGateKnockedOut();
            }

            PublishGateDefenseSnapshot();
        }

        private void NotifyGateKnockedOut()
        {
            _gateAttackCooldownRemaining = 0f;
            if (_gateDefenseMode == GateDefenseMode.Chasing)
            {
                BeginGateReturn();
            }
            else if (_gateDefenseMode == GateDefenseMode.Idle)
            {
                ClearGateTarget();
                ApplyGateDefensePostPose();
            }
        }

        private void UpdateGateDefense(float deltaTime)
        {
            if (_gateDefenseSession == null)
            {
                InitializeGateDefenseSession();
            }

            if (_gateDefenseSession == null)
            {
                return;
            }

            SyncGateDefenseMaxHp();
            if (deltaTime > 0f)
            {
                _gateDefenseSession.Tick(deltaTime);
            }

            if (_gateDefenseSession.IsDown(_gateDefenseHandle))
            {
                if (_gateDefenseMode == GateDefenseMode.Chasing)
                {
                    BeginGateReturn();
                }

                if (_gateDefenseMode == GateDefenseMode.Returning)
                {
                    if (deltaTime > 0f)
                    {
                        UpdateGateReturning(deltaTime);
                    }
                }
                else if (_gateDefenseMode == GateDefenseMode.Idle)
                {
                    ClearGateTarget();
                    ApplyGateDefensePostPose();
                }

                PublishGateDefenseSnapshot();
                return;
            }

            if (_gateDefenseMode == GateDefenseMode.Idle)
            {
                if (TryAcquireGateTarget())
                {
                    _gateDefenseMode = GateDefenseMode.Chasing;
                    _gateAttackCooldownRemaining = 0f;
                }

                PublishGateDefenseSnapshot();
                return;
            }

            if (_gateDefenseMode == GateDefenseMode.Returning)
            {
                if (deltaTime > 0f)
                {
                    UpdateGateReturning(deltaTime);
                }

                PublishGateDefenseSnapshot();
                return;
            }

            if (deltaTime <= 0f)
            {
                PublishGateDefenseSnapshot();
                return;
            }

            if (_gateAttackCooldownRemaining > 0f)
            {
                _gateAttackCooldownRemaining = Mathf.Max(
                    0f,
                    _gateAttackCooldownRemaining - deltaTime);
            }

            if (!IsGateTargetLiving())
            {
                BeginGateReturn();
                PublishGateDefenseSnapshot();
                return;
            }

            if (!IsGateTargetReachable())
            {
                BeginGateReturn();
                PublishGateDefenseSnapshot();
                return;
            }

            UpdateGateChase(deltaTime);
            PublishGateDefenseSnapshot();
        }

        private bool TryAcquireGateTarget()
        {
            float maxDistance = GetGateMaximumHorizontalReach() + GateDefenseAttackDistance;
            float maxDistanceSquared = maxDistance * maxDistance;
            Vector3 postPosition = _gatePostPosition;
            ulong ownerClientId = _gateDefenseOwnerClientId.Value;

            NetPlayerCombat nearestPlayer = null;
            float nearestPlayerDistanceSquared = float.PositiveInfinity;
            NetPlayerCombat[] players = FindObjectsByType<NetPlayerCombat>(FindObjectsInactive.Exclude);
            for (int i = 0; i < players.Length; i++)
            {
                NetPlayerCombat player = players[i];
                if (player == null ||
                    !player.IsSpawned ||
                    !player.IsAlive ||
                    player.IsRespawnProtected ||
                    player.OwnerClientId == ownerClientId)
                {
                    continue;
                }

                float distanceSquared = FlatDistanceSquared(postPosition, player.transform.position);
                if (distanceSquared > maxDistanceSquared ||
                    distanceSquared >= nearestPlayerDistanceSquared)
                {
                    continue;
                }

                nearestPlayer = player;
                nearestPlayerDistanceSquared = distanceSquared;
            }

            NetWildMonster nearestMonster = null;
            float nearestMonsterDistanceSquared = float.PositiveInfinity;
            NetWildMonster[] monsters = FindObjectsByType<NetWildMonster>(FindObjectsInactive.Exclude);
            for (int i = 0; i < monsters.Length; i++)
            {
                NetWildMonster monster = monsters[i];
                if (monster == null ||
                    monster == this ||
                    !monster.IsSpawned ||
                    !monster.IsAlive ||
                    IsSameOwnerGateUnit(monster, ownerClientId))
                {
                    continue;
                }

                float distanceSquared = FlatDistanceSquared(postPosition, monster.transform.position);
                if (distanceSquared > maxDistanceSquared ||
                    distanceSquared >= nearestMonsterDistanceSquared)
                {
                    continue;
                }

                nearestMonster = monster;
                nearestMonsterDistanceSquared = distanceSquared;
            }

            NetVampireRaider nearestVampire = null;
            float nearestVampireDistanceSquared = float.PositiveInfinity;
            NetVampireRaider[] vampires = FindObjectsByType<NetVampireRaider>(FindObjectsInactive.Exclude);
            for (int i = 0; i < vampires.Length; i++)
            {
                NetVampireRaider vampire = vampires[i];
                if (vampire == null ||
                    !vampire.IsSpawned ||
                    !vampire.IsAlive)
                {
                    continue;
                }

                float distanceSquared = FlatDistanceSquared(postPosition, vampire.transform.position);
                if (distanceSquared > maxDistanceSquared ||
                    distanceSquared >= nearestVampireDistanceSquared)
                {
                    continue;
                }

                nearestVampire = vampire;
                nearestVampireDistanceSquared = distanceSquared;
            }

            if (nearestPlayer != null &&
                (nearestMonster == null ||
                 nearestPlayerDistanceSquared <= nearestMonsterDistanceSquared) &&
                (nearestVampire == null ||
                 nearestPlayerDistanceSquared <= nearestVampireDistanceSquared))
            {
                _gateTargetPlayer = nearestPlayer;
                _gateTargetMonster = null;
                _gateTargetVampire = null;
                return true;
            }

            if (nearestMonster != null &&
                (nearestVampire == null ||
                 nearestMonsterDistanceSquared <= nearestVampireDistanceSquared))
            {
                _gateTargetPlayer = null;
                _gateTargetMonster = nearestMonster;
                _gateTargetVampire = null;
                return true;
            }

            if (nearestVampire != null)
            {
                _gateTargetPlayer = null;
                _gateTargetMonster = null;
                _gateTargetVampire = nearestVampire;
                return true;
            }

            return false;
        }

        private static bool IsSameOwnerGateUnit(NetWildMonster monster, ulong ownerClientId)
        {
            return monster != null &&
                   monster.IsGateDisplay &&
                   monster.GateDefenseOwnerClientId == ownerClientId;
        }

        private bool IsGateTargetLiving()
        {
            if (_gateTargetPlayer != null)
            {
                return _gateTargetPlayer.IsSpawned && _gateTargetPlayer.IsAlive;
            }

            if (_gateTargetMonster != null)
            {
                return _gateTargetMonster.IsSpawned &&
                       _gateTargetMonster.IsAlive &&
                       !_gateTargetMonster.IsGateDisplay;
            }

            if (_gateTargetVampire != null)
            {
                return _gateTargetVampire.IsSpawned &&
                       _gateTargetVampire.IsAlive;
            }

            return false;
        }

        private bool IsGateTargetReachable()
        {
            if (!IsGateTargetLiving())
            {
                return false;
            }

            float horizontalReach = GetGateMaximumHorizontalReach();
            return FlatDistance(_gatePostPosition, GetGateTargetPosition()) <=
                   horizontalReach + GateDefenseAttackDistance;
        }

        private Vector3 GetGateTargetPosition()
        {
            if (_gateTargetPlayer != null)
            {
                return _gateTargetPlayer.transform.position;
            }

            if (_gateTargetMonster != null)
            {
                return _gateTargetMonster.transform.position;
            }

            return _gateTargetVampire != null
                ? _gateTargetVampire.transform.position
                : _gatePostPosition;
        }

        private float GetGateMaximumHorizontalReach()
        {
            float verticalReach = Mathf.Min(GateDefenseFlightHeight, GateDefenseRangeFromPost);
            return Mathf.Sqrt(Mathf.Max(
                0f,
                GateDefenseRangeFromPost * GateDefenseRangeFromPost -
                verticalReach * verticalReach));
        }

        private Vector3 ClampGateToRange(Vector3 postPosition, Vector3 position)
        {
            Vector3 offset = position - postPosition;
            float distanceSq = offset.sqrMagnitude;
            float maxDistanceSq = GateDefenseRangeFromPost * GateDefenseRangeFromPost;
            if (distanceSq <= maxDistanceSq || distanceSq <= 0.000001f)
            {
                return position;
            }

            float scale = GateDefenseRangeFromPost / Mathf.Sqrt(distanceSq);
            return postPosition + offset * scale;
        }

        private void UpdateGateChase(float deltaTime)
        {
            Vector3 postPosition = _gatePostPosition;
            Vector3 targetPosition = GetGateTargetPosition();
            Vector3 currentPosition = transform.position;
            Vector3 desired = targetPosition;
            desired.y = postPosition.y + GateDefenseFlightHeight;
            desired = ClampGateToRange(postPosition, desired);

            float step = GateDefenseMoveSpeed * deltaTime;
            float arrivalTolerance = Mathf.Max(0.15f, step + 0.05f);
            bool atHoverPoint = (desired - currentPosition).sqrMagnitude <=
                                arrivalTolerance * arrivalTolerance;
            if (atHoverPoint &&
                FlatDistance(currentPosition, targetPosition) <= GateDefenseAttackDistance)
            {
                FaceTarget(targetPosition);
                float attackDamage = ClanCombatScaling.ScaleDamage(
                    GateDefenseAttackDamage,
                    GetGateOwnerClanLevel());
                if (_gateAttackCooldownRemaining <= 0f && attackDamage > 0f)
                {
                    if (!AttackGateTarget(attackDamage))
                    {
                        if (_gateDefenseSession != null &&
                            _gateDefenseSession.IsDown(_gateDefenseHandle))
                        {
                            NotifyGateKnockedOut();
                        }

                        return;
                    }

                    _gateAttackCooldownRemaining = GateDefenseAttackInterval;
                    if (!IsGateTargetLiving())
                    {
                        BeginGateReturn();
                    }
                }

                return;
            }

            if (step <= 0f)
            {
                return;
            }

            Vector3 nextPosition = Vector3.MoveTowards(
                currentPosition,
                desired,
                step);
            nextPosition = ClampGateToRange(postPosition, nextPosition);

            Vector3 movement = nextPosition - currentPosition;
            movement.y = 0f;
            transform.position = nextPosition;
            if (movement.sqrMagnitude > 0.000001f)
            {
                transform.rotation = Quaternion.LookRotation(movement, Vector3.up);
            }
            else
            {
                FaceTarget(targetPosition);
            }
        }

        private bool AttackGateTarget(float attackDamage)
        {
            if (_gateTargetPlayer != null)
            {
                if (!_gateTargetPlayer.IsSpawned || !_gateTargetPlayer.IsAlive)
                {
                    return false;
                }

                _gateTargetPlayer.ApplyDamage(attackDamage);
                return true;
            }

            if (_gateTargetMonster != null)
            {
                if (!_gateTargetMonster.IsSpawned ||
                    !_gateTargetMonster.IsAlive ||
                    _gateTargetMonster.IsGateDisplay)
                {
                    return false;
                }

                _gateTargetMonster.TakeDamageFromDefender(
                    attackDamage,
                    _gateDefenseOwnerClientId.Value,
                    this);
                return true;
            }

            if (_gateTargetVampire != null)
            {
                if (!_gateTargetVampire.IsSpawned || !_gateTargetVampire.IsAlive)
                {
                    return false;
                }

                _gateTargetVampire.TakeDamage(attackDamage, _gateDefenseOwnerClientId.Value);
                return true;
            }

            return false;
        }

        private void BeginGateReturn()
        {
            ClearGateTarget();
            _gateAttackCooldownRemaining = 0f;
            _gateDefenseMode = GateDefenseMode.Returning;
        }

        private void UpdateGateReturning(float deltaTime)
        {
            if (_gateDefenseMode != GateDefenseMode.Returning)
            {
                return;
            }

            Vector3 postPosition = _gatePostPosition;
            Vector3 currentPosition = transform.position;
            if (FlatDistance(currentPosition, postPosition) <= 0.01f &&
                Mathf.Abs(currentPosition.y - postPosition.y) <= 0.01f)
            {
                LandGateAtPost();
                return;
            }

            if (GateDefenseMoveSpeed <= 0f)
            {
                return;
            }

            Vector3 nextPosition = Vector3.MoveTowards(
                currentPosition,
                postPosition,
                GateDefenseMoveSpeed * deltaTime);
            Vector3 movement = nextPosition - currentPosition;
            movement.y = 0f;
            transform.position = nextPosition;
            if (movement.sqrMagnitude > 0.000001f)
            {
                transform.rotation = Quaternion.LookRotation(movement, Vector3.up);
            }

            if ((nextPosition - postPosition).sqrMagnitude <= 0.0001f)
            {
                LandGateAtPost();
            }
        }

        private void LandGateAtPost()
        {
            ClearGateTarget();
            _gateAttackCooldownRemaining = 0f;
            _gateDefenseMode = GateDefenseMode.Idle;
            ApplyGateDefensePostPose();
        }

        private void ClearGateTarget()
        {
            _gateTargetPlayer = null;
            _gateTargetMonster = null;
            _gateTargetVampire = null;
        }

        private void ApplyGateDefensePostPose()
        {
            if (!IsGateDefender)
            {
                return;
            }

            transform.SetPositionAndRotation(_gatePostPosition, _gatePostRotation);
            transform.localScale = _gatePostScale;
        }

        private void AwardDrop(ulong killerClientId)
        {
            NetResourceGatherer gatherer = FindKillerGatherer(killerClientId);
            if (gatherer == null)
            {
                return;
            }

            gatherer.ServerAddItem(
                NetCombatRules.GetDropItemId(_configuredSpecies),
                NetCombatRules.GetDropAmount(_configuredSpecies));
        }

        private static NetResourceGatherer FindKillerGatherer(ulong killerClientId)
        {
            NetworkManager manager = NetworkManager.Singleton;
            if (manager == null)
            {
                return null;
            }

            if (manager.ConnectedClients.TryGetValue(killerClientId, out NetworkClient client) &&
                client != null &&
                client.PlayerObject != null)
            {
                NetResourceGatherer gatherer = client.PlayerObject.GetComponent<NetResourceGatherer>();
                if (gatherer != null)
                {
                    return gatherer;
                }
            }

            NetResourceGatherer[] gatherers =
                FindObjectsByType<NetResourceGatherer>(FindObjectsInactive.Exclude);
            for (int i = 0; i < gatherers.Length; i++)
            {
                NetResourceGatherer gatherer = gatherers[i];
                if (gatherer != null && gatherer.IsSpawned && gatherer.OwnerClientId == killerClientId)
                {
                    return gatherer;
                }
            }

            return null;
        }

        private bool UpdateDogCombat(float deltaTime)
        {
            if (_attackCooldownRemaining > 0f)
            {
                _attackCooldownRemaining = Mathf.Max(0f, _attackCooldownRemaining - deltaTime);
            }

            if (UpdateDefenderTarget() && UpdateDefenderCombat(deltaTime))
            {
                return true;
            }

            if (_target != null && (!_target.IsSpawned || !_target.IsAlive))
            {
                ClearTarget();
            }

            if (_target != null)
            {
                float targetDistance = FlatDistance(transform.position, _target.transform.position);
                bool blockedByWall = IsMovementBlockedByWall(
                    transform.position,
                    _target.transform.position);
                if (targetDistance > _configuredGiveUpRange || blockedByWall)
                {
                    ClearTarget();
                    _pauseTimer = Random.Range(0.35f, 1.25f);
                    _targetPosition = transform.position;
                }
            }

            if (_target == null)
            {
                NetPlayerCombat nearest = FindNearestLivingPlayer(
                    _configuredChaseRange,
                    out float nearestDistance);
                if (nearest == null)
                {
                    return false;
                }

                if (IsMovementBlockedByWall(transform.position, nearest.transform.position))
                {
                    return false;
                }

                _target = nearest;
                _pauseTimer = 0f;
                _targetPosition = transform.position;
            }

            if (_target == null || !_target.IsAlive)
            {
                ClearTarget();
                return false;
            }

            Vector3 targetPosition = _target.transform.position;
            FaceTarget(targetPosition);

            if (_isWindingUp)
            {
                _windUpRemaining -= deltaTime;
                if (_windUpRemaining <= 0f)
                {
                    _isWindingUp = false;
                    _windUpRemaining = 0f;
                    _attackCooldownRemaining = _configuredAttackCooldownSeconds;
                    if (_target != null && _target.IsAlive &&
                        FlatDistance(transform.position, _target.transform.position) <= _configuredAttackRange &&
                        !IsMovementBlockedByWall(transform.position, _target.transform.position))
                    {
                        _target.ApplyDamage(_configuredAttackDamage);
                    }
                }

                return true;
            }

            if (_attackCooldownRemaining > 0f)
            {
                return true;
            }

            float distance = FlatDistance(transform.position, _target.transform.position);
            if (distance <= _configuredAttackRange &&
                !IsMovementBlockedByWall(transform.position, _target.transform.position))
            {
                _isWindingUp = true;
                _windUpRemaining = _configuredWindUpSeconds;
                return true;
            }

            Vector3 chaseTarget = ClampToPlayfield(_target.transform.position);
            chaseTarget.y = _groundY;
            float speed = NetCombatRules.WildMoveSpeed * _configuredChaseSpeedMultiplier;
            Vector3 nextPosition = Vector3.MoveTowards(
                transform.position,
                chaseTarget,
                speed * deltaTime);
            nextPosition.y = _groundY;
            if (IsMovementBlockedByWall(transform.position, nextPosition))
            {
                ClearTarget();
                _pauseTimer = Random.Range(0.35f, 1.25f);
                _targetPosition = transform.position;
                return false;
            }

            Vector3 displacement = nextPosition - transform.position;
            transform.position = nextPosition;
            if (displacement.sqrMagnitude > 0.000001f)
            {
                transform.rotation = Quaternion.LookRotation(displacement);
            }

            return true;
        }

        private void RegisterDefenderAttacker(NetNpc guard, NetWildMonster gateDragon)
        {
            if (HasValidDefenderTargetWithin(_configuredGiveUpRange))
            {
                return;
            }

            _defenderGuardTarget = null;
            _defenderDragonTarget = null;
            if (IsGuardDefenderTargetValid(guard))
            {
                if (FlatDistance(transform.position, guard.transform.position) > _configuredChaseRange)
                {
                    return;
                }

                _defenderGuardTarget = guard;
            }
            else if (IsGateDragonDefenderTargetValid(gateDragon))
            {
                if (FlatDistance(transform.position, gateDragon.transform.position) > _configuredChaseRange)
                {
                    return;
                }

                _defenderDragonTarget = gateDragon;
            }
            else
            {
                return;
            }

            _target = null;
            _isWindingUp = false;
            _windUpRemaining = 0f;
            _pauseTimer = 0f;
            _targetPosition = transform.position;
        }

        private bool UpdateDefenderTarget()
        {
            if (!TryGetCurrentDefenderTargetPosition(out Vector3 position))
            {
                return false;
            }

            if (FlatDistance(transform.position, position) > _configuredGiveUpRange ||
                IsMovementBlockedByWall(transform.position, position))
            {
                ClearDefenderTarget();
                return false;
            }

            return true;
        }

        private bool UpdateDefenderCombat(float deltaTime)
        {
            if (!TryGetCurrentDefenderTargetPosition(out Vector3 defenderPosition))
            {
                ClearDefenderTarget();
                return false;
            }

            float distance = FlatDistance(transform.position, defenderPosition);
            FaceTarget(defenderPosition);

            if (_isWindingUp)
            {
                _windUpRemaining -= deltaTime;
                if (_windUpRemaining <= 0f)
                {
                    _isWindingUp = false;
                    _windUpRemaining = 0f;
                    _attackCooldownRemaining = Mathf.Max(
                        0f,
                        DogDefenderAttackInterval - _configuredWindUpSeconds);
                    if (TryGetCurrentDefenderTargetPosition(out defenderPosition) &&
                        FlatDistance(transform.position, defenderPosition) <= _configuredAttackRange &&
                        !IsMovementBlockedByWall(transform.position, defenderPosition))
                    {
                        ApplyDogAttackToDefender();
                    }
                }

                return true;
            }

            if (_attackCooldownRemaining > 0f)
            {
                return true;
            }

            if (distance <= _configuredAttackRange &&
                !IsMovementBlockedByWall(transform.position, defenderPosition))
            {
                _isWindingUp = true;
                _windUpRemaining = _configuredWindUpSeconds;
                return true;
            }

            Vector3 chaseTarget = ClampToPlayfield(defenderPosition);
            chaseTarget.y = _groundY;
            float speed = NetCombatRules.WildMoveSpeed * _configuredChaseSpeedMultiplier;
            Vector3 nextPosition = Vector3.MoveTowards(
                transform.position,
                chaseTarget,
                speed * deltaTime);
            nextPosition.y = _groundY;
            if (IsMovementBlockedByWall(transform.position, nextPosition))
            {
                ClearDefenderTarget();
                return false;
            }

            Vector3 displacement = nextPosition - transform.position;
            transform.position = nextPosition;
            if (displacement.sqrMagnitude > 0.000001f)
            {
                transform.rotation = Quaternion.LookRotation(displacement);
            }

            return true;
        }

        private void ApplyDogAttackToDefender()
        {
            if (_defenderGuardTarget != null)
            {
                _defenderGuardTarget.ServerApplyDogDamage(DogDefenderAttackDamage);
                return;
            }

            if (_defenderDragonTarget != null)
            {
                _defenderDragonTarget.TakeDamage(DogDefenderAttackDamage, 0UL);
            }
        }

        private bool TryGetCurrentDefenderTargetPosition(out Vector3 position)
        {
            if (_defenderGuardTarget != null)
            {
                if (!IsGuardDefenderTargetValid(_defenderGuardTarget))
                {
                    _defenderGuardTarget = null;
                }
                else
                {
                    position = _defenderGuardTarget.transform.position;
                    return true;
                }
            }

            if (_defenderDragonTarget != null)
            {
                if (!IsGateDragonDefenderTargetValid(_defenderDragonTarget))
                {
                    _defenderDragonTarget = null;
                }
                else
                {
                    position = _defenderDragonTarget.transform.position;
                    return true;
                }
            }

            position = default;
            return false;
        }

        private bool HasValidDefenderTargetWithin(float maxDistance)
        {
            return TryGetCurrentDefenderTargetPosition(out Vector3 position) &&
                   FlatDistance(transform.position, position) <= Mathf.Max(0f, maxDistance);
        }

        private static bool IsGuardDefenderTargetValid(NetNpc guard)
        {
            return guard != null && guard.ServerCanBeTargetedByDog();
        }

        private bool IsGateDragonDefenderTargetValid(NetWildMonster gateDragon)
        {
            return gateDragon != null &&
                   !ReferenceEquals(gateDragon, this) &&
                   gateDragon.IsServer &&
                   gateDragon.IsSpawned &&
                   gateDragon.IsAlive &&
                   gateDragon.IsGateDefender;
        }

        private void ClearDefenderTarget()
        {
            _defenderGuardTarget = null;
            _defenderDragonTarget = null;
            _isWindingUp = false;
            _windUpRemaining = 0f;
        }

        private NetPlayerCombat FindNearestLivingPlayer(float maxDistance, out float nearestDistance)
        {
            NetPlayerCombat nearest = null;
            float nearestDistanceSquared = maxDistance * maxDistance;
            Vector3 origin = transform.position;
            NetPlayerCombat[] players = FindObjectsByType<NetPlayerCombat>(FindObjectsInactive.Exclude);

            for (int i = 0; i < players.Length; i++)
            {
                NetPlayerCombat player = players[i];
                if (player == null || !player.IsSpawned || !player.IsAlive)
                {
                    continue;
                }

                float distanceSquared = FlatDistanceSquared(origin, player.transform.position);
                if (distanceSquared > nearestDistanceSquared)
                {
                    continue;
                }

                nearest = player;
                nearestDistanceSquared = distanceSquared;
            }

            nearestDistance = Mathf.Sqrt(nearestDistanceSquared);
            return nearest;
        }

        private void StartFleeing(ulong attackerClientId)
        {
            _isWindingUp = false;
            _windUpRemaining = 0f;
            _target = null;
            ClearDefenderTarget();
            _isFleeing = true;
            _fleeTimer = NetCombatRules.FleeDuration;

            Vector3 threatPosition = transform.position + transform.forward * 2f;
            NetPlayerCombat attacker = FindKillerPlayer(attackerClientId);
            if (attacker != null)
            {
                threatPosition = attacker.transform.position;
            }

            _fleeFromPosition = threatPosition;
            Vector3 away = transform.position - threatPosition;
            away.y = 0f;
            if (away.sqrMagnitude < 0.0001f)
            {
                Vector2 randomDirection = Random.insideUnitCircle.normalized;
                away = new Vector3(randomDirection.x, 0f, randomDirection.y);
            }

            away.Normalize();
            _targetPosition = _hasForestHabitat
                ? ChooseHabitatFleeTargetPosition(away)
                : ClampToPlayfield(transform.position + away * NetCombatRules.FleeDistance);
        }

        private static NetPlayerCombat FindKillerPlayer(ulong clientId)
        {
            NetworkManager manager = NetworkManager.Singleton;
            if (manager == null)
            {
                return null;
            }

            if (manager.ConnectedClients.TryGetValue(clientId, out NetworkClient client) &&
                client != null &&
                client.PlayerObject != null)
            {
                return client.PlayerObject.GetComponent<NetPlayerCombat>();
            }

            return null;
        }

        private void ClearTarget()
        {
            _target = null;
            _isWindingUp = false;
            _windUpRemaining = 0f;
            _attackCooldownRemaining = 0f;
        }

        private void FaceTarget(Vector3 targetPosition)
        {
            Vector3 look = targetPosition - transform.position;
            look.y = 0f;
            if (look.sqrMagnitude > 0.0001f)
            {
                transform.rotation = Quaternion.LookRotation(look);
            }
        }

        private Vector3 ChooseRoamTarget()
        {
            if (_hasForestHabitat)
            {
                return ChooseHabitatTargetPosition();
            }

            Vector2 offset = Random.insideUnitCircle * _configuredRoamingRadius;
            return ClampToPlayfield(_spawnPosition + new Vector3(offset.x, 0f, offset.y));
        }

        private Vector3 ChooseHabitatTargetPosition()
        {
            Vector3 origin = transform.position;
            float radius = Mathf.Max(_configuredRoamingRadius, 0.5f);
            for (int attempt = 0; attempt < 32; attempt++)
            {
                Vector2 offset = Random.insideUnitCircle * radius;
                Vector3 candidate = ClampToPlayfield(origin + new Vector3(offset.x, 0f, offset.y));
                if ((candidate - origin).sqrMagnitude < 0.01f || !IsPathAllowed(origin, candidate))
                {
                    continue;
                }

                return candidate;
            }

            int startAngleIndex = Random.Range(0, 16);
            for (int ring = 0; ring < 3; ring++)
            {
                float ringRadius = radius * (1f - ring * 0.3f);
                for (int i = 0; i < 16; i++)
                {
                    float angle = (startAngleIndex + i) * (Mathf.PI * 2f / 16f);
                    Vector3 candidate = ClampToPlayfield(origin + new Vector3(
                        Mathf.Cos(angle) * ringRadius,
                        0f,
                        Mathf.Sin(angle) * ringRadius));
                    if ((candidate - origin).sqrMagnitude < 0.01f || !IsPathAllowed(origin, candidate))
                    {
                        continue;
                    }

                    return candidate;
                }
            }

            return origin;
        }

        private Vector3 ChooseFleeTargetPosition()
        {
            Vector3 away = transform.position - _fleeFromPosition;
            away.y = 0f;
            if (away.sqrMagnitude < 0.0001f)
            {
                away = Vector3.forward;
            }

            away.Normalize();
            if (_hasForestHabitat)
            {
                return ChooseHabitatFleeTargetPosition(away);
            }

            return ClampToPlayfield(transform.position + away * NetCombatRules.FleeDistance);
        }

        private Vector3 ChooseHabitatFleeTargetPosition(Vector3 away)
        {
            Vector3 origin = transform.position;
            Vector3 bestTarget = origin;
            float bestScore = float.NegativeInfinity;
            float[] distanceFractions = { 1f, 0.65f, 0.35f };
            ConsiderHabitatFleeDirection(away, away, distanceFractions, ref bestTarget, ref bestScore);
            const int directionCount = 24;
            for (int i = 0; i < directionCount; i++)
            {
                float angle = i * (Mathf.PI * 2f / directionCount);
                Vector3 direction = new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle));
                ConsiderHabitatFleeDirection(direction, away, distanceFractions, ref bestTarget, ref bestScore);
            }

            return bestScore > float.NegativeInfinity ? bestTarget : ChooseHabitatTargetPosition();
        }

        private void ConsiderHabitatFleeDirection(
            Vector3 direction,
            Vector3 away,
            float[] distanceFractions,
            ref Vector3 bestTarget,
            ref float bestScore)
        {
            Vector3 origin = transform.position;
            for (int i = 0; i < distanceFractions.Length; i++)
            {
                Vector3 candidate = ClampToPlayfield(
                    origin + direction * (NetCombatRules.FleeDistance * distanceFractions[i]));
                Vector3 displacement = candidate - origin;
                displacement.y = 0f;
                float distance = displacement.magnitude;
                if (distance <= 0.1f || !IsPathAllowed(origin, candidate))
                {
                    continue;
                }

                float score = Vector3.Dot(displacement / distance, away) * distance;
                if (score > bestScore)
                {
                    bestScore = score;
                    bestTarget = candidate;
                }
            }
        }

        private bool IsPathAllowed(Vector3 from, Vector3 to)
        {
            if (_hasForestHabitat && !IsPathInsideHabitat(from, to))
            {
                return false;
            }

            return !IsMovementBlockedByWall(from, to);
        }

        private bool IsMovementBlockedByWall(Vector3 from, Vector3 to)
        {
            if (_landManager == null)
            {
                _landManager = FindAnyObjectByType<NetLandManager>();
            }

            return _landManager != null &&
                   _landManager.ServerIsMovementBlockedByWall(from, to);
        }

        private bool IsPathInsideHabitat(Vector3 from, Vector3 to)
        {
            float distance = FlatDistance(from, to);
            int steps = Mathf.Max(1, Mathf.CeilToInt(distance / HabitatSampleSpacing));
            for (int i = 1; i <= steps; i++)
            {
                Vector3 sample = Vector3.Lerp(from, to, (float)i / steps);
                if (!IsInsideHabitat(sample))
                {
                    return false;
                }
            }

            return true;
        }

        private bool IsInsideHabitat(Vector3 position)
        {
            return _habitatGrid != null &&
                   _habitatGrid.Tiles.TryGetValue(_habitatGrid.WorldToHex(position), out HexTileData tile) &&
                   tile.Biome == BiomeType.Forest;
        }

        public static void CollectActiveWallSegments(
            NetLandManager landManager,
            HexGridManager grid,
            List<WallSegment2D> segments)
        {
            if (segments == null)
            {
                return;
            }

            segments.Clear();
            if (landManager == null || grid == null)
            {
                return;
            }

            var owners = new List<ulong>();
            landManager.CopyOwnerIds(owners);
            if (owners.Count == 0)
            {
                return;
            }

            HashSet<HexCoord> outsideHexes =
                LandPurchaseRules.FindOutsideHexes(grid.Tiles, grid.NeighborDirections);
            var exposedKeys = new List<WallEdgeKey>();
            var validGateKeys = new HashSet<WallEdgeKey>();
            for (int i = 0; i < owners.Count; i++)
            {
                ulong ownerId = owners[i];
                NetLandWallRules.BuildOwnerPerimeter(
                    grid.Tiles,
                    grid.NeighborDirections,
                    ownerId,
                    outsideHexes,
                    exposedKeys,
                    validGateKeys);
                for (int j = 0; j < exposedKeys.Count; j++)
                {
                    WallEdgeKey key = exposedKeys[j];
                    if (landManager.TryGetWallHp(ownerId, key, out float hp) && hp <= 0f)
                    {
                        continue;
                    }

                    TerritoryGeometry.GetHexEdgeGeometry(
                        grid.HexToWorld(key.Hex),
                        grid.HexRadius,
                        key.EdgeIndex,
                        out Vector3 start,
                        out Vector3 end,
                        out _,
                        out _);
                    segments.Add(new WallSegment2D(
                        new Vector2(start.x, start.z),
                        new Vector2(end.x, end.z)));
                }
            }
        }

        public static bool IsPathBlockedByWalls(
            List<WallSegment2D> segments,
            Vector3 from,
            Vector3 to)
        {
            if (segments == null || segments.Count == 0)
            {
                return false;
            }

            Vector2 start = new Vector2(from.x, from.z);
            Vector2 end = new Vector2(to.x, to.z);
            if ((end - start).sqrMagnitude <= 0.0000001f)
            {
                return false;
            }

            for (int i = 0; i < segments.Count; i++)
            {
                WallSegment2D segment = segments[i];
                if (SegmentsIntersect(start, end, segment.Start, segment.End))
                {
                    return true;
                }
            }

            return false;
        }

        private static bool SegmentsIntersect(Vector2 p1, Vector2 p2, Vector2 q1, Vector2 q2)
        {
            const float epsilon = 0.00001f;
            Vector2 r = p2 - p1;
            Vector2 s = q2 - q1;
            float denominator = Cross(r, s);
            Vector2 qp = q1 - p1;
            if (Mathf.Abs(denominator) > epsilon)
            {
                float t = Cross(qp, s) / denominator;
                float u = Cross(qp, r) / denominator;
                return t >= -epsilon && t <= 1f + epsilon &&
                       u >= -epsilon && u <= 1f + epsilon;
            }

            if (Mathf.Abs(Cross(qp, r)) > epsilon)
            {
                return false;
            }

            float lengthSquared = Vector2.Dot(r, r);
            if (lengthSquared <= epsilon)
            {
                float sq = Vector2.Dot(q1 - p1, q1 - p1);
                return sq <= epsilon * epsilon;
            }

            float t0 = Vector2.Dot(q1 - p1, r) / lengthSquared;
            float t1 = Vector2.Dot(q2 - p1, r) / lengthSquared;
            float min = Mathf.Min(t0, t1);
            float max = Mathf.Max(t0, t1);
            return max >= -epsilon && min <= 1f + epsilon;
        }

        private static float Cross(Vector2 first, Vector2 second)
        {
            return first.x * second.y - first.y * second.x;
        }

        private Vector3 ClampToPlayfield(Vector3 position)
        {
            if (!_hasPlayfieldBounds)
            {
                return position;
            }

            position.x = Mathf.Clamp(
                position.x,
                _playfieldBounds.min.x + NetCombatRules.BoundaryPadding,
                _playfieldBounds.max.x - NetCombatRules.BoundaryPadding);
            position.y = _groundY;
            position.z = Mathf.Clamp(
                position.z,
                _playfieldBounds.min.z + NetCombatRules.BoundaryPadding,
                _playfieldBounds.max.z - NetCombatRules.BoundaryPadding);
            return position;
        }

        private static float FlatDistance(Vector3 first, Vector3 second)
        {
            return Mathf.Sqrt(FlatDistanceSquared(first, second));
        }

        private static float FlatDistanceSquared(Vector3 first, Vector3 second)
        {
            float deltaX = first.x - second.x;
            float deltaZ = first.z - second.z;
            return deltaX * deltaX + deltaZ * deltaZ;
        }

        private void CacheVisuals()
        {
            Transform cube = transform.Find(CubeVisualName);
            Transform sphere = transform.Find(SphereVisualName);
            if (cube != null)
            {
                _cubeRenderer = cube.GetComponent<Renderer>();
            }

            if (sphere != null)
            {
                _sphereRenderer = sphere.GetComponent<Renderer>();
            }

            if (_cubeRenderer == null && _sphereRenderer == null)
            {
                _fallbackRenderer = GetComponentInChildren<Renderer>(true);
            }
        }

        private void ApplyPresentation()
        {
            if (_cubeRenderer == null && _sphereRenderer == null && _fallbackRenderer == null)
            {
                CacheVisuals();
            }

            MonsterSpecies species = Species;
            bool isBoss = IsBoss;
            bool useSphere = !isBoss && NetCombatRules.GetPrimitiveType(species) == PrimitiveType.Sphere;
            if (_cubeRenderer != null)
            {
                _cubeRenderer.gameObject.SetActive(!useSphere);
            }

            if (_sphereRenderer != null)
            {
                _sphereRenderer.gameObject.SetActive(useSphere);
            }

            Transform visual = useSphere && _sphereRenderer != null
                ? _sphereRenderer.transform
                : _cubeRenderer != null
                    ? _cubeRenderer.transform
                    : _fallbackRenderer != null
                        ? _fallbackRenderer.transform
                        : null;
            if (visual == null)
            {
                return;
            }

            visual.localScale = isBoss
                ? Vector3.one * BossVisualScale
                : NetCombatRules.GetVisualScale(species);
            if (isBoss)
            {
                return;
            }

            Renderer renderer = visual.GetComponent<Renderer>();
            if (renderer == null)
            {
                return;
            }

            Color color = NetCombatRules.GetVisualColor(species);
            if (useSphere)
            {
                if (_sphereMaterial == null)
                {
                    _sphereMaterial = renderer.material;
                }

                _sphereMaterial.color = color;
            }
            else
            {
                if (_cubeMaterial == null)
                {
                    _cubeMaterial = renderer.material;
                }

                _cubeMaterial.color = color;
            }
        }

        private void HandleSpeciesChanged(int previousValue, int newValue)
        {
            ApplyPresentation();
        }

        private void HandleBossChanged(bool previousValue, bool newValue)
        {
            ApplyPresentation();
        }

        private void HandleHpChanged(float previousValue, float newValue)
        {
        }

        private void OnGUI()
        {
            if (!IsSpawned || IsGateDisplay)
            {
                return;
            }

            Camera camera = Camera.main;
            if (camera == null)
            {
                return;
            }

            Vector3 screen = camera.WorldToScreenPoint(transform.position + Vector3.up * 1.5f);
            if (screen.z <= 0f)
            {
                return;
            }

            string displayName = IsBoss && !string.IsNullOrEmpty(BossDisplayName)
                ? BossDisplayName
                : NetCombatRules.GetDisplayName(Species);
            string label = $"{displayName} HP: {_hp.Value:0}/{_maxHp.Value:0}";
            GUI.Label(new Rect(screen.x - 60f, Screen.height - screen.y - 10f, 140f, 22f), label);
        }
    }
}
