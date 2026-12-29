using Civilization.Building;
using Civilization.Core;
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

        [Header("Horse capture")]
        [SerializeField, Range(0f, 1f)] private float horseCaptureHpThreshold = 0.35f;
        [SerializeField, Range(0f, 1f)] private float horseCaptureSuccessChance = 0.7f;

        private readonly Collider[] _overlapResults = new Collider[32];
        private readonly MonsterBag _bag = new();
        private ThirdPersonLandMover _mover;
        private GameState _state;
        private BuildManager _buildManager;
        private GameSaveManager _saveManager;

        /// <summary>
        /// Gets the captured monster bag.
        /// </summary>
        public MonsterBag Bag => _bag;

        private void Awake()
        {
            _mover = GetComponent<ThirdPersonLandMover>();
            _state = _mover != null ? _mover.State : null;
            _buildManager = GetComponent<BuildManager>();
            if (_buildManager == null)
            {
                _buildManager = FindAnyObjectByType<BuildManager>();
            }

            _saveManager = GetComponent<GameSaveManager>();
            if (_saveManager == null)
            {
                _saveManager = FindAnyObjectByType<GameSaveManager>();
            }
        }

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

            if (nearestMonster.Data != null && nearestMonster.Data.Species == MonsterSpecies.Horse)
            {
                CaptureHorse(nearestMonster);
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

        private void CaptureHorse(WildMonster horse)
        {
            if (_state == null || _buildManager == null)
            {
                Debug.LogError("Horse capture requires player state and BuildManager references.", this);
                return;
            }

            _state.EnsureInitialized();
            if (!_state.HasStable)
            {
                Civilization.UI.PlayerVitalsHud.ShowRefusedAction("Build a Stable first (G)");
                return;
            }

            int horseLimit = _buildManager.HorseLimit;
            int ownedCount = _state.OwnedHorses.Count;
            if (ownedCount >= horseLimit)
            {
                Civilization.UI.PlayerVitalsHud.ShowRefusedAction($"Horse limit reached ({ownedCount}/{horseLimit})");
                return;
            }

            float hpThreshold = Mathf.Clamp01(horseCaptureHpThreshold);
            if (!horse.IsHorseCapturable(hpThreshold))
            {
                Civilization.UI.PlayerVitalsHud.ShowRefusedAction(
                    $"Weaken the horse below {hpThreshold * 100f:0.#}% HP first");
                return;
            }

            if (!horse.TryCaptureHorse(hpThreshold, Mathf.Clamp01(horseCaptureSuccessChance)))
            {
                Civilization.UI.PlayerVitalsHud.ShowRefusedAction("Capture failed - the horse was lost");
                Debug.Log("Horse capture failed. The horse was lost.", this);
                return;
            }

            MonsterData wildData = horse.Data;
            _state.OwnedHorses.Add(new MonsterData
            {
                Id = wildData.Id,
                Species = MonsterSpecies.Horse,
                CurrentHp = wildData.CurrentHp,
                MaxHp = wildData.MaxHp,
                Position = _state.StablePosition,
                IsCaptured = true
            });
            _buildManager.RefreshStableHorseVisuals(_state);
            _saveManager?.SaveNow();
            Debug.Log($"Captured Horse {wildData.Id}. Owned horses: {_state.OwnedHorses.Count}/{horseLimit}.", this);
            Destroy(horse.gameObject);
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
