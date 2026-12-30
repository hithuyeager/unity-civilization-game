using System;
using System.Collections.Generic;
using Civilization.Player;
using Civilization.UI;
using Civilization.World;
using UnityEngine;

namespace Civilization.DayNight
{
    /// <summary>
    /// Inspector-supplied combat and steering values for a single nighttime vampire raider.
    /// </summary>
    public readonly struct VampireRaiderSettings
    {
        public VampireRaiderSettings(
            float maxHp,
            float moveSpeed,
            float attackDamage,
            float wallDamage,
            float attackIntervalSeconds,
            float attackRange,
            float stuckCheckSeconds,
            float stuckMinProgress,
            float stuckRepositionDistance,
            float breachInsetDistance)
        {
            MaxHp = IsFinite(maxHp) ? Mathf.Max(0.01f, maxHp) : 1f;
            MoveSpeed = IsFinite(moveSpeed) ? Mathf.Max(0f, moveSpeed) : 0f;
            AttackDamage = IsFinite(attackDamage) ? Mathf.Max(0f, attackDamage) : 0f;
            WallDamage = IsFinite(wallDamage) ? Mathf.Max(0f, wallDamage) : 0f;
            AttackIntervalSeconds = IsFinite(attackIntervalSeconds)
                ? Mathf.Max(0.01f, attackIntervalSeconds)
                : 0.01f;
            AttackRange = IsFinite(attackRange) ? Mathf.Max(0f, attackRange) : 0f;
            StuckCheckSeconds = IsFinite(stuckCheckSeconds)
                ? Mathf.Max(0.01f, stuckCheckSeconds)
                : 0.01f;
            StuckMinProgress = IsFinite(stuckMinProgress) ? Mathf.Max(0f, stuckMinProgress) : 0f;
            StuckRepositionDistance = IsFinite(stuckRepositionDistance)
                ? Mathf.Max(0f, stuckRepositionDistance)
                : 0f;
            BreachInsetDistance = IsFinite(breachInsetDistance)
                ? Mathf.Max(0f, breachInsetDistance)
                : 0f;
        }

        public float MaxHp { get; }
        public float MoveSpeed { get; }
        public float AttackDamage { get; }
        public float WallDamage { get; }
        public float AttackIntervalSeconds { get; }
        public float AttackRange { get; }
        public float StuckCheckSeconds { get; }
        public float StuckMinProgress { get; }
        public float StuckRepositionDistance { get; }
        public float BreachInsetDistance { get; }

        private static bool IsFinite(float value)
        {
            return !float.IsNaN(value) && !float.IsInfinity(value);
        }
    }

    /// <summary>
    /// Runtime-only nighttime raider that attacks intact perimeter segments, defenders, and the player.
    /// It is not a WildMonster, has no MonsterData, and cannot be captured or saved.
    /// </summary>
    public sealed class VampireRaider : MonoBehaviour, IDefenderTarget
    {
        private readonly List<PerimeterSegmentSnapshot> _segmentSnapshots = new();
        private readonly List<NightRaidWallCandidate> _wallCandidates = new();
        private readonly List<NightRaidDefenderCandidate> _defenderCandidates = new();
        private readonly List<NightRaidDefenderCandidate> _reachableDefenders = new();

        private LandPurchaseManager _landPurchaseManager;
        private GateAssignmentManager _gateAssignmentManager;
        private ThirdPersonLandMover _playerMover;
        private HexGridManager _gridManager;
        private VampireRaiderSettings _settings;
        private UnitHealthBar _healthBar;
        private float _currentHp;
        private float _attackCooldownRemaining;
        private float _stuckElapsedSeconds;
        private Vector3 _lastStuckCheckPosition;
        private Vector3 _lastMovementPoint;
        private bool _initialized;
        private bool _isDead;

        /// <summary>
        /// Raised once when the raider's health reaches zero.
        /// </summary>
        public event Action<VampireRaider> Died;

        public bool IsAlive => this != null && _initialized && !_isDead && _currentHp > 0f;
        public float CurrentHp => _currentHp;
        public float MaxHp => _settings.MaxHp;
        public NightRaidTargetDecision CurrentTarget { get; private set; } = NightRaidTargetDecision.None;
        public int StuckRecoveryCount { get; private set; }

        public Vector3 TargetPosition => transform.position;
        bool IDefenderTarget.IsTargetable => IsAlive;

