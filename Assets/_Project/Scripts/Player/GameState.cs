using System;
using System.Collections.Generic;
using Civilization.World;
using UnityEngine;

namespace Civilization.Player
{
    [Serializable]
    public sealed class InventoryStack
    {
        public string ItemId;
        public int Amount;
    }

    [Serializable]
    public sealed class GameState : PlayerState
    {
        public List<InventoryStack> Inventory = new();
        public List<HexCoord> OwnedHexes = new();
        public Vector3 HomePosition;
        public bool HasHome;
        public bool DragonDefeated;

        public float Health = 100f;
        public float Energy = 100f;
        public int Currency;

        internal void EnsureInitialized()
        {
            if (Inventory == null)
            {
                Inventory = new List<InventoryStack>();
            }

            if (OwnedHexes == null)
            {
                OwnedHexes = new List<HexCoord>();
            }
        }
    }
}
