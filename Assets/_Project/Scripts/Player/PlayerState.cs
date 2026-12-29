using System;
using UnityEngine;

namespace Civilization.Player
{
    /// <summary>
    /// Decoupled player state for single-player testing and future multiplayer replication.
    /// </summary>
    [Serializable]
    public class PlayerState
    {
        public ulong OwnerId;
        public Vector3 Position;
    }
}
