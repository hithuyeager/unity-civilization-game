using System;
using UnityEngine;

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
                MonsterSpecies species = SpawnableSpecies[UnityEngine.Random.Range(0, SpawnableSpecies.Length)];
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
        }
    }
}
