using Civilization.Clan;
using Civilization.Monsters;
using Civilization.UI;
using UnityEngine;

namespace Civilization.World
{
    /// <summary>
    /// Drives a gate-assigned boss display during guard fights. This only moves the visual;
    /// it is not a wild boss and has no combat, capture, or collision state of its own.
    /// </summary>
    public sealed class GateBossDefender : MonoBehaviour
    {
        private enum DefenderState
        {
            Idle,
            Chasing,
            Returning
        }

        private Transform _motion;
        private DefenderState _state = DefenderState.Idle;
        private WildMonster _target;
        private WildMonster _reachBlockedTarget;
        private float _rangeFromPost = 15f;
        private float _attackDamage = 15f;
        private float _attackInterval = 2f;
        private float _attackDistance = 3f;
        private float _moveSpeed = 6f;
        private float _flightHeight = 4f;
        private int _clanLevel = ClanCombatScaling.MinClanLevel;
        private float _dutyBaseMaxHp = 500f;
        private float _dutyHpBonusPerClanLevelAbove1 = 0.2f;
        private float _currentHp;
        private float _maxHp;
        private UnitHealthBar _healthBar;
        private float _attackCooldownRemaining;

        public WildMonster Target => _target;
        public bool IsEngaged => _state != DefenderState.Idle;

        /// <summary>
        /// Connects the defender to the moving visual transform and its Inspector-configured values.
        /// </summary>
        public void Initialize(
            Transform motion,
            float rangeFromPost,
            float attackDamage,
            float attackInterval,
            float attackDistance,
            float moveSpeed,
            float flightHeight,
            float dutyBaseMaxHp,
            float dutyHpBonusPerClanLevelAbove1,
            int clanLevel)
        {
            _motion = motion;
            _rangeFromPost = Mathf.Max(0f, rangeFromPost);
            _attackDamage = Mathf.Max(0f, attackDamage);
            _attackInterval = Mathf.Max(0.01f, attackInterval);
            _attackDistance = Mathf.Max(0f, attackDistance);
            _moveSpeed = Mathf.Max(0f, moveSpeed);
            _flightHeight = Mathf.Max(0f, flightHeight);
            _dutyBaseMaxHp = Mathf.Max(1f, dutyBaseMaxHp);
            _dutyHpBonusPerClanLevelAbove1 = Mathf.Max(0f, dutyHpBonusPerClanLevelAbove1);
            _clanLevel = Mathf.Clamp(
                clanLevel,
                ClanCombatScaling.MinClanLevel,
                ClanCombatScaling.MaxClanLevel);
            _maxHp = CalculateDutyMaxHp();
            _currentHp = _maxHp;
            EnsureHealthBar();
            ResetToPost();
        }

        /// <summary>
        /// Updates the clan level used for damage and duty HP without changing base values.
        /// </summary>
        public void SetClanLevel(int clanLevel)
        {
            int clampedLevel = Mathf.Clamp(
                clanLevel,
                ClanCombatScaling.MinClanLevel,
                ClanCombatScaling.MaxClanLevel);
            if (clampedLevel == _clanLevel)
            {
                return;
            }

            _clanLevel = clampedLevel;
            if (_maxHp <= 0f)
            {
                return;
            }

            float ratio = Mathf.Clamp01(_currentHp / _maxHp);
            _maxHp = CalculateDutyMaxHp();
            _currentHp = Mathf.Clamp(ratio * _maxHp, 0f, _maxHp);
            RefreshHealthBar();
        }

        private float CalculateDutyMaxHp()
        {
            return ClanCombatScaling.ScaleDefenderHealth(
                _dutyBaseMaxHp,
                _clanLevel,
                _dutyHpBonusPerClanLevelAbove1);
        }

        private void EnsureHealthBar()
        {
            if (_motion == null)
            {
                return;
            }

            if (_healthBar != null && _healthBar.gameObject != _motion.gameObject)
            {
                _healthBar.Dispose();
                _healthBar = null;
            }

            if (_healthBar == null)
            {
                _healthBar = UnitHealthBar.Attach(_motion.gameObject, false, false, 0f);
            }

            RefreshHealthBar();
        }

