using System;
using System.Collections.Generic;
using Civilization.World;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Civilization.Monsters
{
    /// <summary>
    /// Spawns a small group of easy-to-find wild monster placeholders.
    /// </summary>
    public sealed class MonsterSpawner : MonoBehaviour
    {
        private const int DefaultWildSpawnCount = 6;
        private const int MaxSpawnAttempts = 128;
        private const float ForestSpawnInset = 0.7f;
        private const float HorseSpawnRetrySeconds = 5f;

        private static readonly MonsterSpecies[] FallbackSpawnableSpecies =
        {
            MonsterSpecies.Bird,
            MonsterSpecies.Dog
        };

        private struct PendingHorseRespawn
        {
            public float ReadyTime;
        }

        private readonly struct ResolvedMonster
        {
            public ResolvedMonster(
                MonsterSpecies species,
                string displayName,
                float maxHp,
                float roamingRadius,
                int wildSpawnWeight,
                int populationCount,
                float respawnDelaySeconds,
                PrimitiveType primitiveType,
                Vector3 visualScale,
                float heightOffset,
                Color color,
                float attackDamage,
                float windUpSeconds,
                float attackRange,
                float chaseRange,
                float giveUpRange,
                float chaseSpeedMultiplier,
                float attackCooldownSeconds,
                float defenderAttackDamage,
                float defenderAttackIntervalSeconds)
            {
                Species = species;
                DisplayName = displayName;
                MaxHp = maxHp;
                RoamingRadius = roamingRadius;
                WildSpawnWeight = wildSpawnWeight;
                PopulationCount = populationCount;
                RespawnDelaySeconds = respawnDelaySeconds;
                PrimitiveType = primitiveType;
                VisualScale = visualScale;
                HeightOffset = heightOffset;
                Color = color;
                AttackDamage = attackDamage;
                WindUpSeconds = windUpSeconds;
                AttackRange = attackRange;
                ChaseRange = chaseRange;
                GiveUpRange = giveUpRange;
                ChaseSpeedMultiplier = chaseSpeedMultiplier;
                AttackCooldownSeconds = attackCooldownSeconds;
                DefenderAttackDamage = defenderAttackDamage;
                DefenderAttackIntervalSeconds = defenderAttackIntervalSeconds;
            }

            public MonsterSpecies Species { get; }
            public string DisplayName { get; }
            public float MaxHp { get; }
            public float RoamingRadius { get; }
            public int WildSpawnWeight { get; }
            public int PopulationCount { get; }
            public float RespawnDelaySeconds { get; }
            public PrimitiveType PrimitiveType { get; }
            public Vector3 VisualScale { get; }
            public float HeightOffset { get; }
            public Color Color { get; }
            public float AttackDamage { get; }
            public float WindUpSeconds { get; }
            public float AttackRange { get; }
            public float ChaseRange { get; }
            public float GiveUpRange { get; }
            public float ChaseSpeedMultiplier { get; }
            public float AttackCooldownSeconds { get; }
            public float DefenderAttackDamage { get; }
            public float DefenderAttackIntervalSeconds { get; }
        }

        [SerializeField] private bool enableSpawning = true;
        [SerializeField] private Transform playerTransform;
        [SerializeField, Min(1)] private int wildMonsterCount = DefaultWildSpawnCount;
        [SerializeField, Min(1f)] private float maxHp = 100f;
        [SerializeField, Min(0f)] private float roamingRadius = 3f;
        [SerializeField, Min(0f)] private float minimumPlayerSpawnDistance = 25f;
        [SerializeField, Min(0f)] private float spawnBoundaryPadding = 5f;
        [Header("Monster definitions")]
        [SerializeField] private MonsterDefinition[] monsterDefinitions = Array.Empty<MonsterDefinition>();

        [Header("Horses")]
        [SerializeField, Min(0)] private int horseCount = 3;
        [SerializeField, Min(0f)] private float horseRespawnDelaySeconds = 60f;

        [Header("Dog (wolf) combat")]
        [SerializeField, Min(0f)] private float dogAttackDamage = 10f;
        [SerializeField, Min(0.01f)] private float dogWindUpSeconds = 0.8f;
        [SerializeField, Min(0f)] private float dogAttackRange = 2.5f;
        [SerializeField, Min(0f)] private float dogChaseRange = 12f;
        [SerializeField, Min(0f)] private float dogGiveUpRange = 18f;
        [SerializeField, Min(0f)] private float dogChaseSpeedMultiplier = 1.8f;
        [SerializeField, Min(0f)] private float dogAttackCooldownSeconds = 0.6f;
        [SerializeField, Min(0f)] private float dogDefenderAttackDamage = 5f;
        [SerializeField, Min(0.01f)] private float dogDefenderAttackIntervalSeconds = 1.5f;

        private readonly List<PendingHorseRespawn> _pendingHorseRespawns = new();
        private HexGridManager _gridManager;
        private LandPurchaseManager _landPurchaseManager;
        private bool _waitingForForestLogged;
        private Bounds _planeBounds;
        private bool _hasPlaneBounds;
        private float _minX;
        private float _maxX;
        private float _minZ;
        private float _maxZ;

        private void Update()
        {
#if UNITY_EDITOR
            Keyboard keyboard = Keyboard.current;
            if (keyboard != null && keyboard.f4Key.wasPressedThisFrame)
            {
                SpawnDogNearPlayerForTesting();
            }
#endif
            UpdateHorseRespawns();
        }

        private void Start()
        {
            if (!enableSpawning)
            {
                return;
            }

            if (playerTransform == null)
            {
                playerTransform = transform;
            }

            if (!TryCachePlaneBounds())
            {
                return;
            }

            Bounds planeBounds = _planeBounds;
            float minimumDistanceSquared = minimumPlayerSpawnDistance * minimumPlayerSpawnDistance;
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
                Vector3 spawnPosition = ChooseSpawnPosition(
                    planeBounds,
                    _minX,
                    _maxX,
                    _minZ,
                    _maxZ,
                    minimumDistanceSquared);
                SpawnMonster(species, spawnPosition, planeBounds);
            }

            _gridManager = FindAnyObjectByType<HexGridManager>();
            if (_gridManager == null)
            {
                Debug.LogError("MonsterSpawner requires a HexGridManager to spawn horses in Forest.", this);
                return;
            }

            _landPurchaseManager = FindAnyObjectByType<LandPurchaseManager>();

            // Initial horses are queued for Update so restored territories and walls exist before checks.
            ResolvedMonster horseConfig = ResolveMonster(MonsterSpecies.Horse);
            for (int i = 0; i < horseConfig.PopulationCount; i++)
            {
                _pendingHorseRespawns.Add(new PendingHorseRespawn
                {
                    ReadyTime = Time.time
                });
            }
        }

        /// <summary>
        /// Resolves a configured monster definition by species, or null when none is assigned.
        /// </summary>
        public MonsterDefinition GetMonsterDefinition(MonsterSpecies species)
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
            PrimitiveType fallbackPrimitive;
            Vector3 fallbackScale;
            float fallbackHeightOffset;
            Color fallbackColor;
            switch (species)
            {
                case MonsterSpecies.Horse:
                    fallbackPrimitive = PrimitiveType.Cube;
                    fallbackScale = new Vector3(1.5f, 1.2f, 2f);
                    fallbackHeightOffset = 0.6f;
                    fallbackColor = new Color(0.45f, 0.24f, 0.1f);
                    break;
                case MonsterSpecies.Bird:
                    fallbackPrimitive = PrimitiveType.Sphere;
                    fallbackScale = Vector3.one * 0.8f;
                    fallbackHeightOffset = 2f;
                    fallbackColor = Color.cyan;
                    break;
                case MonsterSpecies.Dog:
                    fallbackPrimitive = PrimitiveType.Cube;
                    fallbackScale = new Vector3(1.2f, 0.9f, 1.4f);
                    fallbackHeightOffset = 0.45f;
                    fallbackColor = new Color(0.72f, 0.55f, 0.35f);
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(species), species, "Unsupported spawn species.");
            }

            MonsterDefinition definition = GetMonsterDefinition(species);
            if (definition == null)
            {
                return new ResolvedMonster(
                    species,
                    species.ToString(),
                    Mathf.Max(0.01f, maxHp),
                    Mathf.Max(0f, roamingRadius),
                    0,
                    species == MonsterSpecies.Horse ? Mathf.Max(0, horseCount) : 0,
                    species == MonsterSpecies.Horse ? Mathf.Max(0f, horseRespawnDelaySeconds) : 0f,
                    fallbackPrimitive,
                    fallbackScale,
                    fallbackHeightOffset,
                    fallbackColor,
                    dogAttackDamage,
                    dogWindUpSeconds,
                    dogAttackRange,
                    dogChaseRange,
                    dogGiveUpRange,
                    dogChaseSpeedMultiplier,
                    dogAttackCooldownSeconds,
                    dogDefenderAttackDamage,
                    dogDefenderAttackIntervalSeconds);
            }

            return new ResolvedMonster(
                species,
                string.IsNullOrWhiteSpace(definition.DisplayName)
                    ? species.ToString()
                    : definition.DisplayName,
                Mathf.Max(0.01f, definition.MaxHp),
                Mathf.Max(0f, definition.RoamingRadius),
                Mathf.Max(0, definition.WildSpawnWeight),
                Mathf.Max(0, definition.PopulationCount),
                Mathf.Max(0f, definition.RespawnDelaySeconds),
                definition.PrimitiveType,
                definition.VisualScale,
                Mathf.Max(0f, definition.HeightOffset),
                definition.Color,
                definition.AttackDamage,
                definition.WindUpSeconds,
                definition.AttackRange,
                definition.ChaseRange,
                definition.GiveUpRange,
                definition.ChaseSpeedMultiplier,
                definition.AttackCooldownSeconds,
                definition.DefenderAttackDamage,
                definition.DefenderAttackIntervalSeconds);
        }

        private bool TryCachePlaneBounds(bool throwOnFailure = true)
        {
            GameObject plane = GameObject.Find("Plane (1)");
            Renderer planeRenderer = plane != null ? plane.GetComponent<Renderer>() : null;
            if (planeRenderer == null)
            {
                const string message = "MonsterSpawner requires Plane (1) with a Renderer.";
                if (throwOnFailure)
                {
                    throw new InvalidOperationException(message);
                }

                Debug.LogWarning(message, this);
                return false;
            }

            if (minimumPlayerSpawnDistance < 0f ||
                float.IsNaN(minimumPlayerSpawnDistance) ||
                float.IsInfinity(minimumPlayerSpawnDistance) ||
                spawnBoundaryPadding < 0f ||
                float.IsNaN(spawnBoundaryPadding) ||
                float.IsInfinity(spawnBoundaryPadding))
            {
                const string message = "Spawn distance and boundary padding must be finite and non-negative.";
                if (throwOnFailure)
                {
                    throw new InvalidOperationException(message);
                }

                Debug.LogWarning(message, this);
                return false;
            }

            Bounds planeBounds = planeRenderer.bounds;
            float minX = planeBounds.min.x + spawnBoundaryPadding;
            float maxX = planeBounds.max.x - spawnBoundaryPadding;
            float minZ = planeBounds.min.z + spawnBoundaryPadding;
            float maxZ = planeBounds.max.z - spawnBoundaryPadding;
            if (minX >= maxX || minZ >= maxZ)
            {
                const string message = "Spawn boundary padding leaves no usable area on Plane (1).";
                if (throwOnFailure)
                {
                    throw new InvalidOperationException(message);
                }

                Debug.LogWarning(message, this);
                return false;
            }

            float farthestX = Mathf.Max(
                Mathf.Abs(playerTransform.position.x - minX),
                Mathf.Abs(playerTransform.position.x - maxX));
            float farthestZ = Mathf.Max(
                Mathf.Abs(playerTransform.position.z - minZ),
                Mathf.Abs(playerTransform.position.z - maxZ));
            float minimumDistanceSquared = minimumPlayerSpawnDistance * minimumPlayerSpawnDistance;
            if (farthestX * farthestX + farthestZ * farthestZ < minimumDistanceSquared)
            {
                const string message = "Plane (1) is too small to satisfy the minimum player spawn distance.";
                if (throwOnFailure)
                {
                    throw new InvalidOperationException(message);
                }

                Debug.LogWarning(message, this);
                return false;
            }

            _planeBounds = planeBounds;
            _minX = minX;
            _maxX = maxX;
            _minZ = minZ;
            _maxZ = maxZ;
            _hasPlaneBounds = true;
            return true;
        }

        private Vector3 ChooseSpawnPosition(
            Bounds planeBounds,
            float minX,
            float maxX,
            float minZ,
            float maxZ,
            float minimumDistanceSquared)
        {
            for (int attempt = 0; attempt < MaxSpawnAttempts; attempt++)
            {
                Vector3 candidate = new Vector3(
                    UnityEngine.Random.Range(minX, maxX),
                    planeBounds.max.y,
                    UnityEngine.Random.Range(minZ, maxZ));
                if (HorizontalDistanceSquared(candidate, playerTransform.position) >= minimumDistanceSquared)
                {
                    return candidate;
                }
            }

            Vector3[] corners =
            {
                new Vector3(minX, planeBounds.max.y, minZ),
                new Vector3(minX, planeBounds.max.y, maxZ),
                new Vector3(maxX, planeBounds.max.y, minZ),
                new Vector3(maxX, planeBounds.max.y, maxZ)
            };
            foreach (Vector3 corner in corners)
            {
                if (HorizontalDistanceSquared(corner, playerTransform.position) >= minimumDistanceSquared)
                {
                    return corner;
                }
            }

            throw new InvalidOperationException("Could not find a spawn position far enough from the player.");
        }

        private static float HorizontalDistanceSquared(Vector3 first, Vector3 second)
        {
            float deltaX = first.x - second.x;
            float deltaZ = first.z - second.z;
            return deltaX * deltaX + deltaZ * deltaZ;
        }

        private WildMonster SpawnMonster(MonsterSpecies species, Vector3 position, Bounds planeBounds)
        {
            ResolvedMonster config = ResolveMonster(species);
            position.y += config.HeightOffset;
            GameObject monsterObject = GameObject.CreatePrimitive(config.PrimitiveType);
            monsterObject.name = $"Wild {config.DisplayName}";
            monsterObject.transform.position = position;
            monsterObject.transform.localScale = config.VisualScale;
            monsterObject.GetComponent<Renderer>().material.color = config.Color;

            WildMonster monster = monsterObject.AddComponent<WildMonster>();
            monster.Initialize(species, config.MaxHp, config.RoamingRadius, playerTransform, planeBounds);
            monster.ConfigureDogCombat(
                config.AttackDamage,
                config.WindUpSeconds,
                config.AttackRange,
                config.ChaseRange,
                config.GiveUpRange,
                config.ChaseSpeedMultiplier,
                config.AttackCooldownSeconds,
                config.DefenderAttackDamage,
                config.DefenderAttackIntervalSeconds);
            return monster;
        }

        private WildMonster SpawnHorseInForest()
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
                    Debug.Log("No open Forest position is available for a wild horse; retrying later.", this);
                }
                return null;
            }

            _waitingForForestLogged = false;
            return SpawnWildHorse(spawnPosition);
        }

        private WildMonster SpawnWildHorse(Vector3 spawnPosition)
        {
            WildMonster horse = SpawnMonster(MonsterSpecies.Horse, spawnPosition, _planeBounds);
            horse.ConfigureForestHabitat(_gridManager);
            horse.Lost += HandleHorseLost;
            return horse;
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

            Vector3 playerPosition = playerTransform != null ? playerTransform.position : transform.position;
            float minimumDistanceSquared = minimumPlayerSpawnDistance * minimumPlayerSpawnDistance;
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
                if (HorizontalDistanceSquared(candidate, playerPosition) >= minimumDistanceSquared)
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

        private bool IsOpenForest(Vector3 position)
        {
            return _gridManager != null &&
                   _gridManager.Tiles.TryGetValue(_gridManager.WorldToHex(position), out HexTileData tile) &&
                   tile.Biome == BiomeType.Forest &&
                   !tile.IsOwned;
        }

        private bool IsEnclosedByPerimeter(Vector3 position)
        {
            if (_landPurchaseManager == null)
            {
                return false;
            }

            Vector3 checkPoint = new Vector3(position.x, _planeBounds.max.y + 1f, position.z);
            float escapeDistance = Mathf.Max(_maxX - _minX, _maxZ - _minZ) + _gridManager.HexRadius;
            for (int i = 0; i < 8; i++)
            {
                float angle = i * Mathf.PI * 0.25f;
                Vector3 escapePoint = checkPoint + new Vector3(
                    Mathf.Cos(angle) * escapeDistance,
                    0f,
                    Mathf.Sin(angle) * escapeDistance);
                if (!_landPurchaseManager.IsMonsterBlockedByPerimeter(checkPoint, escapePoint))
                {
                    return false;
                }
            }

            return true;
        }

        private void HandleHorseLost(WildMonster horse)
        {
            float delay = Mathf.Max(0f, ResolveMonster(MonsterSpecies.Horse).RespawnDelaySeconds);
            _pendingHorseRespawns.Add(new PendingHorseRespawn
            {
                ReadyTime = Time.time + delay
            });
            Debug.Log($"A wild horse was lost. Respawning in Forest in {delay:0.#} seconds.", this);
        }

        private void UpdateHorseRespawns()
        {
            for (int i = _pendingHorseRespawns.Count - 1; i >= 0; i--)
            {
                PendingHorseRespawn pending = _pendingHorseRespawns[i];
                if (Time.time < pending.ReadyTime)
                {
                    continue;
                }

                if (SpawnHorseInForest() != null)
                {
                    _pendingHorseRespawns.RemoveAt(i);
                }
                else
                {
                    pending.ReadyTime = Time.time + HorseSpawnRetrySeconds;
                    _pendingHorseRespawns[i] = pending;
                }
            }
        }

#if UNITY_EDITOR
        /// <summary>
        /// Spawns an Editor-only test Dog a short distance in front of the player.
        /// </summary>
        public void SpawnDogNearPlayerForTesting()
        {
            if (playerTransform == null)
            {
                playerTransform = transform;
            }

            if (!_hasPlaneBounds && !TryCachePlaneBounds(false))
            {
                return;
            }

            Vector3 forward = GetFlatForward();
            Bounds planeBounds = _planeBounds;
            Vector3 position = playerTransform.position + forward.normalized * 6f;
            position.x = Mathf.Clamp(position.x, _minX, _maxX);
            position.z = Mathf.Clamp(position.z, _minZ, _maxZ);
            position.y = planeBounds.max.y;
            SpawnMonster(MonsterSpecies.Dog, position, planeBounds);
            Debug.Log("Spawned an Editor-only test Dog near the player (F4).", this);
        }
#endif

        private Vector3 GetFlatForward()
        {
            Vector3 forward = playerTransform.forward;
            forward.y = 0f;
            if (forward.sqrMagnitude < 0.001f)
            {
                return Vector3.forward;
            }

            return forward.normalized;
        }
    }
}