        /// <summary>
        /// Connects this raider to the runtime raid systems and its Inspector-configured tuning.
        /// </summary>
        public void Initialize(
            LandPurchaseManager landPurchaseManager,
            GateAssignmentManager gateAssignmentManager,
            ThirdPersonLandMover playerMover,
            HexGridManager gridManager,
            VampireRaiderSettings settings)
        {
            _landPurchaseManager = landPurchaseManager;
            _gateAssignmentManager = gateAssignmentManager;
            _playerMover = playerMover;
            _gridManager = gridManager;
            _settings = settings;
            _currentHp = settings.MaxHp;
            _attackCooldownRemaining = 0f;
            _stuckElapsedSeconds = 0f;
            _lastStuckCheckPosition = transform.position;
            _lastMovementPoint = transform.position;
            _isDead = false;
            _initialized = true;
            CurrentTarget = NightRaidTargetDecision.None;
            StuckRecoveryCount = 0;

            if (_playerMover != null)
            {
                _playerMover.Teleported -= HandlePlayerTeleported;
                _playerMover.Teleported += HandlePlayerTeleported;
            }

            EnsureHealthBar();
            RefreshHealthBar();
        }

        private void OnDestroy()
        {
            if (_playerMover != null)
            {
                _playerMover.Teleported -= HandlePlayerTeleported;
                _playerMover = null;
            }
        }

        /// <summary>
        /// Advances targeting, movement, attacks, and stuck recovery for this raider.
        /// </summary>
        public void TickRaider(float deltaTime)
        {
            if (!_initialized || _isDead)
            {
                return;
            }

            if (float.IsNaN(deltaTime) || float.IsInfinity(deltaTime) || deltaTime <= 0f)
            {
                return;
            }

            if (_attackCooldownRemaining > 0f)
            {
                _attackCooldownRemaining = Mathf.Max(0f, _attackCooldownRemaining - deltaTime);
            }

            SelectTarget();

            NightRaidTargetKind targetKind = CurrentTarget.Kind;
            if (!TryResolveTargetPoint(targetKind, out Vector3 attackPoint, out Vector3 movementPoint))
            {
                CurrentTarget = NightRaidTargetDecision.None;
                _stuckElapsedSeconds = 0f;
                _lastStuckCheckPosition = transform.position;
                _lastMovementPoint = transform.position;
                return;
            }

            _lastMovementPoint = movementPoint;
            float distanceToAttackPoint = NightRaidTargeting.FlatDistance(transform.position, attackPoint);
            if (distanceToAttackPoint <= _settings.AttackRange)
            {
                _stuckElapsedSeconds = 0f;
                _lastStuckCheckPosition = transform.position;
                FacePoint(attackPoint);
                if (_attackCooldownRemaining <= 0f)
                {
                    ExecuteAttack(targetKind);
                }

                return;
            }

            FacePoint(movementPoint);
            Vector3 nextPosition = Vector3.MoveTowards(
                transform.position,
                movementPoint,
                _settings.MoveSpeed * deltaTime);
            if (IsFinite(nextPosition))
            {
                nextPosition.y = transform.position.y;
                transform.position = nextPosition;
            }

            _stuckElapsedSeconds += deltaTime;
            if (_stuckElapsedSeconds >= _settings.StuckCheckSeconds)
            {
                float progress = NightRaidTargeting.FlatDistance(transform.position, _lastStuckCheckPosition);
                if (progress < _settings.StuckMinProgress)
                {
                    TryRecoverFromStuck(movementPoint);
                }

                _lastStuckCheckPosition = transform.position;
                _stuckElapsedSeconds = 0f;
            }
        }

        /// <summary>
        /// Moves this same raider instance toward its current movement target while preserving HP and identity.
        /// </summary>
        public bool RecoverFromStuck()
        {
            return TryRecoverFromStuck(_lastMovementPoint);
        }

        /// <summary>
        /// Applies player melee or Dragon fire damage.
        /// </summary>
        public void TakeDamage(float amount)
        {
            ApplyDamage(amount);
        }

        /// <summary>
        /// Applies assigned defender damage without allowing capture or save records.
        /// </summary>
        public bool TakeDamageFromDefender(float amount, DefenderHandle attacker)
        {
            return ApplyDamage(amount);
        }

        private bool ApplyDamage(float amount)
        {
            if (!IsAlive || float.IsNaN(amount) || float.IsInfinity(amount) || amount <= 0f)
            {
                return false;
            }

            _currentHp = Mathf.Max(0f, _currentHp - amount);
            RefreshHealthBar();
            if (_currentHp <= 0f)
            {
                Die();
            }

            return true;
        }

