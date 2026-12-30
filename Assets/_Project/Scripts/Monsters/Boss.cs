using System;
using Civilization.Player;
using Civilization.World;
using UnityEngine;

namespace Civilization.Monsters
{
    /// <summary>
    /// Generic boss behavior backed by data from a BossDefinition asset.
    /// </summary>
    public sealed class Boss : MonoBehaviour
    {
        private const float AttackRange = 6f;
        private const float AttackInterval = 2.5f;

        [SerializeField] private Renderer bossRenderer;
        [SerializeField] private Collider bossCollider;

        private BossDefinition _definition;
        private BossData _data;
        private GameState _playerState;
        private Transform _playerTransform;
        private float _attackTimer;

        /// <summary>
        /// Raised once when this boss's HP reaches zero.
        /// </summary>
        public event Action<Boss> Defeated;

        public BossDefinition Definition => _definition;
        public BossData Data => _data;
        public bool IsAlive => _data != null && !_data.IsDefeated && !_data.IsCaptured;

        private void Awake()
        {
            CacheComponents();
        }

        private void Update()
        {
            if (!IsAlive)
            {
                return;
            }

            _data.Position = transform.position;
            if (_playerTransform == null || _playerState == null)
            {
                return;
            }

            float distanceSquared = (_playerTransform.position - transform.position).sqrMagnitude;
            if (distanceSquared > AttackRange * AttackRange)
            {
                _attackTimer = 0f;
                return;
            }

            _attackTimer += Time.deltaTime;
            if (_attackTimer >= AttackInterval)
            {
                _attackTimer = 0f;
                _playerState.SetHealth(_playerState.Health - _definition.AttackDamage);
                Debug.Log(
                    $"{GetDisplayName()} attacked for {_definition.AttackDamage} damage. Player Health: {_playerState.Health}.",
                    this);
            }
        }

        /// <summary>
        /// Initializes this boss from its definition and player target.
        /// </summary>
        public void Initialize(
            BossDefinition definition,
            HexCoord siteHex,
            Vector3 position,
            ThirdPersonLandMover playerMover)
        {
            if (definition == null)
            {
                throw new ArgumentNullException(nameof(definition));
            }

            if (string.IsNullOrWhiteSpace(definition.Id))
            {
                throw new ArgumentException("Boss definitions require a stable ID.", nameof(definition));
            }

            if (definition.MaxHp <= 0f || float.IsNaN(definition.MaxHp) || float.IsInfinity(definition.MaxHp))
            {
                throw new ArgumentException("Boss maximum HP must be finite and greater than zero.", nameof(definition));
            }

            if (playerMover == null)
            {
                throw new ArgumentNullException(nameof(playerMover));
            }

            CacheComponents();
            _definition = definition;
            _data = new BossData
            {
                BossId = definition.Id,
                SiteHex = siteHex,
                CurrentHp = definition.MaxHp,
                Position = position,
                IsDefeated = false,
                IsCaptured = false
            };

            _playerTransform = playerMover.transform;
            _playerState = playerMover.State;
            _attackTimer = 0f;
        }

        /// <summary>
        /// Reduces the boss's HP and marks it defeated when HP reaches zero.
        /// </summary>
        public void TakeDamage(float amount)
        {
            if (amount <= 0f || float.IsNaN(amount) || float.IsInfinity(amount))
            {
                throw new ArgumentOutOfRangeException(nameof(amount), "Damage must be finite and greater than zero.");
            }

            if (!IsAlive)
            {
                return;
            }

            _data.CurrentHp = Mathf.Max(0f, _data.CurrentHp - amount);
            Debug.Log($"{GetDisplayName()} HP: {_data.CurrentHp}/{_definition.MaxHp}.", this);

            if (_data.CurrentHp <= 0f)
            {
                _data.IsDefeated = true;
                DisablePresentation();
                Defeated?.Invoke(this);
            }
        }

        /// <summary>
        /// Gets whether this boss is alive and strictly below its definition's capture threshold.
        /// </summary>
        public bool CanBeCaptured()
        {
            if (!IsAlive || _definition == null || _definition.MaxHp <= 0f || _data.CurrentHp <= 0f)
            {
                return false;
            }

            double ratio = (double)_data.CurrentHp / _definition.MaxHp;
            return ratio < Mathf.Clamp01(_definition.CaptureThreshold);
        }

        /// <summary>
        /// Marks a capturable boss as captured and hides its presentation.
        /// </summary>
        public bool TryCapture()
        {
            if (!CanBeCaptured())
            {
                return false;
            }

            _data.IsCaptured = true;
            _data.Position = transform.position;
            DisablePresentation();
            return true;
        }

        private void CacheComponents()
        {
            if (bossRenderer == null)
            {
                bossRenderer = GetComponent<Renderer>();
            }

            if (bossCollider == null)
            {
                bossCollider = GetComponent<Collider>();
            }

            if (bossRenderer == null)
            {
                Debug.LogError("Boss requires a Renderer component.", this);
            }

            if (bossCollider == null)
            {
                Debug.LogError("Boss requires a Collider component.", this);
            }
        }

        private void DisablePresentation()
        {
            if (bossRenderer != null)
            {
                bossRenderer.enabled = false;
            }

            if (bossCollider != null)
            {
                bossCollider.enabled = false;
            }
        }

        private string GetDisplayName()
        {
            return string.IsNullOrWhiteSpace(_definition.DisplayName) ? _definition.Id : _definition.DisplayName;
        }
    }
}
