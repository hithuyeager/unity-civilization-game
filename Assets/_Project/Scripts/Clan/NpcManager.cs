using Civilization.Building;
using Civilization.Monsters;
using Civilization.Player;
using Civilization.UI;
using Civilization.World;
using System;
using System.Collections.Generic;
using UnityEngine;

namespace Civilization.Clan
{
    /// <summary>
    /// Tracks NPC simulation data and creates simple capsule placeholders.
    /// </summary>
    public sealed class NpcManager : MonoBehaviour
    {
        public const float NpcScale = 0.8f;
        private const float NpcCenterOffsetFromHouse = -0.45f;
        private const float GuardPostEpsilonSqr = 0.000001f;

        [Header("Gate guard behaviour")]
        [SerializeField, Min(0f)] private float guardDetectionRange = 10f;
        [SerializeField, Min(0f)] private float guardLeashRange = 15f;
        [SerializeField, Min(0f)] private float guardAttackRange = 2f;
        [SerializeField, Min(0f)] private float guardAttackDamage = 20f;
        [SerializeField, Min(0.01f)] private float guardAttackInterval = 1.5f;
        [SerializeField, Min(0f)] private float guardMoveSpeed = 2.5f;

        [Header("Guard duty health")]
        [SerializeField, Min(1f)] private float guardBaseMaxHp = 100f;
        [SerializeField, Min(0f)] private float guardHpBonusPerClanLevelAbove1 = 0.2f;

        private readonly List<NpcData> _npcs = new();
        private readonly List<GameObject> _npcObjects = new();
        private readonly Dictionary<string, GuardColliderState> _guardColliderStates =
            new(StringComparer.Ordinal);
        private readonly Dictionary<string, GuardState> _guardStates =
            new(StringComparer.Ordinal);

        private sealed class GuardColliderState
        {
            public Collider[] Colliders;
            public bool[] EnabledStates;
        }

        private sealed class GuardState
        {
            public NpcData Npc;
            public GameObject NpcObject;
            public Vector3 PostPosition;
            public Quaternion PostRotation;
            public WildMonster Target;
            public bool ReturningToPost;
            public float AttackCooldownRemaining;
            public float CurrentHp;
            public float MaxHp;
            public UnitHealthBar HealthBar;
        }

        private static readonly float[] GuardReturnAngles =
        {
            45f, -45f, 90f, -90f, 135f, -135f, 180f
        };

        private int _nextNpcId = 1;
        private LandPurchaseManager _landPurchaseManager;
        private BuildManager _buildManager;
        private PlayerInventory _playerInventory;
        private ThirdPersonLandMover _playerMover;
        private GameState _clanLevelState;
        private int _clanLevel = ClanCombatScaling.MinClanLevel;

        /// <summary>
        /// Raised when a friendly NPC visual has been created.
        /// </summary>
        public event System.Action<GameObject> NpcSpawned;

        /// <summary>
        /// Gets the NPC state records managed by this component.
        /// </summary>
        public IReadOnlyList<NpcData> Npcs => _npcs;

        /// <summary>
        /// Gets the visual objects for the managed NPCs.
        /// </summary>
        public IReadOnlyList<GameObject> NpcObjects => _npcObjects;

        /// <summary>
        /// Gets the number of living male NPCs.
        /// </summary>
        public int MaleNpcCount
        {
            get
            {
                int count = 0;
                for (int i = 0; i < _npcs.Count; i++)
                {
                    if (!_npcs[i].IsFemale)
                    {
                        count++;
                    }
                }
                return count;
            }
        }

        /// <summary>
        /// Gets whether NPCs have been unlocked by placing a house.
        /// </summary>
        public bool NpcsUnlocked { get; private set; }

        private void Awake()
        {
            _landPurchaseManager = FindAnyObjectByType<LandPurchaseManager>();
            _buildManager = GetComponent<BuildManager>();
            _playerMover = FindAnyObjectByType<ThirdPersonLandMover>();
            PlayerGatherer gatherer = GetComponent<PlayerGatherer>();
            if (gatherer != null)
            {
                _playerInventory = gatherer.Inventory;
            }
        }

        private void OnDestroy()
        {
            if (_clanLevelState != null)
            {
                _clanLevelState.ClanLevelChanged -= HandleClanLevelChanged;
                _clanLevelState = null;
            }
        }

