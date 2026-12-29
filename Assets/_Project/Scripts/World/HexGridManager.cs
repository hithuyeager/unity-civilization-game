using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Civilization.World
{
    /// <summary>
    /// Manages the hidden flat-top hex grid layered over the open world.
    /// </summary>
    public class HexGridManager : MonoBehaviour
    {
        public const float RegionGroundY = 0.1f;
        private const float GroundVisualInset = 0.97f;
        private static readonly Color[] BiomeGroundColors =
        {
            new Color(0.42f, 0.62f, 0.3f),
            new Color(0.2f, 0.4f, 0.2f),
            new Color(0.25f, 0.5f, 0.62f),
            new Color(0.45f, 0.42f, 0.38f)
        };

        private readonly IReadOnlyList<HexCoord> _neighborOffsets = Array.AsReadOnly(new[]
        {
            new HexCoord(1, 0),
            new HexCoord(0, 1),
            new HexCoord(-1, 1),
            new HexCoord(-1, 0),
            new HexCoord(0, -1),
            new HexCoord(1, -1)
        });

        [SerializeField] private float hexRadius = 30f;
        [SerializeField] private int gridRadius = 6;
        [SerializeField] private bool drawDebugGizmos = true;
        [SerializeField] private Transform playerTransform;

        private readonly Dictionary<HexCoord, HexTileData> _tiles = new();
        private readonly List<Material> _regionGroundMaterials = new();
        private readonly List<Mesh> _regionGroundMeshes = new();
        private GameObject _regionGroundRoot;
        private HexCoord _lastPlayerHex;
        private bool _hasLastHex;

        public float HexRadius => hexRadius;
        public IReadOnlyDictionary<HexCoord, HexTileData> Tiles => _tiles;

        /// <summary>
        /// Gets the six axial neighbor offsets used by the hex grid.
        /// </summary>
        public IReadOnlyList<HexCoord> NeighborDirections => _neighborOffsets;

        private void Awake()
        {
            GenerateGrid();
        }

        private void Update()
        {
            if (playerTransform == null)
            {
                return;
            }

            HexCoord current = WorldToHex(playerTransform.position);
            if (!_hasLastHex || !current.Equals(_lastPlayerHex))
            {
                _hasLastHex = true;
                _lastPlayerHex = current;

                if (_tiles.TryGetValue(current, out HexTileData tile))
                {
                    Debug.Log($"[HexGrid] Entered hex {current} | Biome: {tile.Biome} | Owned: {tile.IsOwned}");
                }
            }
        }

        /// <summary>
        /// Populates the initial dictionary of hex tiles around (0, 0).
        /// </summary>
        public void GenerateGrid()
        {
            ClearRegionGroundVisuals();
            _tiles.Clear();
            for (int q = -gridRadius; q <= gridRadius; q++)
            {
                int r1 = Mathf.Max(-gridRadius, -q - gridRadius);
                int r2 = Mathf.Min(gridRadius, -q + gridRadius);
                for (int r = r1; r <= r2; r++)
                {
                    HexCoord coord = new HexCoord(q, r);
                    _tiles[coord] = new HexTileData(coord, PickBiome(coord));
                }
            }

            RebuildRegionGroundVisuals();
        }

        private BiomeType PickBiome(HexCoord coord)
        {
            if (coord.q == 0 && coord.r == 0)
            {
                return BiomeType.Grassland;
            }

            Vector3 center = HexToWorld(coord);
            float angle = Mathf.Atan2(center.z, center.x);
            float distorted = angle
                + 0.16f * Mathf.Sin(angle * 2f + 0.7f)
                + 0.06f * Mathf.Sin(angle * 5f + 0.2f);
            distorted = Mathf.Repeat(distorted, Mathf.PI * 2f);
            float sectorDegrees = distorted * Mathf.Rad2Deg;

            BiomeType sector;
            if (sectorDegrees < 60f || sectorDegrees >= 300f)
            {
                sector = BiomeType.Forest;
            }
            else if (sectorDegrees < 180f)
            {
                sector = BiomeType.Mountain;
            }
            else
            {
                sector = BiomeType.RiverLake;
            }

            int distance = Mathf.Max(
                Mathf.Abs(coord.q),
                Mathf.Max(Mathf.Abs(coord.r), Mathf.Abs(coord.q + coord.r)));
            float innerRadius = sector == BiomeType.Forest
                ? 0.55f + 0.15f * Mathf.Sin(angle * 4f + 0.4f)
                : 2.0f + 0.45f * Mathf.Sin(angle * 3f + 0.8f)
                    + 0.2f * Mathf.Sin(angle * 5f + 0.3f);
            return distance <= innerRadius ? BiomeType.Grassland : sector;
        }

        private void RebuildRegionGroundVisuals()
        {
            _regionGroundRoot = new GameObject("Region Ground");
            _regionGroundRoot.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);

            foreach (BiomeType biome in Enum.GetValues(typeof(BiomeType)))
            {
                var vertices = new List<Vector3>();
                var triangles = new List<int>();
                foreach (KeyValuePair<HexCoord, HexTileData> entry in _tiles)
                {
                    if (entry.Value.Biome != biome)
                    {
                        continue;
                    }

                    Vector3 center = HexToWorld(entry.Key);
                    center.y = RegionGroundY;
                    int centerIndex = vertices.Count;
                    vertices.Add(center);
                    float radius = hexRadius * GroundVisualInset;
                    for (int edge = 0; edge < 6; edge++)
                    {
                        float angle = edge * 60f * Mathf.Deg2Rad;
                        vertices.Add(new Vector3(
                            center.x + Mathf.Cos(angle) * radius,
                            RegionGroundY,
                            center.z + Mathf.Sin(angle) * radius));
                    }

                    for (int edge = 0; edge < 6; edge++)
                    {
                        int current = centerIndex + 1 + edge;
                        int next = centerIndex + 1 + ((edge + 1) % 6);
                        triangles.Add(centerIndex);
                        triangles.Add(next);
                        triangles.Add(current);
                    }
                }

                if (vertices.Count == 0)
                {
                    continue;
                }

                var mesh = new Mesh
                {
                    name = $"{biome} Region Ground"
                };
                mesh.SetVertices(vertices);
                mesh.SetTriangles(triangles, 0);
                mesh.RecalculateNormals();
                mesh.RecalculateBounds();
                _regionGroundMeshes.Add(mesh);

                var visual = new GameObject($"{biome} Ground");
                visual.transform.SetParent(_regionGroundRoot.transform, false);
                visual.AddComponent<MeshFilter>().sharedMesh = mesh;
                MeshRenderer renderer = visual.AddComponent<MeshRenderer>();
                Material material = CreateGroundMaterial(biome);
                _regionGroundMaterials.Add(material);
                renderer.sharedMaterial = material;
                renderer.shadowCastingMode = ShadowCastingMode.Off;
                renderer.receiveShadows = false;
            }
        }

        private static Material CreateGroundMaterial(BiomeType biome)
        {
            Shader shader = Shader.Find("Universal Render Pipeline/Lit")
                ?? Shader.Find("Universal Render Pipeline/Unlit")
                ?? Shader.Find("Unlit/Color")
                ?? Shader.Find("Sprites/Default");
            var material = new Material(shader);
            Color color = BiomeGroundColors[(int)biome];
            if (material.HasProperty("_BaseColor"))
            {
                material.SetColor("_BaseColor", color);
            }

            if (material.HasProperty("_Color"))
            {
                material.SetColor("_Color", color);
            }

            if (material.HasProperty("_Smoothness"))
            {
                material.SetFloat("_Smoothness", 0f);
            }

            return material;
        }

        private void ClearRegionGroundVisuals()
        {
            if (_regionGroundRoot != null)
            {
                _regionGroundRoot.SetActive(false);
                DestroyRuntimeObject(_regionGroundRoot);
                _regionGroundRoot = null;
            }

            for (int i = 0; i < _regionGroundMaterials.Count; i++)
            {
                DestroyRuntimeObject(_regionGroundMaterials[i]);
            }
            _regionGroundMaterials.Clear();

            for (int i = 0; i < _regionGroundMeshes.Count; i++)
            {
                DestroyRuntimeObject(_regionGroundMeshes[i]);
            }
            _regionGroundMeshes.Clear();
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

        /// <summary>
        /// Converts axial hex coordinates to world XZ center position.
        /// </summary>
        public Vector3 HexToWorld(HexCoord coord)
        {
            float x = hexRadius * (1.5f * coord.q);
            float z = hexRadius * (Mathf.Sqrt(3f) * (coord.r + coord.q * 0.5f));
            return new Vector3(x, 0f, z);
        }

        /// <summary>
        /// Converts a world XZ position to the nearest axial hex coordinate.
        /// </summary>
        public HexCoord WorldToHex(Vector3 worldPos)
        {
            float qf = (2f / 3f * worldPos.x) / hexRadius;
            float rf = (-1f / 3f * worldPos.x + Mathf.Sqrt(3f) / 3f * worldPos.z) / hexRadius;
            return CubeRound(qf, rf, -qf - rf);
        }

        private HexCoord CubeRound(float qf, float rf, float sf)
        {
            int q = Mathf.RoundToInt(qf);
            int r = Mathf.RoundToInt(rf);
            int s = Mathf.RoundToInt(sf);

            float qDiff = Mathf.Abs(q - qf);
            float rDiff = Mathf.Abs(r - rf);
            float sDiff = Mathf.Abs(s - sf);

            if (qDiff > rDiff && qDiff > sDiff) q = -r - s;
            else if (rDiff > sDiff) r = -q - s;

            return new HexCoord(q, r);
        }

        private void OnDrawGizmos()
        {
            if (!drawDebugGizmos)
            {
                return;
            }

            if (_tiles.Count == 0)
            {
                for (int q = -gridRadius; q <= gridRadius; q++)
                {
                    int r1 = Mathf.Max(-gridRadius, -q - gridRadius);
                    int r2 = Mathf.Min(gridRadius, -q + gridRadius);
                    for (int r = r1; r <= r2; r++)
                    {
                        DrawHexOutline(HexToWorld(new HexCoord(q, r)), new Color(1f, 1f, 1f, 0.25f));
                    }
                }
                return;
            }

            foreach (var kvp in _tiles)
            {
                Color c = kvp.Value.IsOwned ? Color.green : new Color(1f, 1f, 1f, 0.25f);
                DrawHexOutline(HexToWorld(kvp.Key), c);
            }
        }

        private void DrawHexOutline(Vector3 center, Color color)
        {
            Gizmos.color = color;
            Vector3 prev = Vector3.zero;
            for (int i = 0; i <= 6; i++)
            {
                float angle = Mathf.Deg2Rad * (60f * i);
                Vector3 pt = center + new Vector3(Mathf.Cos(angle) * hexRadius, 0.5f, Mathf.Sin(angle) * hexRadius);
                if (i > 0) Gizmos.DrawLine(prev, pt);
                prev = pt;
            }
        }
    }
}
