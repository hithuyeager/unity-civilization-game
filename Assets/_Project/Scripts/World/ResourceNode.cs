using System;
using UnityEngine;

namespace Civilization.World
{
    /// <summary>
    /// A harvestable world node with a finite resource supply.
    /// </summary>
    public sealed class ResourceNode : MonoBehaviour
    {
        [SerializeField] private string itemId;
        [SerializeField, Min(0)] private int remainingAmount = 25;

        public string ItemId => itemId;
        public int RemainingAmount => remainingAmount;

        /// <summary>
        /// Configures the resource and starting amount for this node.
        /// </summary>
        public void Initialize(string id, int amount)
        {
            if (string.IsNullOrWhiteSpace(id))
            {
                throw new ArgumentException("Item ID cannot be empty.", nameof(id));
            }

            if (amount < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(amount), "Amount cannot be negative.");
            }

            itemId = id;
            remainingAmount = amount;
        }

        /// <summary>
        /// Removes up to the requested amount and returns how much was gathered.
        /// </summary>
        public int Gather(int amount)
        {
            if (amount <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(amount), "Amount must be greater than zero.");
            }

            int gatheredAmount = Mathf.Min(amount, remainingAmount);
            remainingAmount -= gatheredAmount;
            return gatheredAmount;
        }
    }
}