        private void Update()
        {
            if (_guardStates.Count == 0)
            {
                return;
            }

            float deltaTime = Time.deltaTime;
            if (deltaTime <= 0f)
            {
                return;
            }

            WildMonster[] monsters = FindObjectsByType<WildMonster>(FindObjectsInactive.Exclude);
            foreach (GuardState guard in _guardStates.Values)
            {
                UpdateGuard(guard, monsters, deltaTime);
            }
        }

        private void UpdateGuard(GuardState guard, WildMonster[] monsters, float deltaTime)
        {
            if (!IsLivingGuard(guard))
            {
                return;
            }

            if (guard.AttackCooldownRemaining > 0f)
            {
                guard.AttackCooldownRemaining = Mathf.Max(0f, guard.AttackCooldownRemaining - deltaTime);
            }

            Vector3 currentPosition = guard.NpcObject.transform.position;
            currentPosition.y = guard.PostPosition.y;

            WildMonster target = guard.Target;
            if (target != null)
            {
                if (!IsLivingDog(target) ||
                    IsBeyondLeash(guard, target.transform.position) ||
                    IsPathBlocked(currentPosition, target.transform.position))
                {
                    BeginGuardReturn(guard);
                }
                else
                {
                    UpdateGuardChase(guard, currentPosition, target, deltaTime);
                    guard.Npc.Position = guard.NpcObject.transform.position;
                    return;
                }
            }

            if (guard.ReturningToPost)
            {
                UpdateGuardReturn(guard, currentPosition, deltaTime);
                guard.Npc.Position = guard.NpcObject.transform.position;
                return;
            }

            SnapGuardToPost(guard);
            WildMonster spotted = FindDogTarget(guard, monsters);
            if (spotted != null)
            {
                guard.Target = spotted;
                guard.ReturningToPost = false;
                guard.AttackCooldownRemaining = 0f;
            }
        }

        private void UpdateGuardChase(
            GuardState guard,
            Vector3 currentPosition,
            WildMonster target,
            float deltaTime)
        {
            Vector3 targetPosition = target.transform.position;
            FacePosition(guard.NpcObject, currentPosition, targetPosition);
            float distance = FlatDistance(currentPosition, targetPosition);
            if (distance <= guardAttackRange)
            {
                float attackDamage = ClanCombatScaling.ScaleDamage(guardAttackDamage, _clanLevel);
                if (guard.AttackCooldownRemaining <= 0f && attackDamage > 0f)
                {
                    target.TakeDamage(attackDamage);
                    guard.AttackCooldownRemaining = guardAttackInterval;
                    Debug.Log(
                        $"Gate guard attacked {target.Data.Species} for {attackDamage} damage.",
                        guard.NpcObject);
                    if (!IsLivingDog(target))
                    {
                        BeginGuardReturn(guard);
                    }
                }

                return;
            }

            float step = guardMoveSpeed * deltaTime;
            if (step <= 0f)
            {
                return;
            }

            Vector3 desired = Vector3.MoveTowards(currentPosition, targetPosition, step);
            desired.y = guard.PostPosition.y;
            desired = ClampToLeash(guard.PostPosition, desired);
            if (!CanGuardOccupy(currentPosition, desired))
            {
                return;
            }

            guard.NpcObject.transform.position = desired;
            FacePosition(guard.NpcObject, currentPosition, desired);
        }

        private void UpdateGuardReturn(GuardState guard, Vector3 currentPosition, float deltaTime)
        {
            Vector3 postPosition = guard.PostPosition;
            if (FlatDistance(currentPosition, postPosition) <= 0.001f)
            {
                SnapGuardToPost(guard);
                guard.ReturningToPost = false;
                return;
            }

            float step = guardMoveSpeed * deltaTime;
            if (step <= 0f)
            {
                return;
            }

            Vector3 nextPosition = MoveGuardTowardPost(guard, currentPosition, step);
            if ((nextPosition - currentPosition).sqrMagnitude <= 0.0000001f)
            {
                return;
            }

            guard.NpcObject.transform.position = nextPosition;
            FacePosition(guard.NpcObject, currentPosition, nextPosition);
            if (FlatDistance(nextPosition, postPosition) <= 0.001f)
            {
                SnapGuardToPost(guard);
                guard.ReturningToPost = false;
            }
        }

