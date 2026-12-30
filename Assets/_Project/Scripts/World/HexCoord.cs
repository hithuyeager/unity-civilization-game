using System;
using System.Collections.Generic;
using UnityEngine;

namespace Civilization.World
{
    /// <summary>
    /// Axial hex coordinate (q, r) for flat-top hexagons.
    /// </summary>
    [Serializable]
    public struct HexCoord : IEquatable<HexCoord>
    {
        public const int DirectionCount = 6;

        private static readonly HexCoord[] DirectionValues =
        {
            new HexCoord(1, 0),
            new HexCoord(0, 1),
            new HexCoord(-1, 1),
            new HexCoord(-1, 0),
            new HexCoord(0, -1),
            new HexCoord(1, -1)
        };

        private static readonly IReadOnlyList<HexCoord> ReadOnlyDirections =
            Array.AsReadOnly(DirectionValues);

        public int q;
        public int r;

        public HexCoord(int q, int r)
        {
            this.q = q;
            this.r = r;
        }

        /// <summary>
        /// Gets the six axial neighbor offsets shared by the hex grid.
        /// </summary>
        public static IReadOnlyList<HexCoord> Directions => ReadOnlyDirections;

        /// <summary>
        /// Returns the axial hex distance to another coordinate.
        /// </summary>
        public int DistanceTo(HexCoord other)
        {
            int dq = q - other.q;
            int dr = r - other.r;
            return (Math.Abs(dq) + Math.Abs(dr) + Math.Abs(dq + dr)) / 2;
        }

        public static int Distance(HexCoord first, HexCoord second)
        {
            return first.DistanceTo(second);
        }

        public HexCoord GetNeighbor(int directionIndex)
        {
            if (directionIndex < 0 || directionIndex >= DirectionCount)
            {
                throw new ArgumentOutOfRangeException(nameof(directionIndex));
            }

            HexCoord direction = DirectionValues[directionIndex];
            return new HexCoord(q + direction.q, r + direction.r);
        }

        public HexCoord[] GetNeighbors()
        {
            return GetNeighbors(this);
        }

        public static HexCoord[] GetNeighbors(HexCoord coord)
        {
            var neighbors = new HexCoord[DirectionCount];
            for (int i = 0; i < DirectionCount; i++)
            {
                HexCoord direction = DirectionValues[i];
                neighbors[i] = new HexCoord(coord.q + direction.q, coord.r + direction.r);
            }

            return neighbors;
        }

        public bool Equals(HexCoord other) => q == other.q && r == other.r;
        public override bool Equals(object obj) => obj is HexCoord other && Equals(other);
        public override int GetHashCode() => HashCode.Combine(q, r);
        public override string ToString() => $"({q}, {r})";

        public static HexCoord operator +(HexCoord left, HexCoord right) =>
            new HexCoord(left.q + right.q, left.r + right.r);

        public static HexCoord operator -(HexCoord left, HexCoord right) =>
            new HexCoord(left.q - right.q, left.r - right.r);

        public static bool operator ==(HexCoord left, HexCoord right) => left.Equals(right);
        public static bool operator !=(HexCoord left, HexCoord right) => !left.Equals(right);
    }
}
