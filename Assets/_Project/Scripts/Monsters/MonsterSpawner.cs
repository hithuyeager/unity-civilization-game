using System;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Civilization.Monsters
{
    /// <summary>
    /// Spawns a small group of easy-to-find wild monster placeholders.
    /// </summary>
    public sealed class MonsterSpawner : MonoBehaviour
    {
        private const int SpawnCount = 6;
        private const int MaxSpawnAttempts = 128;

        private static readonly MonsterSpecies[] SpawnableSpecies =
        {
            MonsterSpecies.Horse,
            MonsterSpecies.Bird,
            MonsterSpecies.Dog
        };

        [SerializeField] private bool enableSpawning = true;
        [SerializeField] private Transform playerTransform;
        [SerializeField, Min(1f)] private float maxHp = 100f;
        [SerializeField, Min(0f)] private float roamingRadius = 3f;
        [SerializeField, Min(0f)] private float minimumPlayerSpawnDistance = 25f;
        [SerializeField, Min(0f)] private float spawnBoundaryPadding = 5f;

        [Header("Dog (wolf) combat")]
        [SerializeField, Min(0f)] private float dogAttackDamage = 10f;
        [SerializeField, Min(0.01f)] private float dogWindUpSeconds = 0.8f;
        [SerializeField, Min(0f)] private float dogAttackRange = 2.5f;
        [SerializeField, Min(0f)] private float dogChaseRange = 12f;
        [SerializeField, Min(0f)] private float dogGiveUpRange = 18f;
        [SerializeField, Min(0f)] private float dogChaseSpeedMultiplier = 1.8f;
        [SerializeField, Min(0f)] private float dogAttackCooldownSeconds = 0.6f;

#if UNITY_EDITOR
        private void Update()
        {
            Keyboard keyboard = Keyboard.current;
            if (keyboard != null && keyboard.f4Key.wasPressedThisFrame)
            {
                SpawnDogNearPlayerForTesting();
            }
        }
#endif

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

            GameObject plane = GameObject.Find("Plane (1)");
            Renderer planeRenderer = plane != null ? plane.GetComponent<Renderer>() : null;
            if (planeRenderer == null)
            {
                throw new InvalidOperationException("MonsterSpawner requires Plane (1) with a Renderer.");
            }

            if (minimumPlayerSpawnDistance < 0f ||
                float.IsNaN(minimumPlayerSpawnDistance) ||
                float.IsInfinity(minimumPlayerSpawnDistance) ||
                spawnBoundaryPadding < 0f ||
                float.IsNaN(spawnBoundaryPadding) ||
                float.IsInfinity(spawnBoundaryPadding))
            {
                throw new InvalidOperationException("Spawn distance and boundary padding must be finite and non-negative.");
            }

            Bounds planeBounds = planeRenderer.bounds;
            float minX = planeBounds.min.x + spawnBoundaryPadding;
            float maxX = planeBounds.max.x - spawnBoundaryPadding;
            float minZ = planeBounds.min.z + spawnBoundaryPadding;
            float maxZ = planeBounds.max.z - spawnBoundaryPadding;
            if (minX >= maxX || minZ >= maxZ)
            {
                throw new InvalidOperationException("Spawn boundary padding leaves no usable area on Plane (1).");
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
                throw new InvalidOperationException("Plane (1) is too small to satisfy the minimum player spawn distance.");
            }

            for (int i = 0; i < SpawnCount; i++)
            {
                MonsterSpecies species = i == 0
                    ? MonsterSpecies.Dog
                    : SpawnableSpecies[UnityEngine.Random.Range(0, SpawnableSpecies.Length)];
                Vector3 spawnPosition = ChooseSpawnPosition(
                    planeBounds,
                    minX,
                    maxX,
                    minZ,
                    maxZ,
                    minimumDistanceSquared);
                SpawnMonster(species, spawnPosition, planeBounds);
            }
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

        /// <summary>
        /// Gets the playfield bounds from Plane (1) for raid spawning and clamping.
        /// </summary>
        public bool TryGetPlayfieldBounds(out Bounds planeBounds)
        {
            planeBounds = default;
            GameObject plane = GameObject.Find("Plane (1)");
            if (plane == null)
            {
                return false;
            }

            Renderer planeRenderer = plane.GetComponent<Renderer>();
            if (planeRenderer == null)
            {
                return false;
            }

            planeBounds = planeRenderer.bounds;
            return true;
        }

        /// <summary>
        /// Spawns a raid Dog at the supplied ground position with raid-specific stats.
        /// </summary>
        public WildMonster SpawnRaidDog(
            Vector3 groundPosition,
            Bounds planeBounds,
            float maxHp,
            float damage,
            float windUpDuration,
            float range,
            float cooldown,
            float chaseSpeedMultiplier,
            float moveSpeed,
            float leaveSeconds)
        {
            if (playerTransform == null)
            {
                playerTransform = transform;
            }

            Vector3 position = groundPosition;
            position.y = planeBounds.max.y + 0.45f;
            GameObject monsterObject = GameObject.CreatePrimitive(PrimitiveType.Cube);
            monsterObject.name = "Raid Dog";
            monsterObject.transform.position = position;
            monsterObject.transform.localScale = new Vector3(1.2f, 0.9f, 1.4f);
            monsterObject.GetComponent<Renderer>().material.color = new Color(0.72f, 0.32f, 0.25f);

            WildMonster monster = monsterObject.AddComponent<WildMonster>();
            monster.Initialize(MonsterSpecies.Dog, maxHp, 2f, playerTransform, planeBounds);
            monster.ConfigureDogCombat(
                damage,
                windUpDuration,
                range,
                0f,
                0f,
                chaseSpeedMultiplier,
                cooldown);
            monster.ConfigureRaidDog(leaveSeconds, moveSpeed);
            return monster;
        }

        private void SpawnMonster(MonsterSpecies species, Vector3 position, Bounds planeBounds)
        {
            PrimitiveType primitiveType;
            Vector3 scale;
            float heightOffset;
            Color color;
            switch (species)
            {
                case MonsterSpecies.Horse:
                    primitiveType = PrimitiveType.Cube;
                    scale = new Vector3(1.5f, 1.2f, 2f);
                    heightOffset = 0.6f;
                    color = new Color(0.45f, 0.24f, 0.1f);
                    break;
                case MonsterSpecies.Bird:
                    primitiveType = PrimitiveType.Sphere;
                    scale = Vector3.one * 0.8f;
                    heightOffset = 2f;
                    color = Color.cyan;
                    break;
                case MonsterSpecies.Dog:
                    primitiveType = PrimitiveType.Cube;
                    scale = new Vector3(1.2f, 0.9f, 1.4f);
                    heightOffset = 0.45f;
                    color = new Color(0.72f, 0.55f, 0.35f);
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(species), species, "Unsupported spawn species.");
            }

            position.y += heightOffset;
            GameObject monsterObject = GameObject.CreatePrimitive(primitiveType);
            monsterObject.name = $"Wild {species}";
            monsterObject.transform.position = position;
            monsterObject.transform.localScale = scale;
            monsterObject.GetComponent<Renderer>().material.color = color;

            WildMonster monster = monsterObject.AddComponent<WildMonster>();
            monster.Initialize(species, maxHp, roamingRadius, playerTransform, planeBounds);
            monster.ConfigureDogCombat(
                dogAttackDamage,
                dogWindUpSeconds,
                dogAttackRange,
                dogChaseRange,
                dogGiveUpRange,
                dogChaseSpeedMultiplier,
                dogAttackCooldownSeconds);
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

            GameObject plane = GameObject.Find("Plane (1)");
            Renderer planeRenderer = plane != null ? plane.GetComponent<Renderer>() : null;
            if (planeRenderer == null)
            {
                Debug.LogWarning("Cannot spawn a test Dog without Plane (1).", this);
                return;
            }

            Bounds planeBounds = planeRenderer.bounds;
            float padding = Mathf.Max(0f, spawnBoundaryPadding);
            Vector3 forward = playerTransform.forward;
            forward.y = 0f;
            if (forward.sqrMagnitude < 0.001f)
            {
                forward = Vector3.forward;
            }

            Vector3 position = playerTransform.position + forward.normalized * 6f;
            position.x = Mathf.Clamp(position.x, planeBounds.min.x + padding, planeBounds.max.x - padding);
            position.z = Mathf.Clamp(position.z, planeBounds.min.z + padding, planeBounds.max.z - padding);
            position.y = planeBounds.max.y;
            SpawnMonster(MonsterSpecies.Dog, position, planeBounds);
            Debug.Log("Spawned an Editor-only test Dog near the player (F4).", this);
        }
#endif
    }
}