        private Vector3 MoveGuardTowardPost(GuardState guard, Vector3 currentPosition, float step)
        {
            Vector3 postPosition = guard.PostPosition;
            Vector3 direction = postPosition - currentPosition;
            direction.y = 0f;
            float distance = direction.magnitude;
            if (distance <= 0.0001f)
            {
                return currentPosition;
            }

            float stepLength = Mathf.Min(step, distance);
            Vector3 unit = direction / distance;
            Vector3 desired = currentPosition + unit * stepLength;
            desired.y = postPosition.y;
            desired = ClampToLeash(postPosition, desired);
            if (CanGuardOccupy(currentPosition, desired))
            {
                return desired;
            }

            for (int i = 0; i < GuardReturnAngles.Length; i++)
            {
                Vector3 rotated = Quaternion.Euler(0f, GuardReturnAngles[i], 0f) * unit;
                Vector3 candidate = currentPosition + rotated * stepLength;
                candidate.y = postPosition.y;
                candidate = ClampToLeash(postPosition, candidate);
                if (CanGuardOccupy(currentPosition, candidate))
                {
                    return candidate;
                }
            }

            return currentPosition;
        }

        private WildMonster FindDogTarget(GuardState guard, WildMonster[] monsters)
        {
            return FindNearestDogTarget(
                guard.PostPosition,
                guard.PostPosition,
                guardDetectionRange,
                monsters);
        }

        /// <summary>
        /// Finds the nearest living Dog within range of the center whose path from the wall-check origin is clear.
        /// </summary>
        public WildMonster FindNearestDogTarget(
            Vector3 rangeCenter,
            Vector3 wallCheckStart,
            float range,
            WildMonster[] monsters)
        {
            if (monsters == null)
            {
                return null;
            }

            float maxDistanceSq = Mathf.Max(0f, range) * Mathf.Max(0f, range);
            WildMonster bestTarget = null;
            float bestDistanceSq = float.PositiveInfinity;
            for (int i = 0; i < monsters.Length; i++)
            {
                WildMonster monster = monsters[i];
                if (!IsLivingDog(monster))
                {
                    continue;
                }

                Vector3 dogPosition = monster.transform.position;
                float deltaX = dogPosition.x - rangeCenter.x;
                float deltaZ = dogPosition.z - rangeCenter.z;
                float distanceSq = deltaX * deltaX + deltaZ * deltaZ;
                if (distanceSq > maxDistanceSq || distanceSq >= bestDistanceSq)
                {
                    continue;
                }

                if (IsPathBlocked(wallCheckStart, dogPosition))
                {
                    continue;
                }

                bestTarget = monster;
                bestDistanceSq = distanceSq;
            }

            return bestTarget;
        }

        /// <summary>
        /// Returns whether a living Dog is within range of the center and has a clear path from the wall-check origin.
        /// </summary>
        public bool IsDogTargetValid(
            WildMonster monster,
            Vector3 rangeCenter,
            Vector3 wallCheckStart,
            float range)
        {
            if (!IsLivingDog(monster))
            {
                return false;
            }

            Vector3 dogPosition = monster.transform.position;
            if (FlatDistance(rangeCenter, dogPosition) > Mathf.Max(0f, range))
            {
                return false;
            }

            return !IsPathBlocked(wallCheckStart, dogPosition);
        }

        private static bool IsLivingGuard(GuardState guard)
        {
            return guard != null &&
                   guard.Npc != null &&
                   guard.NpcObject != null;
        }

        /// <summary>
        /// Returns whether at least one stationed guard currently counts as living.
        /// </summary>
        public bool HasLivingGuard()
        {
            foreach (GuardState guard in _guardStates.Values)
            {
                if (IsLivingGuard(guard))
                {
                    return true;
                }
            }

            return false;
        }

        private bool IsLivingDog(WildMonster monster)
        {
            return monster != null &&
                   monster.Data != null &&
                   monster.Data.Species == MonsterSpecies.Dog &&
                   !monster.IsCaptured &&
                   !monster.IsDead;
        }

        private bool IsBeyondLeash(GuardState guard, Vector3 position)
        {
            return FlatDistance(guard.PostPosition, position) > guardLeashRange;
        }

        private bool IsPathBlocked(Vector3 from, Vector3 to)
        {
            if (_landPurchaseManager == null)
            {
                return false;
            }

            Vector3 start = from;
            Vector3 end = to;
            end.y = start.y;
            return _landPurchaseManager.IsMonsterBlockedByPerimeter(start, end);
        }

        private bool CanGuardOccupy(Vector3 from, Vector3 to)
        {
            if (_landPurchaseManager != null && _landPurchaseManager.TryGetOwnedHexAt(to, out _))
            {
                return false;
            }

            return !IsPathBlocked(from, to);
        }

