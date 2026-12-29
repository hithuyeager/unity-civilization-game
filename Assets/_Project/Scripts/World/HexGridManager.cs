using System;
using System.Collections.Generic;
using UnityEngine;

namespace Civilization.World
{
    /// <summary>
    /// Manages the hidden flat-top hex grid layered over the open world.
    /// </summary>
    public class HexGridManager : MonoBehaviour
    {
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
            _tiles.Clear();
            for (int q = -gridRadius; q <= gridRadius; q++)
            {
                int r1 = Mathf.Max(-gridRadius, -q - gridRadius);
                int r2 = Mathf.Min(gridRadius, -q + gridRadius);
                for (int r = r1; r <= r2; r++)
                {
                    HexCoord coord = new HexCoord(q, r);
                    bool isStartHex = q == 0 && r == 0;
                    BiomeType biome = isStartHex ? BiomeType.Grassland : PickBiome(q, r);
                    _tiles[coord] = new HexTileData(coord, biome, isOwned: isStartHex, ownerId: isStartHex ? 1UL : 0UL);
                }
            }
        }

        private BiomeType PickBiome(int q, int r)
        {
            int hash = Mathf.Abs(q * 73856093 ^ r * 19349663) % 10;
            if (hash < 4) return BiomeType.Grassland;
            if (hash < 7) return BiomeType.Forest;
            if (hash < 9) return BiomeType.RiverLake;
            return BiomeType.Mountain;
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
