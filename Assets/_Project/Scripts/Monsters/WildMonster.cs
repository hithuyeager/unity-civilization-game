using System;
using UnityEngine;

namespace Civilization.Monsters
{
    /// <summary>
    /// A simple wandering world visual backed by decoupled monster state.
    /// </summary>
    public sealed class WildMonster : MonoBehaviour
    {
        [SerializeField, Min(0f)] private float roamingRadius = 3f;
        [SerializeField, Min(0f)] private float moveSpeed = 1.25f;
        [SerializeField] private MonsterData data;

        private Vector3 _spawnPosition;
        private Vector3 _targetPosition;
        private float _pauseTimer;

        public MonsterData Data => data;
        public bool IsCaptured => data != null && data.IsCaptured;

        private void Start()
        {
            if (data == null)
            {
                Debug.LogError("WildMonster must be initialized before it starts roaming.", this);
                enabled = false;
                return;
            }

            _spawnPosition = transform.position;
            data.Position = transform.position;
            _targetPosition = ChooseTargetPosition();
        }

        private void Update()
        {
            if (data == null || data.IsCaptured)
            {
                return;
            }

            if (_pauseTimer > 0f)
            {
                _pauseTimer -= Time.deltaTime;
                data.Position = transform.position;
                return;
            }

            transform.position = Vector3.MoveTowards(
                transform.position,
                _targetPosition,
                moveSpeed * Time.deltaTime);
            data.Position = transform.position;

            if ((transform.position - _targetPosition).sqrMagnitude <= 0.01f)
            {
                _pauseTimer = UnityEngine.Random.Range(0.35f, 1.25f);
                _targetPosition = ChooseTargetPosition();
            }
        }

        /// <summary>
        /// Initializes this wild monster's data and roaming radius.
        /// </summary>
        public void Initialize(MonsterSpecies species, float maxHp, float radius)
        {
            if (maxHp <= 0f || float.IsNaN(maxHp) || float.IsInfinity(maxHp))
            {
                throw new ArgumentOutOfRangeException(nameof(maxHp), "Maximum HP must be finite and greater than zero.");
            }

            if (radius < 0f || float.IsNaN(radius) || float.IsInfinity(radius))
            {
                throw new ArgumentOutOfRangeException(nameof(radius), "Roaming radius must be finite and non-negative.");
            }

            roamingRadius = radius;
            data = new MonsterData
            {
                Id = Guid.NewGuid().ToString("N"),
                Species = species,
                CurrentHp = maxHp,
                MaxHp = maxHp,
                Position = transform.position,
                IsCaptured = false
            };
        }

        /// <summary>
        /// Lowers this monster's current HP and logs the remaining amount.
        /// </summary>
        public void TakeDamage(float amount)
        {
            if (amount <= 0f || float.IsNaN(amount) || float.IsInfinity(amount))
            {
                throw new ArgumentOutOfRangeException(nameof(amount), "Damage must be finite and greater than zero.");
            }

            if (data == null || data.IsCaptured)
            {
                return;
            }

            data.CurrentHp = Mathf.Max(0f, data.CurrentHp - amount);
            Debug.Log($"{data.Species} HP: {data.CurrentHp}/{data.MaxHp}.", this);
        }

        /// <summary>
        /// Captures this monster if its HP is at or below the weakened threshold.
        /// </summary>
        public bool TryCapture()
        {
            if (data == null || data.IsCaptured || data.CurrentHp > data.MaxHp * 0.35f)
            {
                return false;
            }

            data.IsCaptured = true;
            data.Position = transform.position;
            return true;
        }

        private Vector3 ChooseTargetPosition()
        {
            Vector2 offset = UnityEngine.Random.insideUnitCircle * roamingRadius;
            return _spawnPosition + new Vector3(offset.x, 0f, offset.y);
        }
    }
}
