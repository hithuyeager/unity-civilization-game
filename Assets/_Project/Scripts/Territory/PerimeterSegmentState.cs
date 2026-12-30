using UnityEngine;

namespace Civilization.World
{
    /// <summary>
    /// Pure simulation state for one perimeter wall or gate segment, decoupled from visuals.
    /// </summary>
    public class PerimeterSegmentState
    {
        public WallEdgeKey Key;
        public bool IsGate;
        public float Hp;
        public Vector3 Start;
        public Vector3 End;
        public Vector3 Midpoint;
        public Vector3 Outward;

        public bool IsIntact => Hp > 0f;
    }
}
