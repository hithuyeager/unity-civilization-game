using Civilization.Core;
using UnityEngine;

namespace Civilization.World
{
    /// <summary>
    /// Creates lightweight primitive resource nodes based on the generated hex biomes.
    /// </summary>
    public sealed class ResourceSpawner : MonoBehaviour
    {
        [SerializeField] private HexGridManager gridManager;
        [SerializeField, Min(0.1f)] private float nodeSize = 1.5f;
        [SerializeField, Min(1)] private int amountPerNode = 25;

        private void Start()
        {
            if (gridManager == null)
            {
                Debug.LogError("ResourceSpawner requires a HexGridManager reference.", this);
                return;
            }

            foreach (var tileEntry in gridManager.Tiles)
            {
                SpawnForTile(tileEntry.Key, tileEntry.Value.Biome);
            }
        }

        private void SpawnForTile(HexCoord coord, BiomeType biome)
        {
            Vector3 center = gridManager.HexToWorld(coord);
            switch (biome)
            {
                case BiomeType.Grassland:
                    SpawnNode(ResourceType.Berries, PrimitiveType.Sphere, center, new Vector3(-1.25f, 0f, 0f), new Color(0.35f, 0.62f, 0.18f));
                    SpawnNode(ResourceType.Berries, PrimitiveType.Sphere, center, new Vector3(1.25f, 0f, 0f), new Color(0.72f, 0.16f, 0.24f));
                    break;
                case BiomeType.RiverLake:
                    SpawnNode(ResourceType.Water, PrimitiveType.Cylinder, center, new Vector3(-1.25f, 0f, 0f), Color.blue);
                    SpawnNode(ResourceType.Water, PrimitiveType.Cylinder, center, new Vector3(1.25f, 0f, 0f), Color.cyan);
                    break;
                case BiomeType.Forest:
                    SpawnNode(ResourceType.Wood, PrimitiveType.Cylinder, center, new Vector3(-1.25f, 0f, 0f), new Color(0.45f, 0.24f, 0.1f));
                    SpawnNode(ResourceType.Wood, PrimitiveType.Cylinder, center, new Vector3(1.25f, 0f, 0f), new Color(0.2f, 0.45f, 0.15f));
                    SpawnNode(ResourceType.Berries, PrimitiveType.Sphere, center, new Vector3(0f, 0f, -1.25f), new Color(0.68f, 0.12f, 0.2f));
                    SpawnNode(ResourceType.HealingHerb, PrimitiveType.Capsule, center, new Vector3(0f, 0f, 1.25f), new Color(0.25f, 0.68f, 0.26f));
                    break;
                case BiomeType.Mountain:
                    SpawnNode(ResourceType.Coal, PrimitiveType.Cube, center, new Vector3(-1.25f, 0f, 0f), new Color(0.2f, 0.2f, 0.2f));
                    SpawnNode(ResourceType.Gold, PrimitiveType.Cube, center, new Vector3(1.25f, 0f, 0f), Color.yellow);
                    break;
            }
        }

        private void SpawnNode(
            ResourceType resourceType,
            PrimitiveType primitiveType,
            Vector3 center,
            Vector3 offset,
            Color color)
        {
            GameObject nodeObject = GameObject.CreatePrimitive(primitiveType);
            nodeObject.name = $"{resourceType} Resource Node";
            nodeObject.transform.SetParent(transform, true);
            nodeObject.transform.position = center + offset + Vector3.up * (nodeSize * 0.5f);
            nodeObject.transform.localScale = primitiveType == PrimitiveType.Cylinder
                ? new Vector3(nodeSize, nodeSize * 0.5f, nodeSize)
                : primitiveType == PrimitiveType.Sphere
                    ? new Vector3(nodeSize, nodeSize * 0.8f, nodeSize)
                    : primitiveType == PrimitiveType.Capsule
                        ? new Vector3(nodeSize * 0.55f, nodeSize, nodeSize * 0.55f)
                        : Vector3.one * nodeSize;

            Renderer nodeRenderer = nodeObject.GetComponent<Renderer>();
            nodeRenderer.material.color = color;

            ResourceNode node = nodeObject.AddComponent<ResourceNode>();
            node.Initialize(ItemIds.ForResource(resourceType), amountPerNode);
        }
    }
}
