using UnityEngine;
using Unity.Netcode;
using Civilization.Monsters;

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

        private Renderer _cubeRenderer;
        private Renderer _sphereRenderer;
        private Material _cubeMaterial;
        private Material _sphereMaterial;
        private Renderer _fallbackRenderer;

        public MonsterSpecies Species => (MonsterSpecies)_species.Value;
        public float CurrentHp => _hp.Value;
        public float MaxHp => _maxHp.Value;
        public bool IsAlive => IsSpawned && !_isDead && !_isCaptured && _hp.Value > 0f;

        public bool CanBeCaptured =>
            IsServer &&
            IsSpawned &&
            !_isDead &&
            !_isCaptured &&
            Species != MonsterSpecies.Horse &&
            _maxHp.Value > 0f &&
            (double)_hp.Value / _maxHp.Value <= (double)CaptureThreshold;

        /// <summary>
        /// Server-only capture entry point. Removes the monster immediately so no other player can capture it.
        /// </summary>
        public bool TryCapture()
        {
            if (!CanBeCaptured)
            {
                return false;
            }

            _isCaptured = true;
            _isFleeing = false;
            _isWindingUp = false;
            _target = null;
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

        public override void OnNetworkSpawn()
        {
            _species.OnValueChanged += HandleSpeciesChanged;
            _hp.OnValueChanged += HandleHpChanged;

            if (IsServer)
            {
                _species.Value = (int)_configuredSpecies;
                _maxHp.Value = _configuredMaxHp;
                _hp.Value = _configuredMaxHp;
                _groundY = transform.position.y;
                _spawnPosition = ClampToPlayfield(transform.position);
                _spawnPosition.y = _groundY;
                transform.position = _spawnPosition;
                _targetPosition = ChooseRoamTarget();
            }

            ApplyPresentation();
        }

        public override void OnNetworkDespawn()
        {
            _species.OnValueChanged -= HandleSpeciesChanged;
            _hp.OnValueChanged -= HandleHpChanged;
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
            if (!IsServer || !IsSpawned || !IsAlive)
            {
                return;
            }

            float deltaTime = Time.deltaTime;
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

            float remaining = Mathf.Max(0f, _hp.Value - amount);
            _hp.Value = remaining;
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
            AwardDrop(killerClientId);

            if (NetworkObject != null && NetworkObject.IsSpawned)
            {
                NetworkObject.Despawn(true);
            }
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

            if (_target != null && (!_target.IsSpawned || !_target.IsAlive))
            {
                ClearTarget();
            }

            if (_target != null)
            {
                float targetDistance = FlatDistance(transform.position, _target.transform.position);
                if (targetDistance > _configuredGiveUpRange)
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
                        FlatDistance(transform.position, _target.transform.position) <= _configuredAttackRange)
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
            if (distance <= _configuredAttackRange)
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
            Vector3 displacement = nextPosition - transform.position;
            transform.position = nextPosition;
            if (displacement.sqrMagnitude > 0.000001f)
            {
                transform.rotation = Quaternion.LookRotation(displacement);
            }

            return true;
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
            _targetPosition = ClampToPlayfield(transform.position + away * NetCombatRules.FleeDistance);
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
            Vector2 offset = Random.insideUnitCircle * _configuredRoamingRadius;
            return ClampToPlayfield(_spawnPosition + new Vector3(offset.x, 0f, offset.y));
        }

        private Vector3 ChooseFleeTargetPosition()
        {
            Vector3 away = transform.position - _fleeFromPosition;
            away.y = 0f;
            if (away.sqrMagnitude < 0.0001f)
            {
                away = Vector3.forward;
            }

            return ClampToPlayfield(
                transform.position + away.normalized * NetCombatRules.FleeDistance);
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
            bool useSphere = NetCombatRules.GetPrimitiveType(species) == PrimitiveType.Sphere;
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

            visual.localScale = NetCombatRules.GetVisualScale(species);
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

        private void HandleHpChanged(float previousValue, float newValue)
        {
        }

        private void OnGUI()
        {
            if (!IsSpawned)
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

            string label = $"{NetCombatRules.GetDisplayName(Species)} HP: {_hp.Value:0}/{_maxHp.Value:0}";
            GUI.Label(new Rect(screen.x - 60f, Screen.height - screen.y - 10f, 140f, 22f), label);
        }
    }
}
