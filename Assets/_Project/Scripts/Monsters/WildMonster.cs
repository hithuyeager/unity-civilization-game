using System;
using Civilization.Player;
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
        private const float CaptureThreshold = 0.35f;
        private const float HitFlashSeconds = 0.12f;
        private const float HitPulseScale = 1.12f;
        private const float WindUpScaleFactor = 0.25f;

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

        [Header("Dog (wolf) combat")]
        [SerializeField, Min(0f)] private float attackDamage = 10f;
        [SerializeField, Min(0.01f)] private float windUpSeconds = 0.8f;
        [SerializeField, Min(0f)] private float attackRange = 2.5f;
        [SerializeField, Min(0f)] private float chaseRange = 12f;
        [SerializeField, Min(0f)] private float giveUpRange = 18f;
        [SerializeField, Min(0f)] private float chaseSpeedMultiplier = 1.8f;
        [SerializeField, Min(0f)] private float attackCooldownSeconds = 0.6f;

        private Vector3 _spawnPosition;
        private Vector3 _targetPosition;
        private Transform _playerTransform;
        private ThirdPersonLandMover _playerMover;
        private GameState _playerState;
        private PlayerCombat _playerCombat;
        private LandPurchaseManager _landPurchaseManager;
        private Bounds _playfieldBounds;
        private float _pauseTimer;
        private float _fleeTimer;
        private float _groundY;
        private bool _isFleeing;
        private bool _isDead;
        private bool _isChasing;
        private bool _isWindingUp;
        private float _windUpRemaining;
        private float _windUpTotal;
        private float _attackCooldownRemaining;
        private Renderer _renderer;
        private Material _material;
        private Color _baseColor;
        private Vector3 _baseScale;
        private bool _visualsCached;
        private float _hitFlashRemaining;

        private bool _isRaidDog;
        private float _raidLeaveRemaining;
        private bool _hasLeftRaid;
        private float _raidMoveSpeed = 4.5f;
        private bool _windingUpOnWall;
        private WallEdgeKey _windingUpWallKey;

        public MonsterData Data => data;
        public bool IsCaptured => data != null && data.IsCaptured;
        public bool IsDead => _isDead;
        public bool IsFleeing => _isFleeing;
        public bool IsChasing => _isChasing;
        public bool IsWindingUp => _isWindingUp;
        public bool IsRaidDog => _isRaidDog;
        public bool HasLeftRaid => _hasLeftRaid;
        public float RemainingLeaveSeconds => Mathf.Max(0f, _raidLeaveRemaining);

        private void Start()
        {
            if (data == null)
            {
                Debug.LogError("WildMonster must be initialized before it starts roaming.", this);
                enabled = false;
                return;
            }

            CacheVisuals();
            _spawnPosition = ClampToPlayfield(transform.position);
            transform.position = _spawnPosition;
            data.Position = _spawnPosition;
            _landPurchaseManager = FindAnyObjectByType<LandPurchaseManager>();
            _targetPosition = ChooseTargetPosition();
        }

        private void OnDestroy()
        {
            if (_playerMover != null)
            {
                _playerMover.Teleported -= HandlePlayerTeleported;
            }

            if (_playerState != null)
            {
                _playerState.HealthChanged -= HandlePlayerHealthChanged;
            }

            if (_material != null)
            {
                Destroy(_material);
            }
        }

        private void Update()
        {
            if (data == null || data.IsCaptured || _isDead)
            {
                return;
            }

            float deltaTime = Time.deltaTime;
            UpdateVisuals(deltaTime);

            if (_isRaidDog)
            {
                if (_hasLeftRaid)
                {
                    return;
                }

                _raidLeaveRemaining -= deltaTime;
                if (_raidLeaveRemaining <= 0f)
                {
                    _hasLeftRaid = true;
                    _raidLeaveRemaining = 0f;
                    CancelDogAttack();
                    data.Position = transform.position;
                    Destroy(gameObject);
                    return;
                }

                UpdateRaidDog(deltaTime);
                data.Position = transform.position;
                return;
            }

            if (_isFleeing)
            {
                _fleeTimer -= deltaTime;
                if (_fleeTimer <= 0f)
                {
                    _isFleeing = false;
                    _targetPosition = ChooseTargetPosition();
                }
            }

            if (!_isFleeing && data.Species == MonsterSpecies.Dog && !IsBelowCaptureThreshold()
                && UpdateDogCombat(deltaTime))
            {
                data.Position = transform.position;
                return;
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
            _playerMover = playerTransform.GetComponent<ThirdPersonLandMover>();
            _playerState = _playerMover != null ? _playerMover.State : null;
            _playerCombat = playerTransform.GetComponent<PlayerCombat>();
            if (_playerMover != null)
            {
                _playerMover.Teleported += HandlePlayerTeleported;
            }

            if (_playerState != null)
            {
                _playerState.HealthChanged += HandlePlayerHealthChanged;
            }

            _playfieldBounds = playfieldBounds;
            _groundY = transform.position.y;
            CacheVisuals();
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
        /// Applies the Inspector-configured Dog combat values supplied by the spawner.
        /// </summary>
        public void ConfigureDogCombat(
            float damage,
            float windUpDuration,
            float range,
            float chaseDistance,
            float giveUpDistance,
            float speedMultiplier,
            float cooldown)
        {
            attackDamage = Mathf.Max(0f, damage);
            windUpSeconds = Mathf.Max(0.01f, windUpDuration);
            attackRange = Mathf.Max(0f, range);
            chaseRange = Mathf.Max(0f, chaseDistance);
            giveUpRange = Mathf.Max(chaseRange, giveUpDistance);
            chaseSpeedMultiplier = Mathf.Max(0f, speedMultiplier);
            attackCooldownSeconds = Mathf.Max(0f, cooldown);
        }

        /// <summary>
        /// Turns this Dog into a raid attacker that leaves after the supplied play time.
        /// </summary>
        public void ConfigureRaidDog(float leaveSeconds, float moveSpeed)
        {
            _isRaidDog = true;
            _raidLeaveRemaining = Mathf.Max(0.01f, leaveSeconds);
            _raidMoveSpeed = Mathf.Max(0.01f, moveSpeed);
            _isFleeing = false;
            _isChasing = false;
            _hasLeftRaid = false;
            CancelDogAttack();
        }

        /// <summary>
        /// Restores a saved raid Dog's current HP without exceeding its maximum.
        /// </summary>
        public void SetCurrentHp(float hp)
        {
            if (data != null && !_isDead)
            {
                data.CurrentHp = Mathf.Clamp(hp, 0f, data.MaxHp);
            }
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
            _hitFlashRemaining = HitFlashSeconds;
            Debug.Log($"{data.Species} HP: {data.CurrentHp}/{data.MaxHp}.", this);
            if (data.CurrentHp <= 0f)
            {
                _isDead = true;
                _isFleeing = false;
                _isChasing = false;
                CancelDogAttack();
                data.Position = transform.position;
                Destroy(gameObject);
                return;
            }

            if (_isRaidDog)
            {
                _pauseTimer = 0f;
                return;
            }

            if (data.Species == MonsterSpecies.Dog && !IsBelowCaptureThreshold())
            {
                _pauseTimer = 0f;
                return;
            }

            _isFleeing = true;
            _fleeTimer = FleeDuration;
            _pauseTimer = 0f;
            _isChasing = false;
            CancelDogAttack();
            _targetPosition = ChooseFleeTargetPosition();
        }

        /// <summary>
        /// Captures this monster if its HP is at or below the weakened threshold.
        /// </summary>
        public bool TryCapture()
        {
            if (data == null || data.IsCaptured || _isDead ||
                (double)data.CurrentHp / data.MaxHp > (double)CaptureThreshold)
            {
                return false;
            }

            data.IsCaptured = true;
            data.Position = transform.position;
            return true;
        }

        private bool UpdateDogCombat(float deltaTime)
        {
            if (_attackCooldownRemaining > 0f)
            {
                _attackCooldownRemaining = Mathf.Max(0f, _attackCooldownRemaining - deltaTime);
            }

            if (_playerTransform == null || _playerState == null || _playerState.Health <= 0f)
            {
                StopDogCombat();
                return false;
            }

            Vector3 playerPosition = _playerTransform.position;
            float distance = FlatDistance(transform.position, playerPosition);
            bool blocked = _landPurchaseManager != null &&
                _landPurchaseManager.IsMonsterBlockedByPerimeter(transform.position, playerPosition);

            if (_isChasing && (distance > giveUpRange || blocked))
            {
                StopDogCombat();
                _pauseTimer = UnityEngine.Random.Range(0.35f, 1.25f);
                data.Position = transform.position;
                return false;
            }

            if (!_isChasing)
            {
                if (distance > chaseRange || blocked)
                {
                    return false;
                }

                _isChasing = true;
                _pauseTimer = 0f;
                _targetPosition = transform.position;
            }

            FacePlayer(playerPosition);
            if (_isWindingUp)
            {
                _windUpRemaining -= deltaTime;
                if (_windUpRemaining <= 0f)
                {
                    _isWindingUp = false;
                    _windUpRemaining = 0f;
                    _windUpTotal = 0f;
                    _attackCooldownRemaining = attackCooldownSeconds;
                    if (CanDogHitPlayer(distance, blocked))
                    {
                        _playerState.SetHealth(_playerState.Health - attackDamage);
                        Debug.Log(
                            $"Dog attacked for {attackDamage} damage. Player Health: {_playerState.Health}.",
                            this);
                    }
                }

                data.Position = transform.position;
                return true;
            }

            if (_attackCooldownRemaining > 0f)
            {
                data.Position = transform.position;
                return true;
            }

            if (distance <= attackRange && !blocked)
            {
                _isWindingUp = true;
                _windUpRemaining = windUpSeconds;
                _windUpTotal = Mathf.Max(windUpSeconds, 0.0001f);
                data.Position = transform.position;
                return true;
            }

            Vector3 targetPosition = ClampToPlayfield(playerPosition);
            targetPosition.y = _groundY;
            float speed = moveSpeed * chaseSpeedMultiplier;
            Vector3 nextPosition = Vector3.MoveTowards(
                transform.position,
                targetPosition,
                speed * deltaTime);
            nextPosition.y = _groundY;
            if (_landPurchaseManager != null &&
                _landPurchaseManager.IsMonsterBlockedByPerimeter(transform.position, nextPosition))
            {
                StopDogCombat();
                _pauseTimer = UnityEngine.Random.Range(0.35f, 1.25f);
                data.Position = transform.position;
                return false;
            }

            Vector3 displacement = nextPosition - transform.position;
            transform.position = nextPosition;
            data.Position = transform.position;
            if (displacement.sqrMagnitude > 0.000001f)
            {
                transform.rotation = Quaternion.LookRotation(displacement);
            }

            return true;
        }

        private void UpdateRaidDog(float deltaTime)
        {
            if (_attackCooldownRemaining > 0f)
            {
                _attackCooldownRemaining = Mathf.Max(0f, _attackCooldownRemaining - deltaTime);
            }

            if (_playerTransform == null || _playerState == null)
            {
                CancelDogAttack();
                return;
            }

            Vector3 playerPosition = _playerTransform.position;
            bool blocked = _landPurchaseManager != null &&
                _landPurchaseManager.IsMonsterBlockedByPerimeter(transform.position, playerPosition);
            bool targetIsWall = _playerState.Health <= 0f || blocked;
            Vector3 targetPosition;
            float distance;
            WallEdgeKey wallKey = default;

            if (!targetIsWall)
            {
                targetPosition = playerPosition;
                targetPosition.y = _groundY;
                distance = FlatDistance(transform.position, targetPosition);
            }
            else
            {
                if (_landPurchaseManager == null ||
                    !_landPurchaseManager.TryGetNearestIntactSegment(
                        transform.position,
                        out wallKey,
                        out targetPosition,
                        out distance))
                {
                    if (_isWindingUp && _windingUpOnWall)
                    {
                        CancelDogAttack();
                    }

                    return;
                }

                targetPosition.y = _groundY;
            }

            Vector3 look = targetPosition - transform.position;
            look.y = 0f;
            if (look.sqrMagnitude > 0.0001f)
            {
                transform.rotation = Quaternion.LookRotation(look);
            }

            if (_isWindingUp)
            {
                _windUpRemaining -= deltaTime;
                if (_windUpRemaining <= 0f)
                {
                    bool wasWallAttack = _windingUpOnWall;
                    WallEdgeKey attackedWallKey = _windingUpWallKey;
                    _isWindingUp = false;
                    _windUpRemaining = 0f;
                    _windUpTotal = 0f;
                    _windingUpOnWall = false;
                    _attackCooldownRemaining = attackCooldownSeconds;

                    if (wasWallAttack)
                    {
                        if (_landPurchaseManager != null && _landPurchaseManager.IsSegmentIntact(attackedWallKey))
                        {
                            _landPurchaseManager.DamageSegment(attackedWallKey, attackDamage);
                        }
                    }
                    else if (CanDogHitPlayer(distance, blocked))
                    {
                        _playerState.SetHealth(_playerState.Health - attackDamage);
                        Debug.Log($"Dog attacked for {attackDamage} damage. Player Health: {_playerState.Health}.", this);
                    }
                }

                return;
            }

            if (_attackCooldownRemaining > 0f)
            {
                return;
            }

            if (distance <= attackRange)
            {
                _isWindingUp = true;
                _windingUpOnWall = targetIsWall;
                _windingUpWallKey = wallKey;
                _windUpRemaining = windUpSeconds;
                _windUpTotal = Mathf.Max(windUpSeconds, 0.0001f);
                return;
            }

            float speed = Mathf.Max(0.01f, _raidMoveSpeed);
            Vector3 nextPosition = Vector3.MoveTowards(transform.position, targetPosition, speed * deltaTime);
            nextPosition.y = _groundY;
            transform.position = ClampToPlayfield(nextPosition);
        }

        private bool CanDogHitPlayer(float distance, bool blocked)
        {
            if (blocked || distance > attackRange || _playerState == null || _playerState.Health <= 0f)
            {
                return false;
            }

            return _playerCombat == null || !_playerCombat.IsInvulnerable;
        }

        private void FacePlayer(Vector3 playerPosition)
        {
            Vector3 look = playerPosition - transform.position;
            look.y = 0f;
            if (look.sqrMagnitude > 0.0001f)
            {
                transform.rotation = Quaternion.LookRotation(look);
            }
        }

        private void StopDogCombat()
        {
            _isChasing = false;
            _attackCooldownRemaining = 0f;
            CancelDogAttack();
        }

        private void CancelDogAttack()
        {
            _isWindingUp = false;
            _windUpRemaining = 0f;
            _windUpTotal = 0f;
            _windingUpOnWall = false;
        }

        private void HandlePlayerTeleported()
        {
            StopDogCombat();
        }

        private void HandlePlayerHealthChanged(float currentHealth, float maximumHealth)
        {
            if (currentHealth <= 0f)
            {
                StopDogCombat();
            }
        }

        private bool IsBelowCaptureThreshold()
        {
            return data != null &&
                   data.MaxHp > 0f &&
                   (double)data.CurrentHp / data.MaxHp <= (double)CaptureThreshold;
        }

        private static float FlatDistance(Vector3 first, Vector3 second)
        {
            float deltaX = first.x - second.x;
            float deltaZ = first.z - second.z;
            return Mathf.Sqrt(deltaX * deltaX + deltaZ * deltaZ);
        }

        private void CacheVisuals()
        {
            if (_visualsCached)
            {
                return;
            }

            _renderer = GetComponent<Renderer>();
            _baseScale = transform.localScale;
            if (_renderer != null)
            {
                _material = _renderer.material;
                _baseColor = _material.color;
            }

            _visualsCached = true;
        }

        private void UpdateVisuals(float deltaTime)
        {
            CacheVisuals();
            if (_hitFlashRemaining > 0f)
            {
                _hitFlashRemaining = Mathf.Max(0f, _hitFlashRemaining - deltaTime);
            }

            Color color = _baseColor;
            Vector3 scale = _baseScale;
            if (_isWindingUp)
            {
                float progress = _windUpTotal > 0f
                    ? 1f - Mathf.Clamp01(_windUpRemaining / _windUpTotal)
                    : 1f;
                color = Color.Lerp(_baseColor, new Color(1f, 0.2f, 0.1f), progress);
                scale = _baseScale * (1f + WindUpScaleFactor * progress);
            }

            if (_hitFlashRemaining > 0f)
            {
                float flash = Mathf.Clamp01(_hitFlashRemaining / HitFlashSeconds);
                color = Color.Lerp(color, Color.white, flash);
                scale *= 1f + (HitPulseScale - 1f) * flash;
            }

            if (_material != null)
            {
                _material.color = color;
            }

            transform.localScale = scale;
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
