using System;
using UnityEngine;

namespace Civilization.World
{
    /// <summary>
    /// A harvestable world node with a finite resource supply that refills after a delay.
    /// </summary>
    public sealed class ResourceNode : MonoBehaviour
    {
        [SerializeField] private string itemId;
        [SerializeField, Min(0)] private int remainingAmount = 25;

        private int _initialAmount;
        private float _refillDelaySeconds;
        private float _refillRemaining;
        private bool _isRefilling;

        public string ItemId => itemId;
        public int RemainingAmount => remainingAmount;

        /// <summary>
        /// Configures the resource, starting amount, and refill delay for this node.
        /// </summary>
        public void Initialize(string id, int amount, float refillDelaySeconds = 0f)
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
            _initialAmount = amount;
            _refillDelaySeconds = Mathf.Max(0f, refillDelaySeconds);
            _refillRemaining = 0f;
            _isRefilling = false;
        }

        private void Update()
        {
            if (!_isRefilling)
            {
                return;
            }

            _refillRemaining -= Time.deltaTime;
            if (_refillRemaining <= 0f)
            {
                Refill();
            }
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

            if (remainingAmount <= 0)
            {
                return 0;
            }

            int gatheredAmount = Mathf.Min(amount, remainingAmount);
            remainingAmount -= gatheredAmount;
            if (remainingAmount <= 0)
            {
                remainingAmount = 0;
                if (!_isRefilling)
                {
                    _isRefilling = true;
                    _refillRemaining = _refillDelaySeconds;
                    if (_refillRemaining <= 0f)
                    {
                        Refill();
                    }
                }
            }

            return gatheredAmount;
        }

        private void Refill()
        {
            remainingAmount = _initialAmount;
            _refillRemaining = 0f;
            _isRefilling = false;
        }
    }
}
