using UnityEngine;

namespace Civilization.World
{
    /// <summary>
    /// Read-only geometry and HP snapshot of one perimeter wall or gate segment.
    /// </summary>
    public readonly struct PerimeterSegmentSnapshot
    {
        public PerimeterSegmentSnapshot(
            WallEdgeKey key,
            bool isGate,
            float hp,
            float maxHp,
            Vector3 start,
            Vector3 end,
            Vector3 midpoint,
            Vector3 outward)
        {
            Key = key;
            IsGate = isGate;
            Hp = hp;
            MaxHp = maxHp;
            Start = start;
            End = end;
            Midpoint = midpoint;
            Outward = outward;
        }

        public WallEdgeKey Key { get; }
        public bool IsGate { get; }
        public float Hp { get; }
        public float MaxHp { get; }
        public Vector3 Start { get; }
        public Vector3 End { get; }
        public Vector3 Midpoint { get; }
        public Vector3 Outward { get; }
        public bool IsIntact => Hp > 0f;
    }
}
