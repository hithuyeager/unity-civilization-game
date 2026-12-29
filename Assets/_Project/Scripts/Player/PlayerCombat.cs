using Civilization.Monsters;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Civilization.Player
{
    /// <summary>
    /// Handles the player's melee combo and short invulnerable dodge.
    /// </summary>
    public sealed class PlayerCombat : MonoBehaviour
    {
        private const float DragonDamage = 25f;
        private const float DragonInteractionRange = 6f;

        [Header("Melee Combo")]
        [SerializeField, Min(0f)] private float firstHitDamage = 20f;
        [SerializeField, Min(0f)] private float secondHitDamage = 20f;
        [SerializeField, Min(0f)] private float thirdHitDamage = 35f;
        [SerializeField, Min(0.1f)] private float attackRange = 4f;
        [SerializeField, Min(0.01f)] private float comboResetSeconds = 0.8f;

        [Header("Dodge")]
        [SerializeField, Min(0f)] private float dodgeEnergyCost = 20f;
        [SerializeField, Min(0.01f)] private float dodgeSpeed = 20f;
        [SerializeField, Min(0.01f)] private float dodgeDuration = 0.18f;
        [SerializeField, Min(0f)] private float dodgeInvulnerabilitySeconds = 0.3f;
        [SerializeField, Min(0f)] private float dodgeCooldownSeconds = 0.8f;

        private readonly Collider[] _overlapResults = new Collider[32];
        private ThirdPersonLandMover _mover;
        private GameState _state;
        private int _comboIndex;
        private float _lastAttackTime = float.NegativeInfinity;
        private float _invulnerableUntil;
        private float _dodgeReadyTime;
        private float _dodgeEndTime;

        /// <summary>
        /// Gets whether the player is currently invulnerable from a dodge.
        /// </summary>
        public bool IsInvulnerable => Time.time < _invulnerableUntil;

        private void Awake()
        {
            _mover = GetComponent<ThirdPersonLandMover>();
            if (_mover == null)
            {
                Debug.LogError("PlayerCombat requires a ThirdPersonLandMover reference.", this);
                enabled = false;
                return;
            }

            _state = _mover.State;
        }

        private void Update()
        {
            if (_state == null)
            {
                return;
            }

            if (_comboIndex != 0 && Time.time - _lastAttackTime > comboResetSeconds)
            {
                _comboIndex = 0;
            }

            Keyboard keyboard = Keyboard.current;
            if (keyboard == null || _state.Health <= 0f)
            {
                return;
            }

            if (keyboard.qKey.wasPressedThisFrame)
            {
                TryDodge();
            }

            if (keyboard.jKey.wasPressedThisFrame)
            {
                PerformAttack();
            }
        }

        private void TryDodge()
        {
            if (Time.time < _dodgeReadyTime || _state.Energy < dodgeEnergyCost)
            {
                return;
            }

            _state.SetEnergy(_state.Energy - dodgeEnergyCost);
            Vector3 direction = _mover.GetDodgeDirection();
            _mover.StartDodge(direction, dodgeSpeed, dodgeDuration);
            _invulnerableUntil = Time.time + dodgeInvulnerabilitySeconds;
            _dodgeReadyTime = Time.time + dodgeCooldownSeconds;
            _dodgeEndTime = Time.time + dodgeDuration;
        }

        private void PerformAttack()
        {
            if (Time.time < _dodgeEndTime)
            {
                return;
            }

            WildMonster nearestMonster = FindNearestMonster(out float monsterDistanceSquared);
            DragonBoss nearestDragon = FindNearestDragon(out float dragonDistanceSquared);

            if (nearestDragon != null &&
                (nearestMonster == null || dragonDistanceSquared < monsterDistanceSquared))
            {
                nearestDragon.TakeDamage(DragonDamage);
                return;
            }

            float damage;
            switch (_comboIndex)
            {
                case 0:
                    damage = firstHitDamage;
                    break;
                case 1:
                    damage = secondHitDamage;
                    break;
                default:
                    damage = thirdHitDamage;
                    break;
            }

            _lastAttackTime = Time.time;
            _comboIndex = (_comboIndex + 1) % 3;

            if (nearestMonster != null)
            {
                nearestMonster.TakeDamage(damage);
            }
        }

        private WildMonster FindNearestMonster(out float nearestDistanceSquared)
        {
            int hitCount = Physics.OverlapSphereNonAlloc(
                transform.position,
                attackRange,
                _overlapResults);

            WildMonster nearestMonster = null;
            nearestDistanceSquared = attackRange * attackRange;

            for (int i = 0; i < hitCount; i++)
            {
                Collider hit = _overlapResults[i];
                if (hit == null)
                {
                    continue;
                }

                WildMonster monster = hit.GetComponent<WildMonster>();
                if (monster == null || monster.IsCaptured || monster.IsDead)
                {
                    continue;
                }

                float distanceSquared = (monster.transform.position - transform.position).sqrMagnitude;
                if (distanceSquared <= nearestDistanceSquared)
                {
                    nearestDistanceSquared = distanceSquared;
                    nearestMonster = monster;
                }
            }

            return nearestMonster;
        }

        private DragonBoss FindNearestDragon(out float nearestDistanceSquared)
        {
            int hitCount = Physics.OverlapSphereNonAlloc(
                transform.position,
                DragonInteractionRange,
                _overlapResults);

            DragonBoss nearestDragon = null;
            nearestDistanceSquared = DragonInteractionRange * DragonInteractionRange;

            for (int i = 0; i < hitCount; i++)
            {
                Collider hit = _overlapResults[i];
                if (hit == null)
                {
                    continue;
                }

                DragonBoss dragon = hit.GetComponent<DragonBoss>();
                if (dragon == null || dragon.Data == null || dragon.Data.IsDefeated)
                {
                    continue;
                }

                float distanceSquared = (dragon.transform.position - transform.position).sqrMagnitude;
                if (distanceSquared <= nearestDistanceSquared)
                {
                    nearestDistanceSquared = distanceSquared;
                    nearestDragon = dragon;
                }
            }

            return nearestDragon;
        }
    }
}
