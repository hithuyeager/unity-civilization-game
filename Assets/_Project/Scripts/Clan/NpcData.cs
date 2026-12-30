using System;
using UnityEngine;

namespace Civilization.Clan
{
    /// <summary>
    /// Pure NPC state kept independent of its visual representation.
    /// </summary>
    [Serializable]
    public class NpcData
    {
        public int NpcId;
        public string StableId;
        public string Name;
        public Vector3 Position;
        public Vector3 HomePosition;
        public Quaternion HomeRotation = Quaternion.identity;
        public ulong OwnerId;
        public string CurrentJob = "None";
        public bool IsFemale;
    }
}
