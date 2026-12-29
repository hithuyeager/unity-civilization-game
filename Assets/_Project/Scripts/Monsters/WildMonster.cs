using System;
using Civilization.World;
using UnityEngine;

namespace Civilization.Monsters
{
    /// <summary>
    /// A simple wandering world visual backed by decoupled monster state.
    /// </summary>
    public sealed class WildMonster : MonoBehaviour
    {
        private const float BoundaryPadding = 2f;
        private const float FleeDistance = 12f;
        private const float FleeDuration = 3f;
        private const float FleeSpeedMultiplier = 2f;

        private static readonly Vector3[] FleeDirections =
        {
            Vector3.right,
            Vector3.left,
            Vector3.forward,
            Vector3.back,
            new Vector3(1f, 0f, 1f).normalized,
            new Vector3(1f, 0f, -1f).normalized,
            new Vector3(-1f, 0f, 1f).normalized,
            new Vector3(-1f, 0f, -1f).normalized
        };

        [SerializeField, Min(0f)] private float roamingRadius = 3f;
        [SerializeField, Min(0f)] private float moveSpeed = 1.25f;
        [SerializeField] private MonsterData data;

        private Vector3 _spawnPosition;
        private Vector3 _targetPosition;
        private Transform _playerTransform;
        private LandPurchaseManager _landPurchaseManager;
        private Bounds _playfieldBounds;
        private float _pauseTimer;
        private float _fleeTimer;
        private float _groundY;
        private bool _isFleeing;
        private bool _isDead;

        public MonsterData Data => data;
        public bool IsCaptured => data != null && data.IsCaptured;
        public bool IsDead => _isDead;
        public bool IsFleeing => _isFleeing;

        private void Start()
        {
            if (data == null)
            {
                Debug.LogError("WildMonster must be initialized before it starts roaming.", this);
                enabled = false;
                return;
            }

            _spawnPosition = ClampToPlayfield(transform.position);
            transform.position = _spawnPosition;
            data.Position = _spawnPosition;
            _landPurchaseManager = FindAnyObjectByType<LandPurchaseManager>();
            _targetPosition = ChooseTargetPosition();
        }

        private void Update()
        {
            if (data == null || data.IsCaptured || _isDead)
            {
                return;
            }

            float deltaTime = Time.deltaTime;
            if (_isFleeing)
            {
                _fleeTimer -= deltaTime;
                if (_fleeTimer <= 0f)
                {
                    _isFleeing = false;
                    _targetPosition = ChooseTargetPosition();
                }
            }

            if (!_isFleeing && _pauseTimer > 0f)
            {
                _pauseTimer -= deltaTime;
                data.Position = transform.position;
                return;
            }

            float speed = moveSpeed * (_isFleeing ? FleeSpeedMultiplier : 1f);
            Vector3 nextPosition = Vector3.MoveTowards(
                transform.position,
                _targetPosition,
                speed * deltaTime);
            if (_landPurchaseManager != null &&
                _landPurchaseManager.IsMonsterBlockedByPerimeter(
                    transform.position,
                    nextPosition))
            {
                _targetPosition = transform.position;
                _pauseTimer = UnityEngine.Random.Range(0.35f, 1.25f);
                data.Position = transform.position;
                return;
            }

            transform.position = ClampToPlayfield(nextPosition);
            data.Position = transform.position;

            if ((transform.position - _targetPosition).sqrMagnitude <= 0.01f)
            {
                if (_isFleeing)
                {
                    _targetPosition = ChooseFleeTargetPosition();
                }
                else
                {
                    _pauseTimer = UnityEngine.Random.Range(0.35f, 1.25f);
                    _targetPosition = ChooseTargetPosition();
                }
            }
        }