        private void Die()
        {
            if (_isDead)
            {
                return;
            }

            _isDead = true;
            _currentHp = 0f;
            RefreshHealthBar();
            Died?.Invoke(this);
            if (this != null && gameObject != null)
            {
                gameObject.SetActive(false);
                if (Application.isPlaying)
                {
                    Destroy(gameObject);
                }
                else
                {
                    DestroyImmediate(gameObject);
                }
            }
        }

        private void EnsureHealthBar()
        {
            if (_healthBar == null)
            {
                _healthBar = UnitHealthBar.Attach(gameObject, false, false, 0f);
            }
        }

        private void RefreshHealthBar()
        {
            if (_healthBar == null)
            {
                return;
            }

            _healthBar.SetHealth(_currentHp, _settings.MaxHp);
            _healthBar.SetKnockedOut(false);
            _healthBar.SetVisible(true);
        }

        private void HandlePlayerTeleported()
        {
            _stuckElapsedSeconds = 0f;
            _lastStuckCheckPosition = transform.position;
        }

        private void SelectTarget()
        {
            if (_landPurchaseManager == null)
            {
                CurrentTarget = NightRaidTargetDecision.None;
                return;
            }

            _segmentSnapshots.Clear();
            _landPurchaseManager.CopyPerimeterSegments(_segmentSnapshots);
            _wallCandidates.Clear();
            for (int i = 0; i < _segmentSnapshots.Count; i++)
            {
                PerimeterSegmentSnapshot snapshot = _segmentSnapshots[i];
                _wallCandidates.Add(new NightRaidWallCandidate(
                    snapshot.Key,
                    snapshot.IsGate,
                    snapshot.Hp,
                    snapshot.MaxHp,
                    snapshot.Start,
                    snapshot.End,
                    snapshot.Midpoint));
            }

            _defenderCandidates.Clear();
            if (_gateAssignmentManager != null)
            {
                _gateAssignmentManager.ForEachAvailableDefender(
                    (DefenderHandle handle, Vector3 position) =>
                    {
                        _defenderCandidates.Add(new NightRaidDefenderCandidate(handle, position));
                    });
            }

            bool isInsideTerritory = _landPurchaseManager.IsPointInsideTerritory(transform.position);
            bool hasBreach = _landPurchaseManager.HasBreach;
            bool hasBreachSegment = _landPurchaseManager.TryGetNearestBreachSegment(
                transform.position,
                out _,
                out _,
                out _);

            _reachableDefenders.Clear();
            for (int i = 0; i < _defenderCandidates.Count; i++)
            {
                NightRaidDefenderCandidate defender = _defenderCandidates[i];
                if (IsTargetReachable(defender.Position, hasBreach, hasBreachSegment))
                {
                    _reachableDefenders.Add(defender);
                }
            }

            bool playerReachable = IsPlayerTargetable(out Vector3 playerPosition) &&
                                   IsTargetReachable(playerPosition, hasBreach, hasBreachSegment);

            CurrentTarget = NightRaidTargeting.SelectTarget(
                transform.position,
                isInsideTerritory,
                hasBreach,
                _wallCandidates,
                _reachableDefenders,
                playerReachable);
        }

        private bool IsTargetReachable(Vector3 targetPosition, bool hasBreach, bool hasBreachSegment)
        {
            if (_landPurchaseManager == null)
            {
                return true;
            }

            if (!_landPurchaseManager.IsRouteBlockedByPerimeter(transform.position, targetPosition))
            {
                return true;
            }

            return hasBreach && hasBreachSegment;
        }

        private bool IsPlayerTargetable(out Vector3 playerPosition)
        {
            playerPosition = default;
            if (_playerMover == null)
            {
                return false;
            }

            GameState state = _playerMover.State;
            if (state == null || state.Health <= 0f || _playerMover.IsDragonAirborne)
            {
                return false;
            }

            playerPosition = _playerMover.transform.position;
            return true;
        }

        private bool TryResolveTargetPoint(
            NightRaidTargetKind targetKind,
            out Vector3 attackPoint,
            out Vector3 movementPoint)
        {
            attackPoint = transform.position;
            movementPoint = transform.position;

            switch (targetKind)
            {
                case NightRaidTargetKind.WallSegment:
                    if (_landPurchaseManager == null ||
                        !_landPurchaseManager.TryGetSegmentSnapshot(
                            CurrentTarget.WallKey,
                            out PerimeterSegmentSnapshot snapshot) ||
                        !snapshot.IsIntact)
                    {
                        return false;
                    }

                    attackPoint = NightRaidTargeting.ClosestPointOnSegmentXZ(
                        transform.position,
                        snapshot.Start,
                        snapshot.End);
                    movementPoint = attackPoint;
                    return true;

                case NightRaidTargetKind.Defender:
                    if (_gateAssignmentManager == null ||
                        !_gateAssignmentManager.TryGetAvailableDefenderPosition(
                            CurrentTarget.DefenderHandle,
                            out Vector3 defenderPosition))
                    {
                        return false;
                    }

                    attackPoint = defenderPosition;
                    movementPoint = ResolveMovementPoint(defenderPosition);
                    return true;

                case NightRaidTargetKind.Player:
                    if (!IsPlayerTargetable(out Vector3 playerPosition))
                    {
                        return false;
                    }

                    attackPoint = playerPosition;
                    movementPoint = ResolveMovementPoint(playerPosition);
                    return true;

                default:
                    return false;
            }
        }

