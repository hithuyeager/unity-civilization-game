using System;
using Civilization.Player;
using Civilization.UI;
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
        private const float HabitatSampleSpacing = 0.5f;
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
        private HexGridManager _habitatGrid;
        private BiomeType _requiredBiome;
        private bool _hasBiomeConstraint;
        private UnitHealthBar _healthBar;

        /// <summary>
        /// Raised once when this wild monster is destroyed without being captured.
        /// </summary>
        public event Action<WildMonster> Lost;

        public MonsterData Data => data;
        public bool IsCaptured => data != null && data.IsCaptured;
        public bool IsDead => _isDead;
        public bool IsFleeing => _isFleeing;
        public bool IsChasing => _isChasing;
        public bool IsWindingUp => _isWindingUp;

        private void Start()
        {
            if (data == null)
            {
                Debug.LogError("WildMonster must be initialized before it starts roaming.", this);
                enabled = false;
                return;
            }

            CacheVisuals();
            CreateHealthBar();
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
            Vector3 nextPosition = ClampToPlayfield(Vector3.MoveTowards(
                transform.position,
                _targetPosition,
                speed * deltaTime));
            if (!IsPathAllowed(transform.position, nextPosition))
            {
                if (_isFleeing)
                {
                    _targetPosition = ChooseFleeTargetPosition();
                }
                else if (_hasBiomeConstraint)
                {
                    _targetPosition = ChooseTargetPosition();
                }
                else
                {
                    _targetPosition = transform.position;
                    _pauseTimer = UnityEngine.Random.Range(0.35f, 1.25f);
                }
                data.Position = transform.position;
                return;
            }

            transform.position = nextPosition;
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
        /// Constrains this monster to Forest hexes. Used for wild horses.
        /// </summary>
        public void ConfigureForestHabitat(HexGridManager gridManager)
        {
            if (gridManager == null)
            {
                throw new ArgumentNullException(nameof(gridManager));
            }

            _habitatGrid = gridManager;
            _requiredBiome = BiomeType.Forest;
            _hasBiomeConstraint = true;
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
            RefreshHealthBar();
            Debug.Log($"{data.Species} HP: {data.CurrentHp}/{data.MaxHp}.", this);
            if (data.CurrentHp <= 0f)
            {
                RemoveAsLost();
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
        /// Gets whether this monster's HP is at or below the weakened capture threshold.
        /// </summary>
        public bool CanCapture()
        {
            return data != null &&
                   !data.IsCaptured &&
                   !_isDead &&
                   data.MaxHp > 0f &&
                   (double)data.CurrentHp / data.MaxHp <= (double)CaptureThreshold;
        }

        /// <summary>
        /// Captures this monster if its HP is at or below the weakened threshold.
        /// </summary>
        public bool TryCapture()
        {
            if (!CanCapture())
            {
                return false;
            }

            data.IsCaptured = true;
            data.Position = transform.position;
            return true;
        }

        /// <summary>
        /// Returns whether a horse is above zero HP and strictly below the supplied HP ratio.
        /// </summary>
        public bool IsHorseCapturable(float hpThreshold)
        {
            if (data == null ||
                data.Species != MonsterSpecies.Horse ||
                data.IsCaptured ||
                _isDead ||
                data.MaxHp <= 0f ||
                data.CurrentHp <= 0f)
            {
                return false;
            }

            double ratio = (double)data.CurrentHp / data.MaxHp;
            return ratio < (double)Mathf.Clamp01(hpThreshold);
        }

        /// <summary>
        /// Rolls a horse capture attempt. A failed roll destroys the horse as a loss.
        /// </summary>
        public bool TryCaptureHorse(float hpThreshold, float successChance)
        {
            if (!IsHorseCapturable(hpThreshold))
            {
                return false;
            }

            float chance = Mathf.Clamp01(successChance);
            bool captured = chance >= 1f ||
                            (chance > 0f && UnityEngine.Random.value < chance);
            if (!captured)
            {
                data.CurrentHp = 0f;
                RemoveAsLost();
                return false;
            }

            data.IsCaptured = true;
            data.Position = transform.position;
            return true;
        }

        private void RemoveAsLost()
        {
            if (data == null)
            {
                return;
            }

            _isDead = true;
            _isFleeing = false;
            _isChasing = false;
            CancelDogAttack();
            _healthBar?.SetVisible(false);
            data.Position = transform.position;
            Lost?.Invoke(this);
            Destroy(gameObject);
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

        private void CreateHealthBar()
        {
            if (data == null || data.Species != MonsterSpecies.Dog)
            {
                return;
            }

            _healthBar = UnitHealthBar.Attach(gameObject, true, true, CaptureThreshold);
            RefreshHealthBar();
        }

        private void RefreshHealthBar()
        {
            if (_healthBar == null || data == null)
            {
                return;
            }

            _healthBar.SetHealth(data.CurrentHp, data.MaxHp);
            _healthBar.SetVisible(!data.IsCaptured && !_isDead && data.CurrentHp > 0f);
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
            if (_hasBiomeConstraint)
            {
                return ChooseHabitatTargetPosition();
            }

            for (int attempt = 0; attempt < 12; attempt++)
            {
                Vector2 offset = UnityEngine.Random.insideUnitCircle * roamingRadius;
                Vector3 candidate = ClampToPlayfield(
                    _spawnPosition + new Vector3(offset.x, 0f, offset.y));
                if (IsInsideHabitat(candidate))
                {
                    return candidate;
                }
            }

            return _spawnPosition;
        }

        private Vector3 ChooseHabitatTargetPosition()
        {
            Vector3 origin = transform.position;
            float radius = Mathf.Max(roamingRadius, 0.5f);
            for (int attempt = 0; attempt < 32; attempt++)
            {
                Vector2 offset = UnityEngine.Random.insideUnitCircle * radius;
                Vector3 candidate = ClampToPlayfield(origin + new Vector3(offset.x, 0f, offset.y));
                if ((candidate - origin).sqrMagnitude < 0.01f || !IsPathAllowed(origin, candidate))
                {
                    continue;
                }

                return candidate;
            }

            int startAngleIndex = UnityEngine.Random.Range(0, 16);
            for (int ring = 0; ring < 3; ring++)
            {
                float ringRadius = radius * (1f - ring * 0.3f);
                for (int i = 0; i < 16; i++)
                {
                    float angle = (startAngleIndex + i) * (Mathf.PI * 2f / 16f);
                    Vector3 candidate = ClampToPlayfield(origin + new Vector3(
                        Mathf.Cos(angle) * ringRadius,
                        0f,
                        Mathf.Sin(angle) * ringRadius));
                    if ((candidate - origin).sqrMagnitude < 0.01f || !IsPathAllowed(origin, candidate))
                    {
                        continue;
                    }

                    return candidate;
                }
            }

            return origin;
        }

        private bool IsInsideHabitat(Vector3 position)
        {
            if (!_hasBiomeConstraint)
            {
                return true;
            }

            return _habitatGrid != null &&
                   _habitatGrid.Tiles.TryGetValue(_habitatGrid.WorldToHex(position), out HexTileData tile) &&
                   tile.Biome == _requiredBiome;
        }

        private bool IsPathAllowed(Vector3 from, Vector3 to)
        {
            if (_hasBiomeConstraint && !IsPathInsideHabitat(from, to))
            {
                return false;
            }

            return _landPurchaseManager == null ||
                   !_landPurchaseManager.IsMonsterBlockedByPerimeter(from, to);
        }

        private bool IsPathInsideHabitat(Vector3 from, Vector3 to)
        {
            float distance = FlatDistance(from, to);
            int steps = Mathf.Max(1, Mathf.CeilToInt(distance / HabitatSampleSpacing));
            for (int i = 1; i <= steps; i++)
            {
                Vector3 sample = Vector3.Lerp(from, to, (float)i / steps);
                if (!IsInsideHabitat(sample))
                {
                    return false;
                }
            }

            return true;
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
            if (_hasBiomeConstraint)
            {
                return ChooseHabitatFleeTargetPosition(awayFromPlayer);
            }

            Vector3 bestTarget = transform.position;
            float bestScore = float.NegativeInfinity;
            ConsiderFleeDirection(awayFromPlayer, awayFromPlayer, ref bestTarget, ref bestScore);
            foreach (Vector3 direction in FleeDirections)
            {
                ConsiderFleeDirection(direction, awayFromPlayer, ref bestTarget, ref bestScore);
            }

            return bestScore > float.NegativeInfinity ? bestTarget : ChooseTargetPosition();
        }

        private Vector3 ChooseHabitatFleeTargetPosition(Vector3 awayFromPlayer)
        {
            Vector3 origin = transform.position;
            Vector3 bestTarget = origin;
            float bestScore = float.NegativeInfinity;
            float[] distanceFractions = { 1f, 0.65f, 0.35f };
            ConsiderHabitatFleeDirection(awayFromPlayer, awayFromPlayer, distanceFractions, ref bestTarget, ref bestScore);
            const int directionCount = 24;
            for (int i = 0; i < directionCount; i++)
            {
                float angle = i * (Mathf.PI * 2f / directionCount);
                Vector3 direction = new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle));
                ConsiderHabitatFleeDirection(direction, awayFromPlayer, distanceFractions, ref bestTarget, ref bestScore);
            }

            return bestScore > float.NegativeInfinity ? bestTarget : ChooseHabitatTargetPosition();
        }

        private void ConsiderHabitatFleeDirection(
            Vector3 direction,
            Vector3 awayFromPlayer,
            float[] distanceFractions,
            ref Vector3 bestTarget,
            ref float bestScore)
        {
            Vector3 origin = transform.position;
            for (int i = 0; i < distanceFractions.Length; i++)
            {
                Vector3 candidate = ClampToPlayfield(origin + direction * (FleeDistance * distanceFractions[i]));
                Vector3 displacement = candidate - origin;
                displacement.y = 0f;
                float distance = displacement.magnitude;
                if (distance <= 0.1f || !IsPathAllowed(origin, candidate))
                {
                    continue;
                }

                float score = Vector3.Dot(displacement / distance, awayFromPlayer) * distance;
                if (score > bestScore)
                {
                    bestScore = score;
                    bestTarget = candidate;
                }
            }
        }

        private void ConsiderFleeDirection(
            Vector3 direction,
            Vector3 awayFromPlayer,
            ref Vector3 bestTarget,
            ref float bestScore)
        {
            Vector3 candidate = ClampToPlayfield(transform.position + direction * FleeDistance);
            if (!IsInsideHabitat(candidate))
            {
                return;
            }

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