        /// <summary>
        /// Initializes this wild monster's data, player threat, playfield bounds, and roaming radius.
        /// </summary>
        public void Initialize(
            MonsterSpecies species,
            float maxHp,
            float radius,
            Transform playerTransform,
            Bounds playfieldBounds)
        {
            if (maxHp <= 0f || float.IsNaN(maxHp) || float.IsInfinity(maxHp))
            {
                throw new ArgumentOutOfRangeException(nameof(maxHp), "Maximum HP must be finite and greater than zero.");
            }

            if (radius < 0f || float.IsNaN(radius) || float.IsInfinity(radius))
            {
                throw new ArgumentOutOfRangeException(nameof(radius), "Roaming radius must be finite and non-negative.");
            }

            if (playerTransform == null)
            {
                throw new ArgumentNullException(nameof(playerTransform));
            }

            if (playfieldBounds.size.x <= BoundaryPadding * 2f ||
                playfieldBounds.size.z <= BoundaryPadding * 2f)
            {
                throw new ArgumentException("Playfield bounds are too small for safe roaming.", nameof(playfieldBounds));
            }

            roamingRadius = radius;
            _playerTransform = playerTransform;
            _playfieldBounds = playfieldBounds;
            _groundY = transform.position.y;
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

            if (data == null || data.IsCaptured || _isDead)
            {
                return;
            }

            data.CurrentHp = Mathf.Max(0f, data.CurrentHp - amount);
            Debug.Log($"{data.Species} HP: {data.CurrentHp}/{data.MaxHp}.", this);
            if (data.CurrentHp <= 0f)
            {
                _isDead = true;
                _isFleeing = false;
                data.Position = transform.position;
                Destroy(gameObject);
                return;
            }

            _isFleeing = true;
            _fleeTimer = FleeDuration;
            _pauseTimer = 0f;
            _targetPosition = ChooseFleeTargetPosition();
        }

        /// <summary>
        /// Captures this monster if its HP is at or below the weakened threshold.
        /// </summary>
        public bool TryCapture()
        {
            if (data == null || data.IsCaptured || _isDead || (double)data.CurrentHp / data.MaxHp > 0.35d)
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
            return ClampToPlayfield(_spawnPosition + new Vector3(offset.x, 0f, offset.y));
        }

        private Vector3 ChooseFleeTargetPosition()
        {
            Vector3 awayFromPlayer = transform.position - _playerTransform.position;
            awayFromPlayer.y = 0f;
            if (awayFromPlayer.sqrMagnitude < 0.0001f)
            {
                Vector2 randomDirection = UnityEngine.Random.insideUnitCircle.normalized;
                awayFromPlayer = new Vector3(randomDirection.x, 0f, randomDirection.y);
            }

            awayFromPlayer.Normalize();
            Vector3 bestTarget = transform.position;
            float bestScore = float.NegativeInfinity;
            ConsiderFleeDirection(awayFromPlayer, awayFromPlayer, ref bestTarget, ref bestScore);
            foreach (Vector3 direction in FleeDirections)
            {
                ConsiderFleeDirection(direction, awayFromPlayer, ref bestTarget, ref bestScore);
            }

            return bestScore > float.NegativeInfinity ? bestTarget : ChooseTargetPosition();
        }

        private void ConsiderFleeDirection(
            Vector3 direction,
            Vector3 awayFromPlayer,
            ref Vector3 bestTarget,
            ref float bestScore)
        {
            Vector3 candidate = ClampToPlayfield(transform.position + direction * FleeDistance);
            Vector3 displacement = candidate - transform.position;
            displacement.y = 0f;
            float distance = displacement.magnitude;
            if (distance <= 0.1f)
            {
                return;
            }

            float score = Vector3.Dot(displacement / distance, awayFromPlayer) * distance;
            if (score > bestScore)
            {
                bestScore = score;
                bestTarget = candidate;
            }
        }

        private Vector3 ClampToPlayfield(Vector3 position)
        {
            position.x = Mathf.Clamp(
                position.x,
                _playfieldBounds.min.x + BoundaryPadding,
                _playfieldBounds.max.x - BoundaryPadding);
            position.y = _groundY;
            position.z = Mathf.Clamp(
                position.z,
                _playfieldBounds.min.z + BoundaryPadding,
                _playfieldBounds.max.z - BoundaryPadding);
            return position;
        }
    }
}