        private void RefreshHealthBar()
        {
            if (_healthBar == null)
            {
                return;
            }

            _healthBar.SetHealth(_currentHp, _maxHp);
            _healthBar.SetVisible(true);
        }

        /// <summary>
        /// Offers a guard's Dog target to this boss. Repeated calls for the active target are ignored.
        /// </summary>
        public void JoinFight(WildMonster enemy)
        {
            if (_motion == null || !IsLivingDog(enemy) || _state != DefenderState.Idle)
            {
                return;
            }

            if (_reachBlockedTarget != null)
            {
                if (_reachBlockedTarget == enemy && !IsTargetReachable(enemy))
                {
                    return;
                }

                _reachBlockedTarget = null;
            }

            if (!IsTargetReachable(enemy))
            {
                _reachBlockedTarget = enemy;
                return;
            }

            _target = enemy;
            _attackCooldownRemaining = 0f;
            _state = DefenderState.Chasing;
        }

        /// <summary>
        /// Ends the current fight and flies back to the post.
        /// </summary>
        public void EndFight()
        {
            if (_state != DefenderState.Chasing)
            {
                return;
            }

            BeginReturn(false);
        }

        /// <summary>
        /// Cancels immediately and returns the display to its exact post pose.
        /// </summary>
        public void CancelFight()
        {
            ResetToPost();
        }

        private void Update()
        {
            if (_motion == null || _state == DefenderState.Idle)
            {
                return;
            }

            if (_state == DefenderState.Returning)
            {
                UpdateReturning();
                return;
            }

            float deltaTime = Time.deltaTime;
            if (deltaTime <= 0f)
            {
                return;
            }

            if (_attackCooldownRemaining > 0f)
            {
                _attackCooldownRemaining = Mathf.Max(0f, _attackCooldownRemaining - deltaTime);
            }

            if (!IsLivingDog(_target))
            {
                BeginReturn(false);
                return;
            }

            if (!IsTargetReachable(_target))
            {
                BeginReturn(true);
                return;
            }

            UpdateChase(_target, deltaTime);
        }

        private void UpdateChase(WildMonster target, float deltaTime)
        {
            Vector3 postPosition = transform.position;
            Vector3 targetPosition = target.transform.position;
            Vector3 currentPosition = _motion.position;
            Vector3 desired = targetPosition;
            desired.y = postPosition.y + _flightHeight;
            desired = ClampToRange(postPosition, desired);

            float step = _moveSpeed * deltaTime;
            float arrivalTolerance = Mathf.Max(0.15f, step + 0.05f);
            bool atHoverPoint = (desired - currentPosition).sqrMagnitude <=
                                arrivalTolerance * arrivalTolerance;
            if (atHoverPoint &&
                FlatDistance(currentPosition, targetPosition) <= _attackDistance)
            {
                FaceTarget(targetPosition);
                float attackDamage = ClanCombatScaling.ScaleDamage(_attackDamage, _clanLevel);
                if (_attackCooldownRemaining <= 0f && attackDamage > 0f)
                {
                    target.TakeDamage(attackDamage);
                    _attackCooldownRemaining = _attackInterval;
                    if (!IsLivingDog(target))
                    {
                        BeginReturn(false);
                    }
                }

                return;
            }

            if (step <= 0f)
            {
                return;
            }

            Vector3 nextPosition = Vector3.MoveTowards(
                currentPosition,
                desired,
                step);
            nextPosition = ClampToRange(postPosition, nextPosition);

            Vector3 movement = nextPosition - currentPosition;
            movement.y = 0f;
            _motion.position = nextPosition;
            if (movement.sqrMagnitude > 0.000001f)
            {
                _motion.rotation = Quaternion.LookRotation(movement, Vector3.up);
            }
            else
            {
                FaceTarget(targetPosition);
            }
        }

