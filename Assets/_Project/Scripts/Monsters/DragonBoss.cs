using System;
using Civilization.Core;
using Civilization.Player;
using Civilization.World;
using UnityEngine;

namespace Civilization.Monsters
{
    /// <summary>
    /// Dragon boss behavior backed by decoupled dragon data.
    /// </summary>
    public sealed class DragonBoss : MonoBehaviour
    {
        private const float DefaultMaxHp = 200f;
        private const float DefaultAttackDamage = 15f;
        private const float AttackRange = 6f;
        private const float AttackInterval = 2.5f;

        [SerializeField] private DragonData data;
        [SerializeField] private Renderer bossRenderer;
        [SerializeField] private Collider bossCollider;

        private GameState _playerState;
        private Transform _playerTransform;
        private ThirdPersonLandMover _playerMover;
        private GameSaveManager _saveManager;
        private float _attackTimer;

        public DragonData Data => data;

        private void Awake()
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
                Debug.LogError("DragonBoss requires a Renderer component.", this);
            }

            if (bossCollider == null)
            {
                Debug.LogError("DragonBoss requires a Collider component.", this);
            }
        }

        private void Update()
        {
            if (data == null || data.IsDefeated)
            {
                return;
            }

            data.Position = transform.position;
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
                _playerState.SetHealth(_playerState.Health - data.AttackDamage);
                Debug.Log(
                    $"Dragon attacked for {data.AttackDamage} damage. Player Health: {_playerState.Health}.",
                    this);
            }
        }

        /// <summary>
        /// Initializes the dragon data and player target.
        /// </summary>
        public void Initialize(HexCoord siteHex, Vector3 position, ThirdPersonLandMover playerMover)
        {
            if (playerMover == null)
            {
                throw new ArgumentNullException(nameof(playerMover));
            }

            data = new DragonData
            {
                Id = Guid.NewGuid().ToString("N"),
                SiteHex = siteHex,
                CurrentHp = DefaultMaxHp,
                MaxHp = DefaultMaxHp,
                AttackDamage = DefaultAttackDamage,
                IsDefeated = false,
                Position = position
            };

            _playerTransform = playerMover.transform;
            _playerMover = playerMover;
            _playerState = playerMover.State;
            _saveManager = playerMover.GetComponent<GameSaveManager>();
            _attackTimer = 0f;
        }

        /// <summary>
        /// Reduces the dragon's HP and hides it when defeated.
        /// </summary>
        public void TakeDamage(float amount)
        {
            if (amount <= 0f || float.IsNaN(amount) || float.IsInfinity(amount))
            {
                throw new ArgumentOutOfRangeException(nameof(amount), "Damage must be finite and greater than zero.");
            }

            if (data == null || data.IsDefeated)
            {
                return;
            }

            data.CurrentHp = Mathf.Max(0f, data.CurrentHp - amount);
            Debug.Log($"Dragon HP: {data.CurrentHp}/{data.MaxHp}.", this);

            if (data.CurrentHp <= 0f)
            {
                data.IsDefeated = true;
                if (_playerMover != null)
                {
                    _playerMover.State.DragonDefeated = true;
                }

                if (bossRenderer != null)
                {
                    bossRenderer.enabled = false;
                }

                if (bossCollider != null)
                {
                    bossCollider.enabled = false;
                }

                Debug.Log("Dragon Boss defeated! Victory!", this);
                Civilization.UI.PlayerVitalsHud.ShowVictory();
                if (_saveManager != null)
                {
                    _saveManager.SaveNow();
                }
                else
                {
                    Debug.LogError("Cannot save the dragon defeat without a GameSaveManager.", this);
                }
            }
        }
    }
}
