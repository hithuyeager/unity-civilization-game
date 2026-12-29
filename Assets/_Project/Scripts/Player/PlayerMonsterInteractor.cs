using Civilization.Monsters;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Civilization.Player
{
    /// <summary>
    /// Captures nearby weakened wild monsters using keyboard input.
    /// </summary>
    public sealed class PlayerMonsterInteractor : MonoBehaviour
    {
        private const float InteractionRange = 4f;

        private readonly Collider[] _overlapResults = new Collider[32];
        private readonly MonsterBag _bag = new();

        /// <summary>
        /// Gets the captured monster bag.
        /// </summary>
        public MonsterBag Bag => _bag;

        private void Update()
        {
            Keyboard keyboard = Keyboard.current;
            if (keyboard == null)
            {
                return;
            }

            if (keyboard.cKey.wasPressedThisFrame)
            {
                CaptureNearestMonster();
            }
        }

        private void CaptureNearestMonster()
        {
            WildMonster nearestMonster = FindNearestMonster(out _);
            if (nearestMonster == null || nearestMonster.IsDead)
            {
                return;
            }

            if (!nearestMonster.TryCapture())
            {
                Debug.Log("Monster is not weakened enough to capture.", this);
                return;
            }

            _bag.AddMonster(nearestMonster.Data);
            Destroy(nearestMonster.gameObject);
            _bag.LogBag();
        }

        private WildMonster FindNearestMonster(out float nearestDistanceSquared)
        {
            int hitCount = Physics.OverlapSphereNonAlloc(
                transform.position,
                InteractionRange,
                _overlapResults);

            WildMonster nearestMonster = null;
            nearestDistanceSquared = InteractionRange * InteractionRange;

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
    }
}
