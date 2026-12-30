using System;
using UnityEngine;

namespace Civilization.World
{
    /// <summary>
    /// Identifies one perimeter edge by its owned hex and outgoing edge index.
    /// Wall and gate damage are keyed by this value, never by a wall object.
    /// </summary>
    [Serializable]
    public struct WallEdgeKey : IEquatable<WallEdgeKey>
    {
        public const int EdgeCount = 6;

        public HexCoord Hex;
        public int EdgeIndex;

        public WallEdgeKey(HexCoord hex, int edgeIndex)
        {
            Hex = hex;
            EdgeIndex = edgeIndex;
        }

        public bool IsNormalized => EdgeIndex >= 0 && EdgeIndex < EdgeCount;

        public static int NormalizeEdgeIndex(int edgeIndex)
        {
            int normalized = edgeIndex % EdgeCount;
            return normalized < 0 ? normalized + EdgeCount : normalized;
        }

        /// <summary>
        /// Returns an equivalent key whose outgoing edge index is wrapped into 0..5.
        /// </summary>
        public WallEdgeKey Normalize()
        {
            return new WallEdgeKey(Hex, NormalizeEdgeIndex(EdgeIndex));
        }

        public bool Equals(WallEdgeKey other) => Hex.Equals(other.Hex) && EdgeIndex == other.EdgeIndex;
        public override bool Equals(object obj) => obj is WallEdgeKey other && Equals(other);
        public override int GetHashCode() => HashCode.Combine(Hex, EdgeIndex);
        public override string ToString() => $"{Hex}[{EdgeIndex}]";

        public static bool operator ==(WallEdgeKey left, WallEdgeKey right) => left.Equals(right);
        public static bool operator !=(WallEdgeKey left, WallEdgeKey right) => !left.Equals(right);
    }

    /// <summary>
    /// Snapshot of one perimeter segment's HP and position for HUD and repair queries.
    /// </summary>
    public struct WallSegmentStatus
    {
        public bool Found;
        public bool IsGate;
        public float Hp;
        public float MaxHp;
        public float Distance;
        public Vector3 Midpoint;
    }
}
