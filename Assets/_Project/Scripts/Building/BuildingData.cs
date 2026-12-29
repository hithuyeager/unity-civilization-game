using System;
using UnityEngine;

namespace Civilization.Building
{
    /// <summary>
    /// The kinds of buildings that can be placed in the world.
    /// </summary>
    public enum BuildingType
    {
        Home,
        Wall,
        NpcHouse,
        Stable
    }

    /// <summary>
    /// Pure building state stored separately from its scene representation.
    /// </summary>
    [Serializable]
    public class BuildingData
    {
        public BuildingType Type;
        public Vector3 Position;
        public Quaternion Rotation;
        public ulong OwnerId;
    }
}
