using System.Collections.Generic;
using Civilization.Core;
using Civilization.Player;
using Civilization.World;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Civilization.Monsters
{
    /// <summary>
    /// Schedules Dog raids after a Home exists and keeps active raid Dogs and timers in GameState.
    /// </summary>
    public sealed class DogRaidDirector : MonoBehaviour
    {
        [Header("Raid schedule (play time)")]
        [SerializeField, Min(1f)] private float graceSeconds = 1200f;
        [SerializeField, Min(1f)] private float intervalSeconds = 900f;
        [SerializeField, Min(0f)] private float warningSeconds = 60f;

        [Header("Raid composition")]
        [SerializeField, Min(1)] private int minDogs = 1;
        [SerializeField, Min(1)] private int maxDogs = 3;
        [SerializeField, Min(1f)] private float dogLeaveSeconds = 120f;

        [Header("Raid Dog")]
        [SerializeField, Min(0.1f)] private float dogMaxHp = 60f;
        [SerializeField, Min(0f)] private float dogAttackDamage = 10f;
        [SerializeField, Min(0.01f)] private float dogWindUpSeconds = 0.8f;
        [SerializeField, Min(0f)] private float dogAttackRange = 2.5f;
        [SerializeField, Min(0f)] private float dogAttackCooldownSeconds = 0.6f;
        [SerializeField, Min(0f)] private float dogChaseSpeedMultiplier = 1.8f;
        [SerializeField, Min(0.1f)] private float dogMoveSpeed = 4.5f;
        [SerializeField, Min(0f)] private float spawnDistanceOutsideWall = 4f;
        [SerializeField, Min(0f)] private float spawnPlanePadding = 2f;

        private readonly List<WildMonster> _raidDogs = new();
        private ThirdPersonLandMover _playerMover;
        private LandPurchaseManager _landPurchaseManager;
        private MonsterSpawner _monsterSpawner;
        private GameSaveManager _saveManager;
        private GameState _state;
        private bool _raidActive;

        /// <summary>
        /// Gets whether a raid is currently active.
        /// </summary>
        public bool IsRaidActive => _raidActive;

        /// <summary>
        /// Gets the number of tracked raid Dogs.
        /// </summary>
        public int RemainingRaidDogs => _raidDogs.Count;

        private void Awake()
        {
            _playerMover = FindAnyObjectByType<ThirdPersonLandMover>();
            _landPurchaseManager = GetComponent<LandPurchaseManager>();
            if (_landPurchaseManager == null)
            {
                _landPurchaseManager = FindAnyObjectByType<LandPurchaseManager>();
            }

            _monsterSpawner = FindAnyObjectByType<MonsterSpawner>();
            _saveManager = FindAnyObjectByType<GameSaveManager>();

            if (_playerMover == null)
            {
                Debug.LogError("DogRaidDirector requires a ThirdPersonLandMover in the scene.", this);
                enabled = false;
                return;
            }

            if (_landPurchaseManager == null)
            {
                Debug.LogError("DogRaidDirector requires a LandPurchaseManager in the scene.", this);
                enabled = false;
                return;
            }

            if (_monsterSpawner == null)
            {
                Debug.LogError("DogRaidDirector requires a MonsterSpawner in the scene.", this);
                enabled = false;
                return;
            }

            if (_saveManager == null)
            {
                Debug.LogError("DogRaidDirector requires a GameSaveManager in the scene.", this);
                enabled = false;
                return;
            }

            _state = _playerMover.State;
        }

        private void Update()
        {
            if (_state == null)
            {
                return;
            }

#if UNITY_EDITOR
            if (Keyboard.current != null && Keyboard.current.f5Key.wasPressedThisFrame)
            {
                if (_raidActive)
                {
                    Debug.Log("A Dog raid is already active.", this);
                }
                else
                {
                    StartRaid(true);
                }
            }
#endif

            if (_raidActive)
            {
                PruneRaidDogs();
                if (_raidDogs.Count == 0)
                {
                    EndRaid();
                }
                else
                {
                    SyncToState(_state);
                }

                return;
            }

            if (!_state.HasHome)
            {
                _state.RaidSecondsUntilNext = -1f;
                return;
            }

            if (_state.RaidSecondsUntilNext < 0f)
            {
                _state.RaidSecondsUntilNext = graceSeconds;
            }

            _state.RaidSecondsUntilNext = Mathf.Max(0f, _state.RaidSecondsUntilNext - Time.deltaTime);
            if (_state.RaidSecondsUntilNext <= 0f)
            {
                StartRaid(false);
            }
        }

        /// <summary>
        /// Starts the Home grace period when the Home is first placed.
        /// </summary>
        public void NotifyHomePlaced()
        {
            if (_state == null)
            {
                return;
            }

            _state.RaidSecondsUntilNext = graceSeconds;
            if (!_raidActive)
            {
                _state.RaidActive = false;
                _state.RaidDogs.Clear();
            }

            Debug.Log($"Home placed. First Dog raid in {graceSeconds:0} seconds of play time.", this);
        }

        /// <summary>
        /// Restores the raid timer and any surviving raid Dogs after a save is loaded.
        /// </summary>
        public void RestoreFromState(GameState state)
        {
            ClearRaidDogs();
            _raidActive = false;
            if (state == null)
            {
                return;
            }

            state.EnsureInitialized();
            bool hasSavedRaid = state.RaidActive && state.RaidDogs.Count > 0;
            if (hasSavedRaid && _monsterSpawner.TryGetPlayfieldBounds(out Bounds bounds))
            {
                float padding = Mathf.Max(0f, spawnPlanePadding);
                foreach (RaidDogState savedDog in state.RaidDogs)
                {
                    if (!IsFinite(savedDog.Position) ||
                        !IsFinite(savedDog.Hp) ||
                        !IsFinite(savedDog.MaxHp) ||
                        savedDog.Hp <= 0f ||
                        savedDog.MaxHp <= 0f)
                    {
                        continue;
                    }

                    Vector3 ground = savedDog.Position;
                    ground.y = bounds.max.y;
                    ground.x = Mathf.Clamp(ground.x, bounds.min.x + padding, bounds.max.x - padding);
                    ground.z = Mathf.Clamp(ground.z, bounds.min.z + padding, bounds.max.z - padding);
                    float leaveSeconds = savedDog.LeaveSecondsRemaining > 0f
                        ? Mathf.Min(savedDog.LeaveSecondsRemaining, dogLeaveSeconds)
                        : dogLeaveSeconds;
                    WildMonster dog = _monsterSpawner.SpawnRaidDog(
                        ground,
                        bounds,
                        dogMaxHp,
                        dogAttackDamage,
                        dogWindUpSeconds,
                        dogAttackRange,
                        dogAttackCooldownSeconds,
                        dogChaseSpeedMultiplier,
                        dogMoveSpeed,
                        leaveSeconds);
                    dog.SetCurrentHp(Mathf.Min(savedDog.Hp, dogMaxHp));
                    _raidDogs.Add(dog);
                }
            }

            if (_raidDogs.Count > 0)
            {
                _raidActive = true;
                state.RaidActive = true;
                SyncToState(state);
                return;
            }

            state.RaidActive = false;
            state.RaidDogs.Clear();
            if (!state.HasHome)
            {
                state.RaidSecondsUntilNext = -1f;
                return;
            }

            if (hasSavedRaid)
            {
                state.RaidSecondsUntilNext = intervalSeconds;
            }
            else if (state.RaidSecondsUntilNext < 0f)
            {
                state.RaidSecondsUntilNext = graceSeconds;
            }
            else
            {
                state.RaidSecondsUntilNext = Mathf.Max(0f, state.RaidSecondsUntilNext);
            }
        }

        /// <summary>
        /// Clears raid state when a new game starts.
        /// </summary>
        public void ResetForNewGame()
        {
            ClearRaidDogs();
            _raidActive = false;
            if (_state == null)
            {
                return;
            }

            _state.RaidActive = false;
            _state.RaidDogs.Clear();
            _state.RaidSecondsUntilNext = -1f;
        }

        /// <summary>
        /// Writes the current active raid Dogs into GameState just before saving.
        /// </summary>
        public void SyncToState(GameState state)
        {
            if (state == null)
            {
                return;
            }

            state.EnsureInitialized();
            state.RaidActive = _raidActive;
            state.RaidDogs.Clear();
            if (!_raidActive)
            {
                return;
            }

            for (int i = 0; i < _raidDogs.Count; i++)
            {
                WildMonster dog = _raidDogs[i];
                if (dog == null || dog.Data == null || dog.IsDead || dog.IsCaptured || dog.HasLeftRaid)
                {
                    continue;
                }

                state.RaidDogs.Add(new RaidDogState
                {
                    Position = dog.transform.position,
                    Hp = dog.Data.CurrentHp,
                    MaxHp = dog.Data.MaxHp,
                    LeaveSecondsRemaining = dog.RemainingLeaveSeconds
                });
            }
        }

        /// <summary>
        /// Reports the remaining warning time when a scheduled raid warning is showing.
        /// </summary>
        public bool TryGetWarningRemaining(out float seconds)
        {
            seconds = 0f;
            if (_state == null || _raidActive || !_state.HasHome)
            {
                return false;
            }

            if (_state.RaidSecondsUntilNext < 0f || _state.RaidSecondsUntilNext > warningSeconds)
            {
                return false;
            }

            seconds = _state.RaidSecondsUntilNext;
            return true;
        }

        private void StartRaid(bool isTest)
        {
            if (_raidActive || _state == null)
            {
                return;
            }

            if (!isTest && !_state.HasHome)
            {
                return;
            }

            if (!_monsterSpawner.TryGetPlayfieldBounds(out Bounds bounds))
            {
                Debug.LogWarning("Cannot start a Dog raid without Plane (1) bounds.", this);
                if (_state.HasHome)
                {
                    _state.RaidSecondsUntilNext = intervalSeconds;
                }

                return;
            }

            int low = Mathf.Max(1, Mathf.Min(minDogs, maxDogs));
            int high = Mathf.Max(low, maxDogs);
            int count = Random.Range(low, high + 1);
            float padding = Mathf.Max(0f, spawnPlanePadding);
            var spawned = new List<WildMonster>();

            for (int i = 0; i < count; i++)
            {
                Vector3 ground;
                if (_landPurchaseManager.TryGetRandomExposedEdge(out Vector3 midpoint, out Vector3 outward))
                {
                    ground = midpoint + outward * spawnDistanceOutsideWall;
                }
                else
                {
                    Vector2 direction = Random.insideUnitCircle.normalized;
                    ground = _playerMover.transform.position + new Vector3(direction.x, 0f, direction.y) * 12f;
                }

                ground.y = bounds.max.y;
                ground.x = Mathf.Clamp(ground.x, bounds.min.x + padding, bounds.max.x - padding);
                ground.z = Mathf.Clamp(ground.z, bounds.min.z + padding, bounds.max.z - padding);

                WildMonster dog = _monsterSpawner.SpawnRaidDog(
                    ground,
                    bounds,
                    dogMaxHp,
                    dogAttackDamage,
                    dogWindUpSeconds,
                    dogAttackRange,
                    dogAttackCooldownSeconds,
                    dogChaseSpeedMultiplier,
                    dogMoveSpeed,
                    dogLeaveSeconds);
                if (dog != null)
                {
                    spawned.Add(dog);
                }
            }

            if (spawned.Count == 0)
            {
                Debug.LogWarning("Dog raid failed to spawn any Dogs.", this);
                if (_state.HasHome)
                {
                    _state.RaidSecondsUntilNext = intervalSeconds;
                }

                return;
            }

            _raidDogs.AddRange(spawned);
            _raidActive = true;
            _state.RaidActive = true;
            SyncToState(_state);
            _saveManager?.SaveNow();
            Debug.Log($"Dog raid started with {spawned.Count} Dog(s){(isTest ? " (Editor test)" : "")}.", this);
        }

        private void EndRaid()
        {
            _raidDogs.Clear();
            _raidActive = false;
            if (_state != null)
            {
                _state.RaidActive = false;
                _state.RaidDogs.Clear();
                _state.RaidSecondsUntilNext = _state.HasHome ? intervalSeconds : -1f;
            }

            _saveManager?.SaveNow();
            Debug.Log("Dog raid ended.", this);
        }

        private void PruneRaidDogs()
        {
            for (int i = _raidDogs.Count - 1; i >= 0; i--)
            {
                WildMonster dog = _raidDogs[i];
                if (dog == null || dog.IsDead || dog.IsCaptured || dog.HasLeftRaid)
                {
                    _raidDogs.RemoveAt(i);
                }
            }
        }

        private void ClearRaidDogs()
        {
            WildMonster[] monsters = FindObjectsByType<WildMonster>(FindObjectsInactive.Include);
            for (int i = 0; i < monsters.Length; i++)
            {
                WildMonster monster = monsters[i];
                if (monster != null && monster.IsRaidDog)
                {
                    monster.gameObject.SetActive(false);
                    Destroy(monster.gameObject);
                }
            }

            _raidDogs.Clear();
        }

        private static bool IsFinite(float value)
        {
            return !float.IsNaN(value) && !float.IsInfinity(value);
        }

        private static bool IsFinite(Vector3 value)
        {
            return IsFinite(value.x) && IsFinite(value.y) && IsFinite(value.z);
        }
    }
}
