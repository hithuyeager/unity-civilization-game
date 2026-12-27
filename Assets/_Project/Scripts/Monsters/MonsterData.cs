using System;
using UnityEngine;

namespace Civilization.Monsters
{
    /// <summary>
    /// Species of monster available for capture.
    /// </summary>
    public enum MonsterSpecies
    {
        Horse,
        Bird,
        Dog
    }

    /// <summary>
    /// Pure monster state kept independent of its visual representation.
    /// </summary>
    [Serializable]
    public class MonsterData
    {
        public string Id;
        public MonsterSpecies Species;
        public float CurrentHp;
        public float MaxHp;
        public Vector3 Position;
        public bool IsCaptured;
    }
}