        private void UpdateReturning()
        {
            if (_state != DefenderState.Returning)
            {
                return;
            }

            float deltaTime = Time.deltaTime;
            if (deltaTime <= 0f)
            {
                return;
            }

            Vector3 postPosition = transform.position;
            Vector3 currentPosition = _motion.position;
            if (FlatDistance(currentPosition, postPosition) <= 0.01f &&
                Mathf.Abs(currentPosition.y - postPosition.y) <= 0.01f)
            {
                LandAtPost();
                return;
            }

            if (_moveSpeed <= 0f)
            {
                return;
            }

            Vector3 nextPosition = Vector3.MoveTowards(
                currentPosition,
                postPosition,
                _moveSpeed * deltaTime);
            Vector3 movement = nextPosition - currentPosition;
            movement.y = 0f;
            _motion.position = nextPosition;
            if (movement.sqrMagnitude > 0.000001f)
            {
                _motion.rotation = Quaternion.LookRotation(movement, Vector3.up);
            }

            if ((nextPosition - postPosition).sqrMagnitude <= 0.0001f)
            {
                LandAtPost();
            }
        }

        private void BeginReturn(bool targetOutOfReach)
        {
            if (targetOutOfReach && _target != null)
            {
                _reachBlockedTarget = _target;
            }

            _target = null;
            _attackCooldownRemaining = 0f;
            _state = DefenderState.Returning;
        }

        private void LandAtPost()
        {
            _target = null;
            _attackCooldownRemaining = 0f;
            _state = DefenderState.Idle;
            ApplyPostPose();
        }

        private void ResetToPost()
        {
            _target = null;
            _reachBlockedTarget = null;
            _attackCooldownRemaining = 0f;
            _state = DefenderState.Idle;
            ApplyPostPose();
        }

        private void ApplyPostPose()
        {
            if (_motion == null)
            {
                return;
            }

            _motion.localPosition = Vector3.zero;
            _motion.localRotation = Quaternion.identity;
        }

        private bool IsTargetReachable(WildMonster target)
        {
            if (!IsLivingDog(target))
            {
                return false;
            }

            float horizontalReach = GetMaximumHorizontalReach();
            return FlatDistance(transform.position, target.transform.position) <=
                   horizontalReach + _attackDistance;
        }

        private float GetMaximumHorizontalReach()
        {
            float verticalReach = Mathf.Min(_flightHeight, _rangeFromPost);
            return Mathf.Sqrt(Mathf.Max(
                0f,
                _rangeFromPost * _rangeFromPost - verticalReach * verticalReach));
        }

        private Vector3 ClampToRange(Vector3 postPosition, Vector3 position)
        {
            Vector3 offset = position - postPosition;
            float distanceSq = offset.sqrMagnitude;
            float maxDistanceSq = _rangeFromPost * _rangeFromPost;
            if (distanceSq <= maxDistanceSq || distanceSq <= 0.000001f)
            {
                return position;
            }

            float scale = _rangeFromPost / Mathf.Sqrt(distanceSq);
            return postPosition + offset * scale;
        }

        private void FaceTarget(Vector3 targetPosition)
        {
            Vector3 look = targetPosition - _motion.position;
            look.y = 0f;
            if (look.sqrMagnitude > 0.0001f)
            {
                _motion.rotation = Quaternion.LookRotation(look, Vector3.up);
            }
        }

        private static bool IsLivingDog(WildMonster monster)
        {
            return monster != null &&
                   monster.Data != null &&
                   monster.Data.Species == MonsterSpecies.Dog &&
                   !monster.IsCaptured &&
                   !monster.IsDead;
        }

        private static float FlatDistance(Vector3 first, Vector3 second)
        {
            float deltaX = first.x - second.x;
            float deltaZ = first.z - second.z;
            return Mathf.Sqrt(deltaX * deltaX + deltaZ * deltaZ);
        }
    }
}