        private Vector3 ResolveMovementPoint(Vector3 targetPosition)
        {
            if (_landPurchaseManager == null ||
                !_landPurchaseManager.IsRouteBlockedByPerimeter(transform.position, targetPosition))
            {
                return targetPosition;
            }

            if (_landPurchaseManager.TryGetNearestBreachSegment(
                    transform.position,
                    out _,
                    out Vector3 midpoint,
                    out Vector3 outward))
            {
                Vector3 passage = midpoint - outward * _settings.BreachInsetDistance;
                passage.y = transform.position.y;
                if (IsFinite(passage))
                {
                    return passage;
                }
            }

            return targetPosition;
        }

        private void ExecuteAttack(NightRaidTargetKind targetKind)
        {
            switch (targetKind)
            {
                case NightRaidTargetKind.WallSegment:
                    if (_landPurchaseManager != null &&
                        _landPurchaseManager.DamageSegment(CurrentTarget.WallKey, _settings.WallDamage))
                    {
                        _attackCooldownRemaining = _settings.AttackIntervalSeconds;
                    }

                    break;

                case NightRaidTargetKind.Defender:
                    if (_gateAssignmentManager != null &&
                        _gateAssignmentManager.TryVampireAttackDefender(
                            CurrentTarget.DefenderHandle,
                            _settings.AttackDamage))
                    {
                        _attackCooldownRemaining = _settings.AttackIntervalSeconds;
                    }

                    break;

                case NightRaidTargetKind.Player:
                    if (IsPlayerTargetable(out _))
                    {
                        GameState state = _playerMover.State;
                        state.SetHealth(Mathf.Max(0f, state.Health - _settings.AttackDamage));
                        _attackCooldownRemaining = _settings.AttackIntervalSeconds;
                    }

                    break;
            }
        }

        private bool TryRecoverFromStuck(Vector3 movementPoint)
        {
            if (_isDead || _settings.StuckRepositionDistance <= 0f)
            {
                return false;
            }

            Vector3 delta = movementPoint - transform.position;
            delta.y = 0f;
            float distance = delta.magnitude;
            if (distance <= 0.0001f || !IsFinite(delta))
            {
                return false;
            }

            Vector3 direction = delta / distance;
            float step = Mathf.Min(_settings.StuckRepositionDistance, distance * 0.5f);
            if (step <= 0f)
            {
                return false;
            }

            Vector3 candidate = transform.position + direction * step;
            candidate.y = transform.position.y;
            if (!IsFinite(candidate) || !IsNavigableReposition(candidate))
            {
                return false;
            }

            transform.position = candidate;
            StuckRecoveryCount++;
            _lastStuckCheckPosition = candidate;
            _stuckElapsedSeconds = 0f;
            return true;
        }

        private bool IsNavigableReposition(Vector3 point)
        {
            if (_gridManager != null)
            {
                HexCoord coord = _gridManager.WorldToHex(point);
                if (!_gridManager.Tiles.TryGetValue(coord, out HexTileData tile) ||
                    tile.Biome == BiomeType.RiverLake)
                {
                    return false;
                }
            }

            if (_landPurchaseManager != null &&
                _landPurchaseManager.IsRouteBlockedByPerimeter(transform.position, point))
            {
                return false;
            }

            return true;
        }

        private void FacePoint(Vector3 point)
        {
            Vector3 direction = point - transform.position;
            direction.y = 0f;
            if (direction.sqrMagnitude <= 0.0001f)
            {
                return;
            }

            transform.rotation = Quaternion.LookRotation(direction, Vector3.up);
        }

        private static bool IsFinite(Vector3 value)
        {
            return IsFinite(value.x) && IsFinite(value.y) && IsFinite(value.z);
        }

        private static bool IsFinite(float value)
        {
            return !float.IsNaN(value) && !float.IsInfinity(value);
        }
    }
}
