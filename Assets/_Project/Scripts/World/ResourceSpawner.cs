using System.Collections.Generic;
using Civilization.Core;
using UnityEngine;

namespace Civilization.World
{
    /// <summary>
    /// Creates lightweight primitive resource nodes scattered across the generated hex regions.
    /// </summary>
    public sealed class ResourceSpawner : MonoBehaviour
    {
        private readonly struct ResourceOption
        {
            public ResourceOption(ResourceType type, int weight)
            {
                Type = type;
                Weight = weight;
            }

            public ResourceType Type { get; }
            public int Weight { get; }
        }

        private readonly struct ResourceVisual
        {
            public ResourceVisual(PrimitiveType primitiveType, Color color)
            {
                PrimitiveType = primitiveType;
                Color = color;
            }

            public PrimitiveType PrimitiveType { get; }
            public Color Color { get; }
        }

        private struct DeterministicRandom
        {
            private ulong _state;

            public DeterministicRandom(ulong seed)
            {
                _state = seed;
            }

            public ulong NextUInt64()
            {
                unchecked
                {
                    ulong z = _state += 0x9E3779B97F4A7C15UL;
                    z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
                    z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
                    return z ^ (z >> 31);
                }
            }

            public float NextFloat()
            {
                return (NextUInt64() >> 40) * (1f / 16777216f);
            }

            public int NextInt(int minInclusive, int maxExclusive)
            {
                if (maxExclusive <= minInclusive)
                {
                    return minInclusive;
                }

                ulong range = (ulong)(maxExclusive - minInclusive);
                return minInclusive + (int)(NextUInt64() % range);
            }
        }

        private static readonly ResourceOption[] GrasslandOptions =
        {
            new ResourceOption(ResourceType.Berries, 1)
        };

        private static readonly ResourceOption[] ForestOptions =
        {
            new ResourceOption(ResourceType.Wood, 50),
            new ResourceOption(ResourceType.Berries, 30),
            new ResourceOption(ResourceType.HealingHerb, 20)
        };

        private static readonly ResourceOption[] RiverLakeOptions =
        {
            new ResourceOption(ResourceType.Water, 1)
        };

        [SerializeField] private HexGridManager gridManager;
        [SerializeField, Min(0.1f)] private float nodeSize = 1.5f;
        [Header("Amount Per Node")]
        [SerializeField, Min(1)] private int berriesAmountPerNode = 25;
        [SerializeField, Min(1)] private int woodAmountPerNode = 30;
        [SerializeField, Min(1)] private int waterAmountPerNode = 30;
        [SerializeField, Min(1)] private int coalAmountPerNode = 15;
        [SerializeField, Min(1)] private int goldAmountPerNode = 5;
        [SerializeField, Min(1)] private int healingHerbAmountPerNode = 25;
        [Header("Scattering")]
        [SerializeField, Range(0f, 1f)] private float nodeDensity = 0.8f;
        [SerializeField, Range(1, 3)] private int minNodesPerHex = 1;
        [SerializeField, Range(1, 3)] private int maxNodesPerHex = 3;
        [SerializeField, Min(0f)] private float nodeSpacing = 3.5f;
        [SerializeField, Min(0f)] private float refillDelaySeconds = 300f;
        [SerializeField] private int worldSeed = 30;

        private void OnValidate()
        {
            if (minNodesPerHex < 1)
            {
                minNodesPerHex = 1;
            }

            if (maxNodesPerHex < minNodesPerHex)
            {
                maxNodesPerHex = minNodesPerHex;
            }

            if (maxNodesPerHex > 3)
            {
                maxNodesPerHex = 3;
                minNodesPerHex = Mathf.Min(minNodesPerHex, maxNodesPerHex);
            }
        }

        private void Start()
        {
            if (gridManager == null)
            {
                Debug.LogError("ResourceSpawner requires a HexGridManager reference.", this);
                return;
            }

            int minNodes = Mathf.Clamp(minNodesPerHex, 1, 3);
            int maxNodes = Mathf.Clamp(maxNodesPerHex, minNodes, 3);
            float density = Mathf.Clamp01(nodeDensity);
            float refillDelay = Mathf.Max(0f, refillDelaySeconds);

            var coords = new List<HexCoord>(gridManager.Tiles.Keys);
            coords.Sort((a, b) =>
            {
                int qComparison = a.q.CompareTo(b.q);
                return qComparison != 0 ? qComparison : a.r.CompareTo(b.r);
            });

            int densityThreshold = Mathf.Clamp(Mathf.RoundToInt(density * 10000f), 0, 10000);
            HashSet<HexCoord> goldMountainHexes = SelectGoldMountainHexes(coords, densityThreshold);
            for (int i = 0; i < coords.Count; i++)
            {
                HexCoord coord = coords[i];
                if (!gridManager.Tiles.TryGetValue(coord, out HexTileData tile))
                {
                    continue;
                }

                SpawnForTile(
                    coord,
                    tile.Biome,
                    minNodes,
                    maxNodes,
                    density,
                    refillDelay,
                    goldMountainHexes.Contains(coord));
            }
        }

