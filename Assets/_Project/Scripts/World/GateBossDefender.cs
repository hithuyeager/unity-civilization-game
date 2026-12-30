using Civilization.Clan;
using Civilization.Monsters;
using Civilization.UI;
using UnityEngine;

namespace Civilization.World
{
    /// <summary>
    /// Drives a gate-assigned boss display during fights. Duty health lives in the shared
    /// defense session; this component only moves and presents the boss.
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
        private GateAssignmentManager _defense;
        private DefenderHandle _handle;
        private DefenderState _state = DefenderState.Idle;
        private WildMonster _target;
        private WildMonster _reachBlockedTarget;
        private float _rangeFromPost = 15f;
        private float _attackDamage = 15f;
        private float _attackInterval = 2f;
        private float _attackDistance = 3f;
        private float _moveSpeed = 6f;
        private float _flightHeight = 4f;
        private UnitHealthBar _healthBar;
        private float _attackCooldownRemaining;

        public WildMonster Target => _target;
        public bool IsEngaged => _state != DefenderState.Idle;
        public Vector3 TargetPosition => _motion != null ? _motion.position : transform.position;

        /// <summary>
        /// Connects the defender to the moving visual transform and its Inspector-configured values.
        /// </summary>
        public void Initialize(
            Transform motion,
            GateAssignmentManager defense,
            DefenderHandle handle,
            float rangeFromPost,
            float attackDamage,
            float attackInterval,
            float attackDistance,
            float moveSpeed,
            float flightHeight)
        {
            _motion = motion;
            _defense = defense;
            _handle = handle;
            _rangeFromPost = Mathf.Max(0f, rangeFromPost);
            _attackDamage = Mathf.Max(0f, attackDamage);
            _attackInterval = Mathf.Max(0.01f, attackInterval);
            _attackDistance = Mathf.Max(0f, attackDistance);
            _moveSpeed = Mathf.Max(0f, moveSpeed);
            _flightHeight = Mathf.Max(0f, flightHeight);
            EnsureHealthBar();
            ResetToPost();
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
            if (_healthBar == null || _defense == null ||
                !_defense.TryGetDefenderHealth(_handle, out GateDefenseSession.HealthSnapshot health))
            {
                return;
            }

            _healthBar.SetHealth(health.CurrentHp, health.MaxHp);
            _healthBar.SetKnockedOut(health.IsDown);
            _healthBar.SetVisible(true);
        }

        /// <summary>
        /// Refreshes the bar immediately after a clan-level maximum change.
        /// </summary>
        public void RefreshFromDefense()
        {
            RefreshHealthBar();
        }

        /// <summary>
        /// Stops fighting and returns to the post while knocked out.
        /// </summary>
        public void NotifyKnockedOut()
        {
            _attackCooldownRemaining = 0f;
            _reachBlockedTarget = null;
            if (_state == DefenderState.Chasing)
            {
                BeginReturn(false);
            }
            else if (_state == DefenderState.Idle)
            {
                _target = null;
                ApplyPostPose();
            }

            RefreshHealthBar();
        }

        private bool IsKnockedOut()
        {
            return _defense == null || _defense.IsDefenderDown(_handle);
        }

        /// <summary>
        /// Offers a guard's Dog target to this boss. Repeated calls for the active target are ignored.
        /// </summary>
        public void JoinFight(WildMonster enemy)
        {
            if (_motion == null || IsKnockedOut() || !IsLivingDog(enemy) || _state != DefenderState.Idle)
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
            RefreshHealthBar();
            if (_motion == null)
            {
                return;
            }

            if (IsKnockedOut())
            {
                if (_state == DefenderState.Chasing)
                {
                    BeginReturn(false);
                }

                if (_state == DefenderState.Returning)
                {
                    UpdateReturning();
                }
                else
                {
                    _target = null;
                    ApplyPostPose();
                }

                return;
            }

            if (_state == DefenderState.Idle)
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
                float attackDamage = ClanCombatScaling.ScaleDamage(
                    _attackDamage,
                    _defense != null ? _defense.ClanLevel : ClanCombatScaling.MinClanLevel);
                if (_attackCooldownRemaining <= 0f && attackDamage > 0f)
                {
                    if (_defense == null ||
                        !_defense.TryDefenderAttackDog(_handle, target, attackDamage))
                    {
                        if (IsKnockedOut())
                        {
                            NotifyKnockedOut();
                        }
                        return;
                    }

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