        private Vector3 ClampToLeash(Vector3 postPosition, Vector3 position)
        {
            Vector3 offset = position - postPosition;
            offset.y = 0f;
            float distanceSq = offset.sqrMagnitude;
            float maxDistanceSq = guardLeashRange * guardLeashRange;
            if (distanceSq <= maxDistanceSq || distanceSq <= 0.000001f)
            {
                position.y = postPosition.y;
                return position;
            }

            float scale = guardLeashRange / Mathf.Sqrt(distanceSq);
            Vector3 clamped = postPosition + offset * scale;
            clamped.y = postPosition.y;
            return clamped;
        }

        private void SnapGuardToPost(GuardState guard)
        {
            guard.NpcObject.transform.SetPositionAndRotation(guard.PostPosition, guard.PostRotation);
            guard.Npc.Position = guard.PostPosition;
        }

        private static void FacePosition(GameObject npcObject, Vector3 from, Vector3 to)
        {
            Vector3 look = to - from;
            look.y = 0f;
            if (look.sqrMagnitude > 0.0001f)
            {
                npcObject.transform.rotation = Quaternion.LookRotation(look, Vector3.up);
            }
        }

        private static void BeginGuardReturn(GuardState guard)
        {
            guard.Target = null;
            guard.AttackCooldownRemaining = 0f;
            guard.ReturningToPost = true;
        }

        private static void CancelGuardState(GuardState guard)
        {
            guard.Target = null;
            guard.AttackCooldownRemaining = 0f;
            guard.ReturningToPost = false;
        }

        private static float FlatDistance(Vector3 first, Vector3 second)
        {
            float deltaX = first.x - second.x;
            float deltaZ = first.z - second.z;
            return Mathf.Sqrt(deltaX * deltaX + deltaZ * deltaZ);
        }

        /// <summary>
        /// Unlocks NPCs and creates two NPCs near the specified house.
        /// </summary>
        public string SpawnNpcsForHouse(Vector3 housePosition, ulong ownerId, string maleStableId = null)
        {
            // This manager is on WorldManager, so look up the player's components here.
            if (_buildManager == null)
            {
                _buildManager = FindAnyObjectByType<BuildManager>();
            }

            if (_playerInventory == null)
            {
                PlayerGatherer playerGatherer = FindAnyObjectByType<PlayerGatherer>();
                if (playerGatherer != null)
                {
                    _playerInventory = playerGatherer.Inventory;
                }
            }

            NpcsUnlocked = true;
            SpawnNpc(
                housePosition + new Vector3(-2.25f, NpcCenterOffsetFromHouse, 0f),
                ownerId,
                new Color(0.2f, 0.75f, 0.9f),
                true,
                housePosition,
                null);
            string resolvedMaleId = string.IsNullOrWhiteSpace(maleStableId)
                ? Guid.NewGuid().ToString("N")
                : maleStableId.Trim();
            SpawnNpc(
                housePosition + new Vector3(2.25f, NpcCenterOffsetFromHouse, 0f),
                ownerId,
                new Color(0.95f, 0.55f, 0.2f),
                false,
                housePosition,
                resolvedMaleId);

            Debug.Log($"NPCs unlocked. Total NPC count: {_npcs.Count}.", this);
            return resolvedMaleId;
        }

        private void SpawnNpc(
            Vector3 position,
            ulong ownerId,
            Color color,
            bool isFemale,
            Vector3 housePosition,
            string stableId)
        {
            GameObject npcObject = GameObject.CreatePrimitive(PrimitiveType.Capsule);
            npcObject.name = isFemale ? $"Female Gatherer {_nextNpcId}" : $"Male NPC {_nextNpcId}";
            npcObject.transform.SetPositionAndRotation(position, Quaternion.identity);
            npcObject.transform.localScale = Vector3.one * NpcScale;
            npcObject.GetComponent<Renderer>().material.color = color;

            if (isFemale)
            {
                NpcGatherer gatherer = npcObject.AddComponent<NpcGatherer>();
                gatherer.Initialize(housePosition, _landPurchaseManager, _buildManager, _playerInventory);
            }

            _npcs.Add(new NpcData
            {
                NpcId = _nextNpcId,
                StableId = stableId,
                Name = npcObject.name,
                Position = position,
                HomePosition = position,
                HomeRotation = Quaternion.identity,
                OwnerId = ownerId,
                CurrentJob = isFemale ? "Gathering Wood" : "Idle",
                IsFemale = isFemale
            });

            _npcObjects.Add(npcObject);
            NpcSpawned?.Invoke(npcObject);
            _nextNpcId++;
        }