        private HashSet<HexCoord> SelectGoldMountainHexes(
            List<HexCoord> coords,
            int densityThreshold)
        {
            var candidates = new List<KeyValuePair<HexCoord, float>>();
            for (int i = 0; i < coords.Count; i++)
            {
                HexCoord coord = coords[i];
                if (!gridManager.Tiles.TryGetValue(coord, out HexTileData tile) ||
                    tile.Biome != BiomeType.Mountain)
                {
                    continue;
                }

                var densityRng = new DeterministicRandom(MakeHexSeed(worldSeed, coord));
                if (densityRng.NextInt(0, 10000) >= densityThreshold)
                {
                    continue;
                }

                var goldRng = new DeterministicRandom(MakeGoldSeed(worldSeed, coord));
                candidates.Add(new KeyValuePair<HexCoord, float>(coord, goldRng.NextFloat()));
            }

            candidates.Sort((a, b) =>
            {
                int scoreComparison = a.Value.CompareTo(b.Value);
                if (scoreComparison != 0)
                {
                    return scoreComparison;
                }

                int qComparison = a.Key.q.CompareTo(b.Key.q);
                return qComparison != 0 ? qComparison : a.Key.r.CompareTo(b.Key.r);
            });

            int goldHexCount = Mathf.RoundToInt(candidates.Count / 3f);
            var goldHexes = new HashSet<HexCoord>();
            for (int i = 0; i < goldHexCount; i++)
            {
                goldHexes.Add(candidates[i].Key);
            }

            return goldHexes;
        }

        private void SpawnForTile(
            HexCoord coord,
            BiomeType biome,
            int minNodes,
            int maxNodes,
            float density,
            float refillDelay,
            bool includeGold)
        {
            var rng = new DeterministicRandom(MakeHexSeed(worldSeed, coord));
            int densityThreshold = Mathf.Clamp(Mathf.RoundToInt(density * 10000f), 0, 10000);
            if (rng.NextInt(0, 10000) >= densityThreshold)
            {
                return;
            }

            int nodeCount = rng.NextInt(minNodes, maxNodes + 1);
            ResourceType[] chosenTypes = ChooseResourceTypes(coord, biome, nodeCount, includeGold, ref rng);

            Vector3 center = gridManager.HexToWorld(coord);
            center.y = HexGridManager.RegionGroundY;
            float maxOffset = Mathf.Max(
                0f,
                gridManager.HexRadius * Mathf.Sqrt(3f) * 0.5f - nodeSize - 2f);
            float minimumSpacing = Mathf.Max(nodeSize * 1.5f, nodeSpacing);
            var offsets = new List<Vector2>(nodeCount);
            for (int i = 0; i < nodeCount; i++)
            {
                Vector2 offset = PickOffset(ref rng, offsets, maxOffset, minimumSpacing);
                offsets.Add(offset);
                SpawnNode(chosenTypes[i], center, offset, refillDelay);
            }
        }

        private ResourceType[] ChooseResourceTypes(
            HexCoord coord,
            BiomeType biome,
            int nodeCount,
            bool includeGold,
            ref DeterministicRandom rng)
        {
            var chosenTypes = new ResourceType[nodeCount];
            if (biome == BiomeType.Mountain)
            {
                for (int i = 0; i < nodeCount; i++)
                {
                    chosenTypes[i] = ResourceType.Coal;
                }

                if (includeGold && nodeCount > 0)
                {
                    var goldRng = new DeterministicRandom(MakeGoldSeed(worldSeed, coord));
                    chosenTypes[goldRng.NextInt(0, nodeCount)] = ResourceType.Gold;
                }

                return chosenTypes;
            }

            ResourceOption[] options = GetOptions(biome);
            int totalWeight = 0;
            for (int i = 0; i < options.Length; i++)
            {
                totalWeight += options[i].Weight;
            }

            var chosen = new List<ResourceType>(nodeCount);
            for (int i = 0; i < nodeCount; i++)
            {
                ResourceType type = PickResource(options, totalWeight, chosen, ref rng);
                chosenTypes[i] = type;
                chosen.Add(type);
            }

            return chosenTypes;
        }

        private static ResourceType PickResource(
            ResourceOption[] options,
            int totalWeight,
            List<ResourceType> alreadyChosen,
            ref DeterministicRandom rng)
        {
            ResourceType fallback = options[0].Type;
            for (int attempt = 0; attempt < 8; attempt++)
            {
                int roll = rng.NextInt(0, totalWeight);
                ResourceType picked = options[0].Type;
                for (int i = 0; i < options.Length; i++)
                {
                    if (roll < options[i].Weight)
                    {
                        picked = options[i].Type;
                        break;
                    }

                    roll -= options[i].Weight;
                }

                if (attempt == 0)
                {
                    fallback = picked;
                }

                if (alreadyChosen.Count >= options.Length || !alreadyChosen.Contains(picked))
                {
                    return picked;
                }
            }

            return fallback;
        }

