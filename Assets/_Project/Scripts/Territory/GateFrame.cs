using UnityEngine;

namespace Civilization.World
{
    /// <summary>
    /// Pure world-space geometry of a territory gate opening.
    /// </summary>
    public readonly struct GateFrame
    {
        public GateFrame(Vector3 midpoint, Vector3 along, Vector3 outward, float clearWidth)
        {
            Midpoint = midpoint;
            Along = along;
            Outward = outward;
            ClearWidth = clearWidth;
        }

        public Vector3 Midpoint { get; }
        public Vector3 Along { get; }
        public Vector3 Outward { get; }
        public float ClearWidth { get; }
    }
}
