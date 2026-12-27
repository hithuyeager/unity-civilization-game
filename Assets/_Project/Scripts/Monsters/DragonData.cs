using System;
using Civilization.World;
using UnityEngine;

namespace Civilization.Monsters
{
    /// <summary>
    /// Pure dragon boss state stored independently of its visual representation.
    /// </summary>
    [Serializable]
    public class DragonData
    {
        public string Id;
        public HexCoord SiteHex;
        public float CurrentHp;
        public float MaxHp;
        public float AttackDamage;
        public bool IsDefeated;
        public Vector3 Position;
    }
}