        private static Vector2 PickOffset(
            ref DeterministicRandom rng,
            List<Vector2> existingOffsets,
            float maxOffset,
            float minimumSpacing)
        {
            float minimumSpacingSquared = minimumSpacing * minimumSpacing;
            Vector2 candidate = Vector2.zero;
            for (int attempt = 0; attempt < 32; attempt++)
            {
                float angle = rng.NextFloat() * Mathf.PI * 2f;
                float radius = maxOffset * Mathf.Sqrt(rng.NextFloat());
                candidate = new Vector2(
                    Mathf.Cos(angle) * radius,
                    Mathf.Sin(angle) * radius);

                bool clear = true;
                for (int i = 0; i < existingOffsets.Count; i++)
                {
                    if ((existingOffsets[i] - candidate).sqrMagnitude < minimumSpacingSquared)
                    {
                        clear = false;
                        break;
                    }
                }

                if (clear)
                {
                    return candidate;
                }
            }

            return candidate;
        }

        private void SpawnNode(
            ResourceType resourceType,
            Vector3 tileCenter,
            Vector2 offset,
            float refillDelay)
        {
            ResourceVisual visual = GetVisual(resourceType);
            GameObject nodeObject = GameObject.CreatePrimitive(visual.PrimitiveType);
            nodeObject.name = $"{resourceType} Resource Node";
            nodeObject.transform.SetParent(transform, true);
            nodeObject.transform.position = new Vector3(
                tileCenter.x + offset.x,
                tileCenter.y + nodeSize * 0.5f,
                tileCenter.z + offset.y);
            nodeObject.transform.localScale = visual.PrimitiveType == PrimitiveType.Cylinder
                ? new Vector3(nodeSize, nodeSize * 0.5f, nodeSize)
                : visual.PrimitiveType == PrimitiveType.Sphere
                    ? new Vector3(nodeSize, nodeSize * 0.8f, nodeSize)
                    : visual.PrimitiveType == PrimitiveType.Capsule
                        ? new Vector3(nodeSize * 0.55f, nodeSize, nodeSize * 0.55f)
                        : Vector3.one * nodeSize;

            Renderer nodeRenderer = nodeObject.GetComponent<Renderer>();
            nodeRenderer.material.color = visual.Color;

            ResourceNode node = nodeObject.AddComponent<ResourceNode>();
            node.Initialize(ItemIds.ForResource(resourceType), GetAmountPerNode(resourceType), refillDelay);
        }

        private int GetAmountPerNode(ResourceType resourceType)
        {
            return resourceType switch
            {
                ResourceType.Berries => berriesAmountPerNode,
                ResourceType.Wood => woodAmountPerNode,
                ResourceType.Water => waterAmountPerNode,
                ResourceType.Coal => coalAmountPerNode,
                ResourceType.Gold => goldAmountPerNode,
                ResourceType.HealingHerb => healingHerbAmountPerNode,
                _ => 0
            };
        }

        private static ResourceOption[] GetOptions(BiomeType biome)
        {
            return biome switch
            {
                BiomeType.Forest => ForestOptions,
                BiomeType.RiverLake => RiverLakeOptions,
                _ => GrasslandOptions
            };
        }

        private static ResourceVisual GetVisual(ResourceType resourceType)
        {
            return resourceType switch
            {
                ResourceType.Water => new ResourceVisual(PrimitiveType.Cylinder, new Color(0.1f, 0.45f, 0.9f)),
                ResourceType.Wood => new ResourceVisual(PrimitiveType.Cylinder, new Color(0.45f, 0.24f, 0.1f)),
                ResourceType.Coal => new ResourceVisual(PrimitiveType.Cube, new Color(0.2f, 0.2f, 0.2f)),
                ResourceType.Gold => new ResourceVisual(PrimitiveType.Cube, new Color(1f, 0.84f, 0.1f)),
                ResourceType.Berries => new ResourceVisual(PrimitiveType.Sphere, new Color(0.72f, 0.16f, 0.24f)),
                ResourceType.HealingHerb => new ResourceVisual(PrimitiveType.Capsule, new Color(0.25f, 0.68f, 0.26f)),
                _ => new ResourceVisual(PrimitiveType.Cube, Color.white)
            };
        }

        private static ulong MakeGoldSeed(int seed, HexCoord coord)
        {
            unchecked
            {
                return MakeHexSeed(seed ^ 0x6A09E667, coord);
            }
        }

        private static ulong MakeHexSeed(int seed, HexCoord coord)
        {
            unchecked
            {
                ulong hash = (ulong)(uint)seed;
                hash ^= (ulong)(uint)coord.q * 0xD1B54A32D192ED03UL;
                hash = Mix(hash);
                hash ^= (ulong)(uint)coord.r * 0x94D049BB133111EBUL;
                return Mix(hash);
            }
        }

        private static ulong Mix(ulong value)
        {
            unchecked
            {
                value = (value ^ (value >> 30)) * 0xBF58476D1CE4E5B9UL;
                value = (value ^ (value >> 27)) * 0x94D049BB133111EBUL;
                return value ^ (value >> 31);
            }
        }
    }
}
