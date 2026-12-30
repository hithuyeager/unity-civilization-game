using System;
using Civilization.World;
using UnityEngine;

namespace Civilization.Monsters
{
    /// <summary>
    /// Pure runtime boss state keyed by a stable boss ID and kept independent of its visual.
    /// </summary>
    [Serializable]
    public class BossData
    {
        public string BossId;
        public HexCoord SiteHex;
        public float CurrentHp;
        public Vector3 Position;
        public bool IsDefeated;
        public bool IsCaptured;
    }
}