        /// <summary>
        /// Finds an existing male NPC by its persistent stable ID.
        /// </summary>
        public bool TryGetMale(string stableId, out NpcData npc, out GameObject npcObject)
        {
            npc = null;
            npcObject = null;
            if (string.IsNullOrWhiteSpace(stableId))
            {
                return false;
            }

            string trimmedId = stableId.Trim();
            for (int i = 0; i < _npcs.Count && i < _npcObjects.Count; i++)
            {
                NpcData candidate = _npcs[i];
                if (candidate == null || candidate.IsFemale || candidate.StableId != trimmedId)
                {
                    continue;
                }

                npc = candidate;
                npcObject = _npcObjects[i];
                return npcObject != null;
            }

            return false;
        }

        /// <summary>
        /// Returns whether any stationed guard is currently holding the specified Dog target within its range and clear path.
        /// </summary>
        public bool IsGuardTargeting(WildMonster monster)
        {
            if (!IsLivingDog(monster))
            {
                return false;
            }

            foreach (GuardState guard in _guardStates.Values)
            {
                if (!IsLivingGuard(guard) || guard.Target != monster)
                {
                    continue;
                }

                Vector3 guardPosition = guard.NpcObject != null
                    ? guard.NpcObject.transform.position
                    : guard.PostPosition;
                Vector3 targetPosition = monster.transform.position;
                if (!IsBeyondLeash(guard, targetPosition) &&
                    !IsPathBlocked(guardPosition, targetPosition))
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// Invokes the visitor for each Dog currently held as a valid target by a stationed guard.
        /// </summary>
        public void ForEachGuardTarget(Action<WildMonster> visitor)
        {
            if (visitor == null)
            {
                return;
            }

            foreach (GuardState guard in _guardStates.Values)
            {
                if (!IsLivingGuard(guard))
                {
                    continue;
                }

                WildMonster target = guard.Target;
                if (!IsLivingDog(target))
                {
                    continue;
                }

                Vector3 guardPosition = guard.NpcObject != null
                    ? guard.NpcObject.transform.position
                    : guard.PostPosition;
                Vector3 targetPosition = target.transform.position;
                if (IsBeyondLeash(guard, targetPosition) ||
                    IsPathBlocked(guardPosition, targetPosition))
                {
                    continue;
                }

                visitor(target);
            }
        }

        private void EnsureClanLevelSubscription()
        {
            GameState state = _playerMover != null ? _playerMover.State : null;
            if (state == null || ReferenceEquals(state, _clanLevelState))
            {
                return;
            }

            if (_clanLevelState != null)
            {
                _clanLevelState.ClanLevelChanged -= HandleClanLevelChanged;
            }

            _clanLevelState = state;
            _clanLevel = state.ClanLevel;
            _clanLevelState.ClanLevelChanged += HandleClanLevelChanged;
        }

        private void HandleClanLevelChanged(int clanLevel)
        {
            _clanLevel = clanLevel;
            foreach (GuardState guard in _guardStates.Values)
            {
                RecalculateGuardMaxHp(guard);
            }
        }

        private float CalculateGuardMaxHp()
        {
            return ClanCombatScaling.ScaleDefenderHealth(
                guardBaseMaxHp,
                _clanLevel,
                guardHpBonusPerClanLevelAbove1);
        }

        private void EnsureGuardHealth(GuardState guard)
        {
            if (guard == null)
            {
                return;
            }

            if (guard.MaxHp <= 0f)
            {
                guard.MaxHp = CalculateGuardMaxHp();
                guard.CurrentHp = guard.MaxHp;
            }

            if (guard.HealthBar == null && guard.NpcObject != null)
            {
                guard.HealthBar = UnitHealthBar.Attach(guard.NpcObject, false, false, 0f);
            }

            if (guard.HealthBar != null)
            {
                guard.HealthBar.SetHealth(guard.CurrentHp, guard.MaxHp);
                guard.HealthBar.SetVisible(true);
            }
        }

        private void RecalculateGuardMaxHp(GuardState guard)
        {
            if (guard == null)
            {
                return;
            }

            float ratio = guard.MaxHp > 0f ? Mathf.Clamp01(guard.CurrentHp / guard.MaxHp) : 1f;
            guard.MaxHp = CalculateGuardMaxHp();
            guard.CurrentHp = Mathf.Clamp(ratio * guard.MaxHp, 0f, guard.MaxHp);
            if (guard.HealthBar != null)
            {
                guard.HealthBar.SetHealth(guard.CurrentHp, guard.MaxHp);
                guard.HealthBar.SetVisible(true);
            }
        }

        /// <summary>
        /// Moves a male NPC to its gate station and makes it non-blocking.
        /// </summary>
        public bool StationMale(string stableId, Vector3 position, Quaternion rotation)
        {
            if (!TryGetMale(stableId, out NpcData npc, out GameObject npcObject))
            {
                return false;
            }

            EnsureClanLevelSubscription();

            if (!_guardColliderStates.TryGetValue(stableId, out GuardColliderState colliderState))
            {
                Collider[] colliders = npcObject.GetComponentsInChildren<Collider>(true);
                var enabledStates = new bool[colliders.Length];
                for (int i = 0; i < colliders.Length; i++)
                {
                    enabledStates[i] = colliders[i] != null && colliders[i].enabled;
                    if (colliders[i] != null)
                    {
                        colliders[i].enabled = false;
                    }
                }

                _guardColliderStates.Add(stableId, new GuardColliderState
                {
                    Colliders = colliders,
                    EnabledStates = enabledStates
                });
            }

            if (_guardStates.TryGetValue(stableId, out GuardState guardState))
            {
                guardState.Npc = npc;
                guardState.NpcObject = npcObject;
                bool postChanged = (guardState.PostPosition - position).sqrMagnitude > GuardPostEpsilonSqr ||
                                   Quaternion.Angle(guardState.PostRotation, rotation) > 0.01f;
                if (postChanged)
                {
                    guardState.PostPosition = position;
                    guardState.PostRotation = rotation;
                    CancelGuardState(guardState);
                    npcObject.transform.SetPositionAndRotation(position, rotation);
                    npc.Position = position;
                }

                EnsureGuardHealth(guardState);
                npc.CurrentJob = "Guarding Gate";
                return true;
            }

            var newGuard = new GuardState
            {
                Npc = npc,
                NpcObject = npcObject,
                PostPosition = position,
                PostRotation = rotation
            };
            EnsureGuardHealth(newGuard);
            _guardStates.Add(stableId, newGuard);
            npcObject.transform.SetPositionAndRotation(position, rotation);
            npc.Position = position;
            npc.CurrentJob = "Guarding Gate";
            return true;
        }

        /// <summary>
        /// Returns a stationed male NPC to its original house position and collider state.
        /// </summary>
        public bool ReturnMaleHome(string stableId)
        {
            if (!TryGetMale(stableId, out NpcData npc, out GameObject npcObject))
            {
                return false;
            }

            if (_guardStates.TryGetValue(stableId, out GuardState guardState))
            {
                CancelGuardState(guardState);
                if (guardState.HealthBar != null)
                {
                    guardState.HealthBar.Dispose();
                }

                _guardStates.Remove(stableId);
            }

            if (_guardColliderStates.TryGetValue(stableId, out GuardColliderState colliderState))
            {
                for (int i = 0; i < colliderState.Colliders.Length; i++)
                {
                    Collider collider = colliderState.Colliders[i];
                    if (collider != null)
                    {
                        collider.enabled = colliderState.EnabledStates[i];
                    }
                }

                _guardColliderStates.Remove(stableId);
            }

            npcObject.transform.SetPositionAndRotation(npc.HomePosition, npc.HomeRotation);
            npc.Position = npc.HomePosition;
            npc.CurrentJob = "Idle";
            return true;
        }

        /// <summary>
        /// Removes existing NPC visuals and state records before rebuilding a save.
        /// </summary>
        public void ClearNpcs()
        {
            foreach (GuardState guard in _guardStates.Values)
            {
                if (guard.HealthBar != null)
                {
                    guard.HealthBar.Dispose();
                }
            }

            foreach (GameObject npcObject in _npcObjects)
            {
                if (npcObject != null)
                {
                    npcObject.SetActive(false);
                    Destroy(npcObject);
                }
            }

            _npcObjects.Clear();
            _npcs.Clear();
            _guardColliderStates.Clear();
            _guardStates.Clear();
            _nextNpcId = 1;
            NpcsUnlocked = false;
        }
    }
}