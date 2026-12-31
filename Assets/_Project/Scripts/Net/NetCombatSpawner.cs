using System;
using System.Collections.Generic;
using Civilization.Monsters;
using Civilization.World;
using Unity.Netcode;
using UnityEngine;

namespace Civilization.Net
{
    /// <summary>
    /// Server-only wild monster spawner for NetWorld. Spawns the same starting wild group as
    /// MonsterSpawner and relies on replicated NetworkObjects so late joiners see every monster.
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(NetworkObject))]
    public sealed class NetCombatSpawner : NetworkBehaviour
    {
        private const int MaxSpawnAttempts = 128;
        private const string GroundObjectName = "Plane (1)";
        private const float ForestSpawnInset = 0.7f;
        private const float HorseSpawnRetrySeconds = 5f;

        private static readonly MonsterSpecies[] FallbackSpawnableSpecies =
        {
            MonsterSpecies.Bird,
            MonsterSpecies.Dog
        };

        [SerializeField] private bool enableSpawning = true;
        [SerializeField] private GameObject netWildMonsterPrefab;
        [SerializeField, Min(1)] private int wildMonsterCount = NetCombatRules.DefaultWildMonsterCount;
        [SerializeField, Min(0.01f)] private float maxHp = NetCombatRules.DefaultMaxHp;
        [SerializeField, Min(0f)] private float roamingRadius = NetCombatRules.DefaultRoamingRadius;
        [SerializeField, Min(0f)] private float minimumPlayerSpawnDistance =
            NetCombatRules.DefaultMinimumPlayerSpawnDistance;
        [SerializeField, Min(0f)] private float spawnBoundaryPadding = NetCombatRules.DefaultSpawnBoundaryPadding;
        [SerializeField] private MonsterDefinition[] monsterDefinitions = Array.Empty<MonsterDefinition>();

        [Header("Dog (wolf) combat fallback")]
        [SerializeField, Min(0f)] private float dogAttackDamage = NetCombatRules.DogAttackDamage;
        [SerializeField, Min(0.01f)] private float dogWindUpSeconds = NetCombatRules.DogWindUpSeconds;
        [SerializeField, Min(0f)] private float dogAttackRange = NetCombatRules.DogAttackRange;
        [SerializeField, Min(0f)] private float dogChaseRange = NetCombatRules.DogChaseRange;
        [SerializeField, Min(0f)] private float dogGiveUpRange = NetCombatRules.DogGiveUpRange;
        [SerializeField, Min(0f)] private float dogChaseSpeedMultiplier = NetCombatRules.DogChaseSpeedMultiplier;
        [SerializeField, Min(0f)] private float dogAttackCooldownSeconds = NetCombatRules.DogAttackCooldownSeconds;

        [Header("Horses")]
        [SerializeField, Min(0)] private int horseCount = 3;
        [SerializeField, Min(0f)] private float horseRespawnDelaySeconds = 60f;

        private readonly List<float> _pendingHorseRespawns = new List<float>();
        private readonly List<NetWildMonster.WallSegment2D> _spawnWallSegments =
            new List<NetWildMonster.WallSegment2D>();
        private HexGridManager _gridManager;
        private NetLandManager _landManager;
        private Bounds _planeBounds;
        private bool _hasPlaneBounds;
        private float _minX;
        private float _maxX;
        private float _minZ;
        private float _maxZ;
        private bool _waitingForForestLogged;

        private readonly struct ResolvedMonster
        {
            public ResolvedMonster(
                MonsterSpecies species,
                float maxHp,
                float roamingRadius,
                float attackDamage,
                float windUpSeconds,
                float attackRange,
                float chaseRange,
                float giveUpRange,
                float chaseSpeedMultiplier,
                float attackCooldownSeconds)
            {
                Species = species;
                MaxHp = maxHp;
                RoamingRadius = roamingRadius;
                AttackDamage = attackDamage;
                WindUpSeconds = windUpSeconds;
                AttackRange = attackRange;
                ChaseRange = chaseRange;
                GiveUpRange = giveUpRange;
                ChaseSpeedMultiplier = chaseSpeedMultiplier;
                AttackCooldownSeconds = attackCooldownSeconds;
            }

            public MonsterSpecies Species { get; }
            public float MaxHp { get; }
            public float RoamingRadius { get; }
            public float AttackDamage { get; }
            public float WindUpSeconds { get; }
            public float AttackRange { get; }
            public float ChaseRange { get; }
            public float GiveUpRange { get; }
            public float ChaseSpeedMultiplier { get; }
            public float AttackCooldownSeconds { get; }
        }

        private void Update()
        {
            if (!IsServer || !IsSpawned || !enableSpawning)
            {
                return;
            }

            UpdateHorseRespawns();
        }

        public override void OnNetworkDespawn()
        {
            _pendingHorseRespawns.Clear();
        }

        public override void OnNetworkSpawn()
        {
            if (!IsServer || !enableSpawning)
            {
                return;
            }

            if (netWildMonsterPrefab == null)
            {
                Debug.LogError("[NetCombatSpawner] NetWildMonster prefab is missing.", this);
                return;
            }

            if (netWildMonsterPrefab.GetComponent<NetworkObject>() == null ||
                netWildMonsterPrefab.GetComponent<NetWildMonster>() == null)
            {
                Debug.LogError(
                    "[NetCombatSpawner] NetWildMonster prefab requires NetworkObject and NetWildMonster.",
                    this);
                return;
            }

            NetworkManager manager = NetworkManager.Singleton;
            if (manager == null || !manager.IsListening || !manager.IsServer || manager.ShutdownInProgress)
            {
                return;
            }

            if (!manager.NetworkConfig.Prefabs.Contains(netWildMonsterPrefab))
            {
                Debug.LogError(
                    "[NetCombatSpawner] NetWildMonster prefab is not registered as a NetworkPrefab.",
                    this);
                return;
            }

            if (!TryCachePlaneBounds(out Bounds planeBounds, out float minX, out float maxX,
                    out float minZ, out float maxZ))
            {
                return;
            }

            _planeBounds = planeBounds;
            _hasPlaneBounds = true;
            _minX = minX;
            _maxX = maxX;
            _minZ = minZ;
            _maxZ = maxZ;

            MonsterSpecies[] spawnableSpecies = BuildWildSpawnSpeciesTable();
            MonsterSpecies guaranteedFirstSpecies = spawnableSpecies[0];
            for (int i = 0; i < spawnableSpecies.Length; i++)
            {
                if (spawnableSpecies[i] == MonsterSpecies.Dog)
                {
                    guaranteedFirstSpecies = MonsterSpecies.Dog;
                    break;
                }
            }

            int spawnCount = Mathf.Max(1, wildMonsterCount);
            for (int i = 0; i < spawnCount; i++)
            {
                MonsterSpecies species = i == 0
                    ? guaranteedFirstSpecies
                    : spawnableSpecies[UnityEngine.Random.Range(0, spawnableSpecies.Length)];
                if (!TryChooseSpawnPosition(
                        planeBounds,
                        minX,
                        maxX,
                        minZ,
                        maxZ,
                        minimumPlayerSpawnDistance * minimumPlayerSpawnDistance,
                        out Vector3 spawnPosition))
                {
                    Debug.LogError("[NetCombatSpawner] Could not find a valid wild monster spawn position.", this);
                    return;
                }

                ResolvedMonster config = ResolveMonster(species);
                spawnPosition.y = planeBounds.max.y + NetCombatRules.GetHeightOffset(species);
                SpawnMonster(config, spawnPosition, planeBounds);
            }

            _gridManager = FindAnyObjectByType<HexGridManager>();
            if (_gridManager == null)
            {
                Debug.LogError("[NetCombatSpawner] Requires a HexGridManager to spawn horses in Forest.", this);
                return;
            }

            _landManager = FindAnyObjectByType<NetLandManager>();
            int initialHorses = ResolveHorsePopulationCount();
            for (int i = 0; i < initialHorses; i++)
            {
                _pendingHorseRespawns.Add(Time.time);
            }
        }

        private bool TryCachePlaneBounds(
            out Bounds planeBounds,
            out float minX,
            out float maxX,
            out float minZ,
            out float maxZ)
        {
            planeBounds = default;
            minX = maxX = minZ = maxZ = 0f;
            GameObject plane = GameObject.Find(GroundObjectName);
            Renderer planeRenderer = plane != null ? plane.GetComponent<Renderer>() : null;
            if (planeRenderer == null)
            {
                Debug.LogError($"[NetCombatSpawner] Requires {GroundObjectName} with a Renderer.", this);
                return false;
            }

            if (spawnBoundaryPadding < 0f || float.IsNaN(spawnBoundaryPadding) || float.IsInfinity(spawnBoundaryPadding) ||
                minimumPlayerSpawnDistance < 0f ||
                float.IsNaN(minimumPlayerSpawnDistance) ||
                float.IsInfinity(minimumPlayerSpawnDistance))
            {
                Debug.LogError("[NetCombatSpawner] Spawn distance and padding must be finite and non-negative.", this);
                return false;
            }

            planeBounds = planeRenderer.bounds;
            minX = planeBounds.min.x + spawnBoundaryPadding;
            maxX = planeBounds.max.x - spawnBoundaryPadding;
            minZ = planeBounds.min.z + spawnBoundaryPadding;
            maxZ = planeBounds.max.z - spawnBoundaryPadding;
            if (minX >= maxX || minZ >= maxZ)
            {
                Debug.LogError("[NetCombatSpawner] Spawn boundary padding leaves no usable area.", this);
                return false;
            }

            Vector3 origin = transform.position;
            float farthestX = Mathf.Max(Mathf.Abs(origin.x - minX), Mathf.Abs(origin.x - maxX));
            float farthestZ = Mathf.Max(Mathf.Abs(origin.z - minZ), Mathf.Abs(origin.z - maxZ));
            float minimumDistanceSquared = minimumPlayerSpawnDistance * minimumPlayerSpawnDistance;
            if (farthestX * farthestX + farthestZ * farthestZ < minimumDistanceSquared)
            {
                Debug.LogError(
                    "[NetCombatSpawner] The ground is too small to satisfy the minimum spawn distance.",
                    this);
                return false;
            }

            return true;
        }

        private MonsterSpecies[] BuildWildSpawnSpeciesTable()
        {
            var table = new List<MonsterSpecies>();
            if (monsterDefinitions != null)
            {
                for (int i = 0; i < monsterDefinitions.Length; i++)
                {
                    MonsterDefinition definition = monsterDefinitions[i];
                    if (definition == null || definition.WildSpawnWeight <= 0)
                    {
                        continue;
                    }

                    int weight = Mathf.Min(definition.WildSpawnWeight, 100);
                    for (int j = 0; j < weight; j++)
                    {
                        table.Add(definition.Species);
                    }
                }
            }

            if (table.Count == 0)
            {
                table.AddRange(FallbackSpawnableSpecies);
            }

            return table.ToArray();
        }

        private ResolvedMonster ResolveMonster(MonsterSpecies species)
        {
            MonsterDefinition definition = null;
            if (monsterDefinitions != null)
            {
                for (int i = 0; i < monsterDefinitions.Length; i++)
                {
                    MonsterDefinition candidate = monsterDefinitions[i];
                    if (candidate != null && candidate.Species == species)
                    {
                        definition = candidate;
                        break;
                    }
                }
            }

            if (definition == null)
            {
                return new ResolvedMonster(
                    species,
                    Mathf.Max(0.01f, maxHp),
                    Mathf.Max(0f, roamingRadius),
                    dogAttackDamage,
                    dogWindUpSeconds,
                    dogAttackRange,
                    dogChaseRange,
                    dogGiveUpRange,
                    dogChaseSpeedMultiplier,
                    dogAttackCooldownSeconds);
            }

            return new ResolvedMonster(
                species,
                Mathf.Max(0.01f, definition.MaxHp),
                Mathf.Max(0f, definition.RoamingRadius),
                definition.AttackDamage,
                definition.WindUpSeconds,
                definition.AttackRange,
                definition.ChaseRange,
                definition.GiveUpRange,
                definition.ChaseSpeedMultiplier,
                definition.AttackCooldownSeconds);
        }

        private bool TryChooseSpawnPosition(
            Bounds planeBounds,
            float minX,
            float maxX,
            float minZ,
            float maxZ,
            float minimumDistanceSquared,
            out Vector3 position)
        {
            position = default;
            Vector3 origin = transform.position;
            for (int attempt = 0; attempt < MaxSpawnAttempts; attempt++)
            {
                Vector3 candidate = new Vector3(
                    UnityEngine.Random.Range(minX, maxX),
                    planeBounds.max.y,
                    UnityEngine.Random.Range(minZ, maxZ));
                if (HorizontalDistanceSquared(candidate, origin) >= minimumDistanceSquared)
                {
                    position = candidate;
                    return true;
                }
            }

            Vector3[] corners =
            {
                new Vector3(minX, planeBounds.max.y, minZ),
                new Vector3(minX, planeBounds.max.y, maxZ),
                new Vector3(maxX, planeBounds.max.y, minZ),
                new Vector3(maxX, planeBounds.max.y, maxZ)
            };
            for (int i = 0; i < corners.Length; i++)
            {
                if (HorizontalDistanceSquared(corners[i], origin) >= minimumDistanceSquared)
                {
                    position = corners[i];
                    return true;
                }
            }

            return false;
        }

        private static float HorizontalDistanceSquared(Vector3 first, Vector3 second)
        {
            float deltaX = first.x - second.x;
            float deltaZ = first.z - second.z;
            return deltaX * deltaX + deltaZ * deltaZ;
        }

        private NetWildMonster SpawnMonster(
            ResolvedMonster config,
            Vector3 position,
            Bounds planeBounds,
            bool isForestHorse = false)
        {
            GameObject monsterObject = Instantiate(netWildMonsterPrefab, position, Quaternion.identity);
            monsterObject.name = $"Net Wild {NetCombatRules.GetDisplayName(config.Species)}";
            NetworkObject networkObject = monsterObject.GetComponent<NetworkObject>();
            NetWildMonster monster = monsterObject.GetComponent<NetWildMonster>();
            if (networkObject == null || monster == null)
            {
                Destroy(monsterObject);
                return null;
            }

            monster.Configure(
                config.Species,
                config.MaxHp,
                config.RoamingRadius,
                planeBounds,
                config.AttackDamage,
                config.WindUpSeconds,
                config.AttackRange,
                config.ChaseRange,
                config.GiveUpRange,
                config.ChaseSpeedMultiplier,
                config.AttackCooldownSeconds);
            if (isForestHorse)
            {
                monster.ConfigureHorseHabitat(_gridManager, _landManager);
                monster.Lost += HandleHorseLost;
            }

            networkObject.Spawn();
            return monster;
        }

        private MonsterDefinition FindMonsterDefinition(MonsterSpecies species)
        {
            if (monsterDefinitions == null)
            {
                return null;
            }

            for (int i = 0; i < monsterDefinitions.Length; i++)
            {
                MonsterDefinition candidate = monsterDefinitions[i];
                if (candidate != null && candidate.Species == species)
                {
                    return candidate;
                }
            }

            return null;
        }

        private int ResolveHorsePopulationCount()
        {
            MonsterDefinition definition = FindMonsterDefinition(MonsterSpecies.Horse);
            return definition != null
                ? Mathf.Max(0, definition.PopulationCount)
                : Mathf.Max(0, horseCount);
        }

        private float ResolveHorseRespawnDelay()
        {
            MonsterDefinition definition = FindMonsterDefinition(MonsterSpecies.Horse);
            return definition != null
                ? Mathf.Max(0f, definition.RespawnDelaySeconds)
                : Mathf.Max(0f, horseRespawnDelaySeconds);
        }

        private void HandleHorseLost(NetWildMonster horse)
        {
            if (horse != null)
            {
                horse.Lost -= HandleHorseLost;
            }

            float delay = ResolveHorseRespawnDelay();
            _pendingHorseRespawns.Add(Time.time + delay);
            Debug.Log($"A wild horse was lost. Respawning in Forest in {delay:0.#} seconds.", this);
        }

        private void UpdateHorseRespawns()
        {
            for (int i = _pendingHorseRespawns.Count - 1; i >= 0; i--)
            {
                if (Time.time < _pendingHorseRespawns[i])
                {
                    continue;
                }

                if (SpawnHorseInForest() != null)
                {
                    _pendingHorseRespawns.RemoveAt(i);
                }
                else
                {
                    _pendingHorseRespawns[i] = Time.time + HorseSpawnRetrySeconds;
                }
            }
        }

        private NetWildMonster SpawnHorseInForest()
        {
            if (_gridManager == null || !_hasPlaneBounds)
            {
                return null;
            }

            if (!TryChooseForestPosition(out Vector3 spawnPosition))
            {
                if (!_waitingForForestLogged)
                {
                    _waitingForForestLogged = true;
                    Debug.Log(
                        "No open Forest position is available for a wild horse; retrying later.",
                        this);
                }

                return null;
            }

            _waitingForForestLogged = false;
            ResolvedMonster config = ResolveMonster(MonsterSpecies.Horse);
            Vector3 position = spawnPosition;
            position.y = _planeBounds.max.y + NetCombatRules.GetHeightOffset(MonsterSpecies.Horse);
            return SpawnMonster(config, position, _planeBounds, true);
        }

        private bool TryChooseForestPosition(out Vector3 position)
        {
            position = default;
            var forestTiles = new List<HexCoord>();
            foreach (KeyValuePair<HexCoord, HexTileData> entry in _gridManager.Tiles)
            {
                if (entry.Value.Biome == BiomeType.Forest && !entry.Value.IsOwned)
                {
                    forestTiles.Add(entry.Key);
                }
            }

            if (forestTiles.Count == 0)
            {
                return false;
            }

            NetPlayerCombat[] players = FindObjectsByType<NetPlayerCombat>(
                FindObjectsInactive.Exclude,
                FindObjectsSortMode.None);
            Vector3 fallbackPlayerPosition = transform.position;
            float minimumDistanceSquared =
                minimumPlayerSpawnDistance * minimumPlayerSpawnDistance;
            NetWildMonster.CollectActiveWallSegments(
                _landManager,
                _gridManager,
                _spawnWallSegments);
            bool hasFallback = false;
            Vector3 fallback = default;
            float safeRadius = _gridManager.HexRadius * ForestSpawnInset;
            for (int attempt = 0; attempt < MaxSpawnAttempts; attempt++)
            {
                HexCoord coord = forestTiles[UnityEngine.Random.Range(0, forestTiles.Count)];
                Vector3 center = _gridManager.HexToWorld(coord);
                Vector2 offset = UnityEngine.Random.insideUnitCircle * safeRadius;
                Vector3 candidate = new Vector3(
                    Mathf.Clamp(center.x + offset.x, _minX, _maxX),
                    _planeBounds.max.y,
                    Mathf.Clamp(center.z + offset.y, _minZ, _maxZ));
                if (!IsOpenForest(candidate) || IsEnclosedByPerimeter(candidate))
                {
                    continue;
                }

                fallback = candidate;
                hasFallback = true;
                if (IsFarEnoughFromPlayers(candidate, players, fallbackPlayerPosition, minimumDistanceSquared))
                {
                    position = candidate;
                    return true;
                }
            }

            if (hasFallback)
            {
                position = fallback;
            }

            return hasFallback;
        }

        private static bool IsFarEnoughFromPlayers(
            Vector3 candidate,
            NetPlayerCombat[] players,
            Vector3 fallbackPlayerPosition,
            float minimumDistanceSquared)
        {
            if (players == null || players.Length == 0)
            {
                return HorizontalDistanceSquared(candidate, fallbackPlayerPosition) >= minimumDistanceSquared;
            }

            for (int i = 0; i < players.Length; i++)
            {
                NetPlayerCombat player = players[i];
                if (player == null || !player.IsSpawned)
                {
                    continue;
                }

                if (HorizontalDistanceSquared(candidate, player.transform.position) < minimumDistanceSquared)
                {
                    return false;
                }
            }

            return true;
        }

        private bool IsOpenForest(Vector3 position)
        {
            return _gridManager != null &&
                   _gridManager.Tiles.TryGetValue(_gridManager.WorldToHex(position), out HexTileData tile) &&
                   tile.Biome == BiomeType.Forest &&
                   !tile.IsOwned;
        }

        private bool IsEnclosedByPerimeter(Vector3 position)
        {
            if (_landManager == null)
            {
                return false;
            }

            Vector3 checkPoint = new Vector3(position.x, _planeBounds.max.y + 1f, position.z);
            float escapeDistance =
                Mathf.Max(_maxX - _minX, _maxZ - _minZ) + _gridManager.HexRadius;
            for (int i = 0; i < 8; i++)
            {
                float angle = i * Mathf.PI * 0.25f;
                Vector3 escapePoint = checkPoint + new Vector3(
                    Mathf.Cos(angle) * escapeDistance,
                    0f,
                    Mathf.Sin(angle) * escapeDistance);
                if (!NetWildMonster.IsPathBlockedByWalls(_spawnWallSegments, checkPoint, escapePoint))
                {
                    return false;
                }
            }

            return true;
        }
    }
}
