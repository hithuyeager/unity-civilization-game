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

        private Renderer[] _renderers = Array.Empty<Renderer>();
        private Collider[] _colliders = Array.Empty<Collider>();
        private int _initialAmount;
        private float _refillDelaySeconds;
        private float _refillRemaining;
        private bool _isRefilling;
        private bool _presentationCached;

        public string ItemId => itemId;
        public int RemainingAmount => remainingAmount;
        public bool IsAvailable => remainingAmount > 0;

        private void Awake()
        {
            CachePresentation();
        }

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
            SetPresentationVisible(remainingAmount > 0);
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
                SetPresentationVisible(false);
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
            SetPresentationVisible(remainingAmount > 0);
        }

        private void CachePresentation()
        {
            if (_presentationCached)
            {
                return;
            }

            _renderers = GetComponentsInChildren<Renderer>(true);
            _colliders = GetComponentsInChildren<Collider>(true);
            _presentationCached = true;
        }

        private void SetPresentationVisible(bool visible)
        {
            CachePresentation();
            for (int i = 0; i < _renderers.Length; i++)
            {
                if (_renderers[i] != null)
                {
                    _renderers[i].enabled = visible;
                }
            }

            for (int i = 0; i < _colliders.Length; i++)
            {
                if (_colliders[i] != null)
                {
                    _colliders[i].enabled = visible;
                }
            }
        }
    }
}
