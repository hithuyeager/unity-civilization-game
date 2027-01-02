using System;
using System.Collections.Generic;
using Civilization.DayNight;
using Civilization.Monsters;
using Civilization.World;
using Unity.Netcode;
using UnityEngine;

namespace Civilization.Net
{
    /// <summary>
    /// Server-only wild monster spawner for NetWorld. Spawns the same starting wild group as
    /// MonsterSpawner and relies on replicated NetworkObjects so late joiners see every monster.
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(NetworkObject))]
    public sealed class NetCombatSpawner : NetworkBehaviour
    {
        private const int MaxSpawnAttempts = 128;
        private const string GroundObjectName = "Plane (1)";
        private const float ForestSpawnInset = 0.7f;
        private const float HorseSpawnRetrySeconds = 5f;
        private const int MaxTestSpawnsAlive = 10;
        private const float TestSpawnDistance = 8f;
        private const int TestSpawnDog = 1;
        private const int TestSpawnBird = 2;
        private const int TestSpawnHorse = 3;
        private const int TestSpawnBoss = 4;
        private const int RaidRequiredClanLevel = 2;
        private const int RaidVampireCount = 3;
        private const float RaidSpawnRetrySeconds = 5f;
        private const float RaidSpawnDistanceMin = 14f;
        private const float RaidSpawnDistanceMax = 22f;
        private const float RaidSpawnDistanceStep = 2f;
        private const float RaidSpawnAlongOffset = 3f;
        private const float RaidSpawnMinimumSeparation = 2f;
        private const float RaidSpawnBuildingClearance = 4.5f;
        private const float RaidSpawnResourceClearance = 2.5f;
        private const float RaidSpawnPerimeterClearance = 1.5f;
        private const float RaidSpawnHeightOffset = 1f;
        private const float RaidVampireMaxHp = 60f;
        private const float RaidVampireMoveSpeed = 3.5f;
        private const float RaidVampireAttackDamage = 12f;
        private const float RaidVampireWallDamage = 15f;
        private const float RaidVampireAttackIntervalSeconds = 1f;
        private const float RaidVampireAttackRange = 2f;
        private const float RaidVampireBreachInsetDistance = 2.5f;

        private static readonly MonsterSpecies[] FallbackSpawnableSpecies =
        {
            MonsterSpecies.Bird,
            MonsterSpecies.Dog
        };

        [SerializeField] private bool enableSpawning = true;
        [SerializeField] private GameObject netWildMonsterPrefab;
        [SerializeField, Min(1)] private int wildMonsterCount = NetCombatRules.DefaultWildMonsterCount;
        [SerializeField, Min(0.01f)] private float maxHp = NetCombatRules.DefaultMaxHp;
        [SerializeField, Min(0f)] private float roamingRadius = NetCombatRules.DefaultRoamingRadius;
        [SerializeField, Min(0f)] private float minimumPlayerSpawnDistance =
            NetCombatRules.DefaultMinimumPlayerSpawnDistance;
        [SerializeField, Min(0f)] private float spawnBoundaryPadding = NetCombatRules.DefaultSpawnBoundaryPadding;
        [SerializeField] private MonsterDefinition[] monsterDefinitions = Array.Empty<MonsterDefinition>();

        [Header("Dog (wolf) combat fallback")]
        [SerializeField, Min(0f)] private float dogAttackDamage = NetCombatRules.DogAttackDamage;
        [SerializeField, Min(0.01f)] private float dogWindUpSeconds = NetCombatRules.DogWindUpSeconds;
        [SerializeField, Min(0f)] private float dogAttackRange = NetCombatRules.DogAttackRange;
        [SerializeField, Min(0f)] private float dogChaseRange = NetCombatRules.DogChaseRange;
        [SerializeField, Min(0f)] private float dogGiveUpRange = NetCombatRules.DogGiveUpRange;
        [SerializeField, Min(0f)] private float dogChaseSpeedMultiplier = NetCombatRules.DogChaseSpeedMultiplier;
        [SerializeField, Min(0f)] private float dogAttackCooldownSeconds = NetCombatRules.DogAttackCooldownSeconds;

        [Header("Horses")]
        [SerializeField, Min(0)] private int horseCount = 3;
        [SerializeField, Min(0f)] private float horseRespawnDelaySeconds = 60f;

        [Header("Bosses")]
        [SerializeField] private GameObject netBossPrefab;
        [SerializeField] private BossDefinition[] bossDefinitions = Array.Empty<BossDefinition>();

        [Header("Night Raid")]
        [SerializeField] private GameObject netVampirePrefab;

        private readonly List<float> _pendingHorseRespawns = new List<float>();
        private readonly List<NetWildMonster.WallSegment2D> _spawnWallSegments =
            new List<NetWildMonster.WallSegment2D>();
        private readonly Dictionary<string, NetWildMonster> _activeBosses =
            new Dictionary<string, NetWildMonster>(StringComparer.Ordinal);
        private readonly Dictionary<string, HexCoord> _activeBossSites =
            new Dictionary<string, HexCoord>(StringComparer.Ordinal);
        private readonly List<PendingBossRespawn> _pendingBossRespawns =
            new List<PendingBossRespawn>();
        private readonly List<NetWildMonster> _testSpawns = new List<NetWildMonster>();
        private readonly Dictionary<ulong, OwnerRaidState> _raidStates =
            new Dictionary<ulong, OwnerRaidState>();
        private readonly List<NightRaidSpawnCandidate> _raidSpawnCandidates =
            new List<NightRaidSpawnCandidate>();
        private readonly List<Vector3> _raidSelectedPositions = new List<Vector3>();
        private readonly List<PerimeterSegmentSnapshot> _raidOwnerSegments =
            new List<PerimeterSegmentSnapshot>();
        private readonly List<Vector3> _raidBuildingObstacles = new List<Vector3>();
        private readonly List<Vector3> _raidResourceObstacles = new List<Vector3>();
        private readonly List<string> _raidResourceObstacleNames = new List<string>();
        private int _raidFailExterior;
        private int _raidFailWalkable;
        private int _raidFailClear;
        private int _raidFailInsideMap;
        private bool _raidHasFirstCandidate;
        private Vector3 _raidFirstCandidatePosition;
        private string _raidFirstBlockingCollider;
        private NetDayNightManager _raidDayNightManager;
        private NetDayNightManager _subscribedRaidDayNightManager;
        private int _nextTestBossIndex;
        private HexGridManager _gridManager;
        private NetLandManager _landManager;
        private Bounds _planeBounds;
        private bool _hasPlaneBounds;
        private float _minX;
        private float _maxX;
        private float _minZ;
        private float _maxZ;
        private bool _waitingForForestLogged;

        private sealed class PendingBossRespawn
        {
            public string BossId;
            public BossDefinition Definition;
            public float RemainingSeconds;
        }

        private sealed class OwnerRaidState
        {
            public OwnerRaidState(ulong ownerId, NightRaidSession session)
            {
                OwnerId = ownerId;
                Session = session;
            }

            public ulong OwnerId { get; }
            public NightRaidSession Session { get; }
            public List<NetVampireRaider> Vampires { get; } = new List<NetVampireRaider>();
        }

        private readonly struct ResolvedMonster
        {
            public ResolvedMonster(
                MonsterSpecies species,
                float maxHp,
                float roamingRadius,
                float attackDamage,
                float windUpSeconds,
                float attackRange,
                float chaseRange,
                float giveUpRange,
                float chaseSpeedMultiplier,
                float attackCooldownSeconds)
            {
                Species = species;
                MaxHp = maxHp;
                RoamingRadius = roamingRadius;
                AttackDamage = attackDamage;
                WindUpSeconds = windUpSeconds;
                AttackRange = attackRange;
                ChaseRange = chaseRange;
                GiveUpRange = giveUpRange;
                ChaseSpeedMultiplier = chaseSpeedMultiplier;
                AttackCooldownSeconds = attackCooldownSeconds;
            }

            public MonsterSpecies Species { get; }
            public float MaxHp { get; }
            public float RoamingRadius { get; }
            public float AttackDamage { get; }
            public float WindUpSeconds { get; }
            public float AttackRange { get; }
            public float ChaseRange { get; }
            public float GiveUpRange { get; }
            public float ChaseSpeedMultiplier { get; }
            public float AttackCooldownSeconds { get; }
        }

        private void Update()
        {
            if (!IsServer || !IsSpawned)
            {
                return;
            }

            if (enableSpawning)
            {
                UpdateHorseRespawns();
                UpdateBossRespawns();
            }

            UpdateNightRaid(Time.deltaTime);
        }

        public override void OnNetworkDespawn()
        {
            UnwireRaidDayNightEvents();
            CleanupAllRaidVampires();
            _raidStates.Clear();
            _pendingHorseRespawns.Clear();
            _pendingBossRespawns.Clear();
            _testSpawns.Clear();
            _nextTestBossIndex = 0;
            foreach (KeyValuePair<string, NetWildMonster> entry in _activeBosses)
            {
                if (entry.Value != null)
                {
                    entry.Value.Defeated -= HandleBossDefeated;
                }
            }

            _activeBosses.Clear();
            _activeBossSites.Clear();
        }

        public override void OnNetworkSpawn()
        {
            if (!IsServer)
            {
                return;
            }

            NetworkManager manager = NetworkManager.Singleton;
            if (manager == null || !manager.IsListening || !manager.IsServer || manager.ShutdownInProgress)
            {
                return;
            }

            _gridManager = FindAnyObjectByType<HexGridManager>();
            _landManager = FindAnyObjectByType<NetLandManager>();
            WireRaidDayNightEvents();

            if (!enableSpawning)
            {
                return;
            }

            if (TryValidateWildMonsterPrefab(manager) &&
                TryCachePlaneBounds(out Bounds planeBounds, out float minX, out float maxX,
                    out float minZ, out float maxZ))
            {
                _planeBounds = planeBounds;
                _hasPlaneBounds = true;
                _minX = minX;
                _maxX = maxX;
                _minZ = minZ;
                _maxZ = maxZ;

                SpawnInitialWildMonsters(planeBounds, minX, maxX, minZ, maxZ);

                if (_gridManager == null)
                {
                    Debug.LogError("[NetCombatSpawner] Requires a HexGridManager to spawn horses in Forest.", this);
                }
                else
                {
                    int initialHorses = ResolveHorsePopulationCount();
                    for (int i = 0; i < initialHorses; i++)
                    {
                        _pendingHorseRespawns.Add(Time.time);
                    }
                }
            }

            SpawnInitialBosses();
        }

        public override void OnDestroy()
        {
            UnwireRaidDayNightEvents();
            base.OnDestroy();
        }

        public void ServerTestSpawn(int spawnKind, Transform requester)
        {
            if (!IsServer || !IsSpawned || requester == null)
            {
                return;
            }

            NetworkManager manager = NetworkManager.Singleton;
            if (manager == null || !manager.IsHost)
            {
                return;
            }

            PruneTestSpawns();
            if (_testSpawns.Count >= MaxTestSpawnsAlive)
            {
                return;
            }

            if (!_hasPlaneBounds)
            {
                if (!TryCachePlaneBounds(
                        out Bounds planeBounds,
                        out float minX,
                        out float maxX,
                        out float minZ,
                        out float maxZ))
                {
                    return;
                }

                _planeBounds = planeBounds;
                _hasPlaneBounds = true;
                _minX = minX;
                _maxX = maxX;
                _minZ = minZ;
                _maxZ = maxZ;
            }

            Vector3 forward = requester.forward;
            forward.y = 0f;
            if (forward.sqrMagnitude < 0.0001f)
            {
                forward = Vector3.forward;
            }
            else
            {
                forward.Normalize();
            }

            Vector3 target = requester.position + forward * TestSpawnDistance;
            Vector3 spawnPosition = new Vector3(
                Mathf.Clamp(target.x, _minX, _maxX),
                _planeBounds.max.y,
                Mathf.Clamp(target.z, _minZ, _maxZ));

            if (spawnKind >= TestSpawnDog && spawnKind <= TestSpawnHorse)
            {
                if (!TryValidateWildMonsterPrefab(manager))
                {
                    return;
                }

                MonsterSpecies species = spawnKind == TestSpawnDog
                    ? MonsterSpecies.Dog
                    : spawnKind == TestSpawnBird
                        ? MonsterSpecies.Bird
                        : MonsterSpecies.Horse;
                ResolvedMonster config = ResolveMonster(species);
                spawnPosition.y += NetCombatRules.GetHeightOffset(species);
                NetWildMonster monster = SpawnMonster(config, spawnPosition, _planeBounds);
                if (monster != null)
                {
                    _testSpawns.Add(monster);
                }

                return;
            }

            if (spawnKind == TestSpawnBoss)
            {
                BossDefinition definition = GetNextTestBossDefinition();
                if (definition == null)
                {
                    return;
                }

                spawnPosition.y += NetCombatRules.GetHeightOffset(MonsterSpecies.Dog);
                NetWildMonster boss = SpawnBossInstance(
                    definition,
                    definition.Id.Trim(),
                    spawnPosition,
                    default,
                    false,
                    true);
                if (boss != null)
                {
                    _testSpawns.Add(boss);
                }
            }
        }

        public void ServerStartTestNightRaid(ulong ownerId)
        {
            if (!IsServer || !IsSpawned)
            {
                return;
            }

            NetworkManager manager = NetworkManager.Singleton;
            if (manager == null || !manager.IsHost)
            {
                return;
            }

            if (!NetButtons.TryGetServerOwnerKeyForClient(manager.LocalClientId, out ulong hostOwnerKey) ||
                hostOwnerKey != ownerId)
            {
                return;
            }

            if (_gridManager == null)
            {
                _gridManager = FindAnyObjectByType<HexGridManager>();
            }

            if (_landManager == null)
            {
                _landManager = FindAnyObjectByType<NetLandManager>();
            }

            if (_gridManager == null || _landManager == null)
            {
                Debug.LogWarning("[NetCombatSpawner] Test night raid failed: missing grid or land manager.", this);
                return;
            }

            if (!NetBuilder.TryGetServerHomePlacement(ownerId, out _, out _, out _))
            {
                Debug.LogWarning("[NetCombatSpawner] Test night raid failed: host has no Home.", this);
                return;
            }

            if (CountIntactRaidSegments(ownerId) <= 0)
            {
                Debug.LogWarning("[NetCombatSpawner] Test night raid failed: host has no intact perimeter.", this);
                return;
            }

            ResetRaidForOwner(ownerId);
            var state = new OwnerRaidState(
                ownerId,
                new NightRaidSession(new NightRaidSettings(
                    1,
                    RaidVampireCount,
                    RaidSpawnRetrySeconds)));
            _raidStates[ownerId] = state;
            state.Session.BeginNight(true);
            AttemptSpawnRaidForOwner(state);
        }

        private void WireRaidDayNightEvents()
        {
            if (_raidDayNightManager == null)
            {
                _raidDayNightManager = FindAnyObjectByType<NetDayNightManager>();
            }

            if (_raidDayNightManager == null ||
                _subscribedRaidDayNightManager == _raidDayNightManager)
            {
                return;
            }

            UnwireRaidDayNightEvents();
            _subscribedRaidDayNightManager = _raidDayNightManager;
            _subscribedRaidDayNightManager.NightStarted += HandleNightStarted;
            _subscribedRaidDayNightManager.DayStarted += HandleDayStarted;
        }

        private void UnwireRaidDayNightEvents()
        {
            if (_subscribedRaidDayNightManager != null)
            {
                _subscribedRaidDayNightManager.NightStarted -= HandleNightStarted;
                _subscribedRaidDayNightManager.DayStarted -= HandleDayStarted;
                _subscribedRaidDayNightManager = null;
            }
        }

        private void HandleNightStarted()
        {
            if (!IsServer || !IsSpawned)
            {
                return;
            }

            CleanupAllRaidVampires();
            StartNightRaidForEligiblePlayers();
        }

        private void HandleDayStarted()
        {
            if (!IsServer || !IsSpawned)
            {
                return;
            }

            CleanupAllRaidVampires();
        }

        private void StartNightRaidForEligiblePlayers()
        {
            if (_gridManager == null)
            {
                _gridManager = FindAnyObjectByType<HexGridManager>();
            }

            if (_landManager == null)
            {
                _landManager = FindAnyObjectByType<NetLandManager>();
            }

            if (_gridManager == null || _landManager == null)
            {
                return;
            }

            var seenOwners = new HashSet<ulong>();
            NetLandPlayer[] players = FindObjectsByType<NetLandPlayer>(FindObjectsInactive.Exclude);
            for (int i = 0; i < players.Length; i++)
            {
                NetLandPlayer player = players[i];
                if (player == null || !player.IsSpawned)
                {
                    continue;
                }

                ulong ownerId = NetPlayerIdentity.ResolveOwnerKey(player);
                if (!seenOwners.Add(ownerId))
                {
                    continue;
                }

                if (!NetBuilder.TryGetServerHomePlacement(ownerId, out _, out _, out _))
                {
                    continue;
                }

                int clanLevel = player.ServerGetClanLevel();
                int intactSegments = CountIntactRaidSegments(ownerId);
                if (!NightRaidRules.IsEligible(
                        clanLevel,
                        true,
                        intactSegments,
                        RaidRequiredClanLevel))
                {
                    continue;
                }

                var state = new OwnerRaidState(
                    ownerId,
                    new NightRaidSession(new NightRaidSettings(
                        RaidRequiredClanLevel,
                        RaidVampireCount,
                        RaidSpawnRetrySeconds)));
                _raidStates[ownerId] = state;
                if (state.Session.BeginNight(true))
                {
                    AttemptSpawnRaidForOwner(state);
                }
            }
        }

        private void UpdateNightRaid(float deltaTime)
        {
            if (_subscribedRaidDayNightManager == null)
            {
                WireRaidDayNightEvents();
            }

            if (_raidStates.Count == 0 ||
                float.IsNaN(deltaTime) ||
                float.IsInfinity(deltaTime) ||
                deltaTime <= 0f)
            {
                return;
            }

            foreach (OwnerRaidState state in _raidStates.Values)
            {
                PruneRaidVampires(state);
                if (state.Session.Tick(deltaTime))
                {
                    AttemptSpawnRaidForOwner(state);
                }
            }
        }

        private void ResetRaidForOwner(ulong ownerId)
        {
            if (!_raidStates.TryGetValue(ownerId, out OwnerRaidState state))
            {
                return;
            }

            state.Session.Reset();
            DespawnRaidVampires(state.Vampires);
            _raidStates.Remove(ownerId);
        }

        private void AttemptSpawnRaidForOwner(OwnerRaidState state)
        {
            if (state == null || state.Session == null || !state.Session.IsPending)
            {
                return;
            }

            NetworkManager manager = NetworkManager.Singleton;
            if (!TryValidateVampirePrefab(manager))
            {
                state.Session.NotifySpawnMissed();
                return;
            }

            if (_gridManager == null || _landManager == null)
            {
                state.Session.NotifySpawnMissed();
                return;
            }

            BuildRaidSpawnCandidates(state.OwnerId);
            _raidSelectedPositions.Clear();
            bool selected = NightRaidSpawnSelector.TrySelect(
                _raidSpawnCandidates,
                state.Session.Settings.VampireCount,
                RaidSpawnMinimumSeparation,
                _raidSelectedPositions);
            if (!selected)
            {
                bool hasHome = NetBuilder.TryGetServerHomePlacement(
                    state.OwnerId,
                    out var homeOut1,
                    out var homeOut2,
                    out var homeOut3);
                bool hasGate = _landManager.TryGetGateKey(state.OwnerId, out WallEdgeKey gateKey);
                Vector3 gatePosition = Vector3.zero;
                if (hasGate && _gridManager != null)
                {
                    TerritoryGeometry.GetHexEdgeGeometry(
                        _gridManager.HexToWorld(gateKey.Hex),
                        _gridManager.HexRadius,
                        gateKey.EdgeIndex,
                        out _,
                        out _,
                        out gatePosition,
                        out _);
                }

                Vector3 firstCandidatePosition = _raidHasFirstCandidate
                    ? _raidFirstCandidatePosition
                    : Vector3.zero;
                string blocker = string.IsNullOrEmpty(_raidFirstBlockingCollider)
                    ? "none"
                    : _raidFirstBlockingCollider;
                Debug.LogWarning(
                    $"[NetCombatSpawner] Night raid spawn failed for player {state.OwnerId}: " +
                    $"{_raidSpawnCandidates.Count} spawn candidate(s); " +
                    $"failed exterior={_raidFailExterior}, walkable={_raidFailWalkable}, " +
                    $"clear={_raidFailClear}, insideMap={_raidFailInsideMap}; " +
                    $"Home={(hasHome ? $"{homeOut1}, {homeOut2}, {homeOut3}" : "missing")}; " +
                    $"Gate={(hasGate ? gatePosition.ToString() : "missing")}; " +
                    $"FirstCandidate={firstCandidatePosition}; FirstBlocker={blocker}.",
                    this);
                state.Session.NotifySpawnMissed();
                return;
            }

            var created = new List<NetVampireRaider>(_raidSelectedPositions.Count);
            try
            {
                float groundY = HexGridManager.RegionGroundY;
                for (int i = 0; i < _raidSelectedPositions.Count; i++)
                {
                    Vector3 spawnPosition = _raidSelectedPositions[i];
                    GameObject vampireObject = Instantiate(
                        netVampirePrefab,
                        new Vector3(
                            spawnPosition.x,
                            groundY + RaidSpawnHeightOffset,
                            spawnPosition.z),
                        Quaternion.identity);
                    vampireObject.name = "NetVampire";
                    NetworkObject networkObject = vampireObject.GetComponent<NetworkObject>();
                    NetVampireRaider raider = vampireObject.GetComponent<NetVampireRaider>();
                    if (networkObject == null || raider == null)
                    {
                        Destroy(vampireObject);
                        break;
                    }

                    raider.Configure(
                        RaidVampireMaxHp,
                        RaidVampireMoveSpeed,
                        RaidVampireAttackDamage,
                        RaidVampireWallDamage,
                        RaidVampireAttackIntervalSeconds,
                        RaidVampireAttackRange,
                        RaidVampireBreachInsetDistance,
                        state.OwnerId,
                        _landManager);
                    created.Add(raider);
                    networkObject.Spawn();
                }
            }
            catch (Exception exception)
            {
                Debug.LogException(exception, this);
                DespawnRaidVampires(created);
            }

            if (!NightRaidRules.CanCommitSpawn(created.Count, state.Session.Settings.VampireCount) ||
                !state.Session.NotifySpawnCommitted(created.Count))
            {
                DespawnRaidVampires(created);
                state.Session.NotifySpawnMissed();
                return;
            }

            state.Vampires.AddRange(created);
        }

        private void BuildRaidSpawnCandidates(ulong ownerId)
        {
            _raidSpawnCandidates.Clear();
            _raidOwnerSegments.Clear();
            _raidBuildingObstacles.Clear();
            _raidResourceObstacles.Clear();
            _raidResourceObstacleNames.Clear();
            _raidFailExterior = 0;
            _raidFailWalkable = 0;
            _raidFailClear = 0;
            _raidFailInsideMap = 0;
            _raidHasFirstCandidate = false;
            _raidFirstCandidatePosition = Vector3.zero;
            _raidFirstBlockingCollider = null;
            if (_gridManager == null || _landManager == null)
            {
                return;
            }

            HashSet<HexCoord> outsideHexes =
                LandPurchaseRules.FindOutsideHexes(_gridManager.Tiles, _gridManager.NeighborDirections);
            BuildOwnerPerimeterSegments(ownerId, outsideHexes, _raidOwnerSegments);
            _raidOwnerSegments.Sort((first, second) =>
                NightRaidTargeting.CompareWallKeys(first.Key, second.Key));

            NetBuilder.CopyServerBuildingPositions(_raidBuildingObstacles);

            ResourceNode[] resourceNodes = FindObjectsByType<ResourceNode>(FindObjectsInactive.Exclude);
            for (int i = 0; i < resourceNodes.Length; i++)
            {
                ResourceNode node = resourceNodes[i];
                if (node != null)
                {
                    _raidResourceObstacles.Add(node.transform.position);
                    _raidResourceObstacleNames.Add(node.name);
                }
            }

            for (int segmentIndex = 0; segmentIndex < _raidOwnerSegments.Count; segmentIndex++)
            {
                PerimeterSegmentSnapshot segment = _raidOwnerSegments[segmentIndex];
                if (!segment.IsIntact)
                {
                    continue;
                }

                Vector3 outward = segment.Outward;
                outward.y = 0f;
                if (outward.sqrMagnitude <= 0.0001f)
                {
                    continue;
                }

                outward.Normalize();
                Vector3 tangent = new Vector3(-outward.z, 0f, outward.x);
                int stepGuard = 0;
                for (float distance = RaidSpawnDistanceMin;
                     distance <= RaidSpawnDistanceMax + 0.0001f && stepGuard < 256;
                     distance += RaidSpawnDistanceStep, stepGuard++)
                {
                    ConsiderRaidSpawnPosition(
                        segment.Midpoint + outward * distance,
                        ownerId,
                        outsideHexes);
                    if (RaidSpawnAlongOffset > 0f)
                    {
                        ConsiderRaidSpawnPosition(
                            segment.Midpoint + outward * distance + tangent * RaidSpawnAlongOffset,
                            ownerId,
                            outsideHexes);
                        ConsiderRaidSpawnPosition(
                            segment.Midpoint + outward * distance - tangent * RaidSpawnAlongOffset,
                            ownerId,
                            outsideHexes);
                    }
                }
            }
        }

        private void BuildOwnerPerimeterSegments(
            ulong ownerId,
            HashSet<HexCoord> outsideHexes,
            List<PerimeterSegmentSnapshot> segments)
        {
            segments.Clear();
            if (_gridManager == null || _landManager == null || outsideHexes == null)
            {
                return;
            }

            var exposedKeys = new List<WallEdgeKey>();
            var validGateKeys = new HashSet<WallEdgeKey>();
            NetLandWallRules.BuildOwnerPerimeter(
                _gridManager.Tiles,
                _gridManager.NeighborDirections,
                ownerId,
                outsideHexes,
                exposedKeys,
                validGateKeys);
            bool hasGate = _landManager.TryGetGateKey(ownerId, out WallEdgeKey gateKey);
            for (int i = 0; i < exposedKeys.Count; i++)
            {
                WallEdgeKey key = exposedKeys[i];
                bool isGate = hasGate && key.Equals(gateKey);
                float hp = _landManager.TryGetWallHp(ownerId, key, out float storedHp)
                    ? storedHp
                    : 1f;
                TerritoryGeometry.GetHexEdgeGeometry(
                    _gridManager.HexToWorld(key.Hex),
                    _gridManager.HexRadius,
                    key.EdgeIndex,
                    out Vector3 start,
                    out Vector3 end,
                    out Vector3 midpoint,
                    out Vector3 outward);
                segments.Add(new PerimeterSegmentSnapshot(
                    key,
                    isGate,
                    hp,
                    hp,
                    start,
                    end,
                    midpoint,
                    outward));
            }
        }

        private int CountIntactRaidSegments(ulong ownerId)
        {
            if (_gridManager == null || _landManager == null)
            {
                return 0;
            }

            HashSet<HexCoord> outsideHexes =
                LandPurchaseRules.FindOutsideHexes(_gridManager.Tiles, _gridManager.NeighborDirections);
            _raidOwnerSegments.Clear();
            BuildOwnerPerimeterSegments(ownerId, outsideHexes, _raidOwnerSegments);
            int count = 0;
            for (int i = 0; i < _raidOwnerSegments.Count; i++)
            {
                if (_raidOwnerSegments[i].IsIntact)
                {
                    count++;
                }
            }

            return count;
        }

        private void ConsiderRaidSpawnPosition(
            Vector3 position,
            ulong ownerId,
            HashSet<HexCoord> outsideHexes)
        {
            bool isFinite = IsFinite(position);
            bool isInsideMap = false;
            bool isWalkable = false;
            bool isExterior = false;
            if (isFinite && _gridManager != null)
            {
                HexCoord coord = _gridManager.WorldToHex(position);
                if (_gridManager.Tiles.TryGetValue(coord, out HexTileData tile))
                {
                    isInsideMap = true;
                    isWalkable = tile.Biome != BiomeType.RiverLake;
                    isExterior = !tile.IsOwned &&
                                 outsideHexes != null &&
                                 outsideHexes.Contains(coord);
                }
            }

            if (!isInsideMap)
            {
                _raidFailInsideMap++;
            }

            if (!isWalkable)
            {
                _raidFailWalkable++;
            }

            if (!isExterior)
            {
                _raidFailExterior++;
            }

            bool isClear = isFinite && IsRaidPointClearOfObstacles(position);
            if (!isClear)
            {
                _raidFailClear++;
            }

            Vector3 candidatePosition = new Vector3(position.x, 0f, position.z);
            if (!_raidHasFirstCandidate)
            {
                _raidHasFirstCandidate = true;
                _raidFirstCandidatePosition = candidatePosition;
            }
            _raidSpawnCandidates.Add(new NightRaidSpawnCandidate(
                candidatePosition,
                isExterior,
                isWalkable,
                isClear,
                isInsideMap));
        }

        private bool IsRaidPointClearOfObstacles(Vector3 position)
        {
            for (int i = 0; i < _raidBuildingObstacles.Count; i++)
            {
                if (NightRaidTargeting.FlatDistance(position, _raidBuildingObstacles[i]) <
                    RaidSpawnBuildingClearance)
                {
                    if (string.IsNullOrEmpty(_raidFirstBlockingCollider))
                    {
                        _raidFirstBlockingCollider =
                            $"Building@{_raidBuildingObstacles[i]}";
                    }

                    return false;
                }
            }

            for (int i = 0; i < _raidResourceObstacles.Count; i++)
            {
                if (NightRaidTargeting.FlatDistance(position, _raidResourceObstacles[i]) <
                    RaidSpawnResourceClearance)
                {
                    if (string.IsNullOrEmpty(_raidFirstBlockingCollider))
                    {
                        string resourceName = i < _raidResourceObstacleNames.Count
                            ? _raidResourceObstacleNames[i]
                            : "Resource";
                        _raidFirstBlockingCollider =
                            $"{resourceName}@{_raidResourceObstacles[i]}";
                    }

                    return false;
                }
            }

            for (int i = 0; i < _raidOwnerSegments.Count; i++)
            {
                PerimeterSegmentSnapshot segment = _raidOwnerSegments[i];
                if (!segment.IsIntact)
                {
                    continue;
                }

                Vector3 closest = NightRaidTargeting.ClosestPointOnSegmentXZ(
                    position,
                    segment.Start,
                    segment.End);
                if (NightRaidTargeting.FlatDistance(position, closest) <
                    RaidSpawnPerimeterClearance)
                {
                    if (string.IsNullOrEmpty(_raidFirstBlockingCollider))
                    {
                        _raidFirstBlockingCollider =
                            $"Wall@{segment.Key} ({(segment.IsGate ? "gate" : "wall")})";
                    }

                    return false;
                }
            }

            return true;
        }

        private void PruneRaidVampires(OwnerRaidState state)
        {
            for (int i = state.Vampires.Count - 1; i >= 0; i--)
            {
                NetVampireRaider raider = state.Vampires[i];
                if (raider == null || !raider.IsSpawned || !raider.IsAlive)
                {
                    state.Vampires.RemoveAt(i);
                }
            }
        }

        private void CleanupAllRaidVampires()
        {
            foreach (OwnerRaidState state in _raidStates.Values)
            {
                if (state == null)
                {
                    continue;
                }

                state.Session?.Reset();
                DespawnRaidVampires(state.Vampires);
            }

            _raidStates.Clear();
        }

        private static void DespawnRaidVampires(List<NetVampireRaider> vampires)
        {
            if (vampires == null)
            {
                return;
            }

            for (int i = 0; i < vampires.Count; i++)
            {
                NetVampireRaider raider = vampires[i];
                if (raider == null)
                {
                    continue;
                }

                NetworkObject networkObject = raider.NetworkObject;
                if (networkObject != null && networkObject.IsSpawned)
                {
                    networkObject.Despawn(true);
                }
                else if (raider.gameObject != null)
                {
                    Destroy(raider.gameObject);
                }
            }

            vampires.Clear();
        }

        private bool TryValidateVampirePrefab(NetworkManager manager)
        {
            if (netVampirePrefab == null)
            {
                Debug.LogError(
                    "[NetCombatSpawner] NetVampire prefab is missing. Run Tools/Setup Net Vampires.",
                    this);
                return false;
            }

            if (netVampirePrefab.GetComponent<NetworkObject>() == null ||
                netVampirePrefab.GetComponent<NetVampireRaider>() == null)
            {
                Debug.LogError(
                    "[NetCombatSpawner] NetVampire prefab requires NetworkObject and NetVampireRaider.",
                    this);
                return false;
            }

            if (manager == null ||
                manager.NetworkConfig == null ||
                manager.NetworkConfig.Prefabs == null ||
                !manager.NetworkConfig.Prefabs.Contains(netVampirePrefab))
            {
                Debug.LogError(
                    "[NetCombatSpawner] NetVampire prefab is not registered as a NetworkPrefab.",
                    this);
                return false;
            }

            return true;
        }

        private static bool IsFinite(Vector3 value)
        {
            return IsFinite(value.x) && IsFinite(value.y) && IsFinite(value.z);
        }

        private static bool IsFinite(float value)
        {
            return !float.IsNaN(value) && !float.IsInfinity(value);
        }

        public bool TryGetDefinition(string bossId, out BossDefinition definition)
        {
            definition = null;
            if (string.IsNullOrWhiteSpace(bossId) || bossDefinitions == null)
            {
                return false;
            }

            string trimmedId = bossId.Trim();
            for (int i = 0; i < bossDefinitions.Length; i++)
            {
                BossDefinition candidate = bossDefinitions[i];
                if (candidate != null &&
                    string.Equals(candidate.Id, trimmedId, StringComparison.Ordinal))
                {
                    definition = candidate;
                    return true;
                }
            }

            return false;
        }

        public NetWildMonster ServerSpawnGateBoss(string bossId, Vector3 position)
        {
            if (!IsServer || !IsSpawned ||
                !TryGetDefinition(bossId, out BossDefinition definition))
            {
                return null;
            }

            if (!TryValidateBossPrefab(out string error))
            {
                Debug.LogError(error, this);
                return null;
            }

            GameObject bossObject = Instantiate(netBossPrefab, position, Quaternion.identity);
            bossObject.name = $"{GetBossDisplayName(definition)} Gate Display";
            NetworkObject networkObject = bossObject.GetComponent<NetworkObject>();
            NetWildMonster boss = bossObject.GetComponent<NetWildMonster>();
            if (networkObject == null || boss == null)
            {
                Destroy(bossObject);
                return null;
            }

            boss.ConfigureGateBoss(definition);
            networkObject.Spawn();
            return boss;
        }

        private void PruneTestSpawns()
        {
            for (int i = _testSpawns.Count - 1; i >= 0; i--)
            {
                NetWildMonster monster = _testSpawns[i];
                if (monster == null || !monster.IsSpawned || !monster.IsAlive)
                {
                    _testSpawns.RemoveAt(i);
                }
            }
        }

        private BossDefinition GetNextTestBossDefinition()
        {
            if (bossDefinitions == null || bossDefinitions.Length == 0)
            {
                Debug.LogError(
                    "[NetCombatSpawner] No boss definitions assigned (bossDefinitions is empty). " +
                    "Run Tools/Setup Net Bosses to assign them.",
                    this);
                return null;
            }

            for (int offset = 0; offset < bossDefinitions.Length; offset++)
            {
                int index = (_nextTestBossIndex + offset) % bossDefinitions.Length;
                BossDefinition definition = bossDefinitions[index];
                if (definition == null ||
                    string.IsNullOrWhiteSpace(definition.Id))
                {
                    continue;
                }

                _nextTestBossIndex = (index + 1) % bossDefinitions.Length;
                return definition;
            }

            Debug.LogError(
                "[NetCombatSpawner] bossDefinitions has no valid entry with a non-empty BossDefinition Id.",
                this);
            return null;
        }

        private bool TryValidateWildMonsterPrefab(NetworkManager manager)
        {
            if (netWildMonsterPrefab == null)
            {
                Debug.LogError("[NetCombatSpawner] NetWildMonster prefab is missing.", this);
                return false;
            }

            if (netWildMonsterPrefab.GetComponent<NetworkObject>() == null ||
                netWildMonsterPrefab.GetComponent<NetWildMonster>() == null)
            {
                Debug.LogError(
                    "[NetCombatSpawner] NetWildMonster prefab requires NetworkObject and NetWildMonster.",
                    this);
                return false;
            }

            if (!manager.NetworkConfig.Prefabs.Contains(netWildMonsterPrefab))
            {
                Debug.LogError(
                    "[NetCombatSpawner] NetWildMonster prefab is not registered as a NetworkPrefab.",
                    this);
                return false;
            }

            return true;
        }

        private void SpawnInitialWildMonsters(
            Bounds planeBounds,
            float minX,
            float maxX,
            float minZ,
            float maxZ)
        {
            MonsterSpecies[] spawnableSpecies = BuildWildSpawnSpeciesTable();
            MonsterSpecies guaranteedFirstSpecies = spawnableSpecies[0];
            for (int i = 0; i < spawnableSpecies.Length; i++)
            {
                if (spawnableSpecies[i] == MonsterSpecies.Dog)
                {
                    guaranteedFirstSpecies = MonsterSpecies.Dog;
                    break;
                }
            }

            int spawnCount = Mathf.Max(1, wildMonsterCount);
            for (int i = 0; i < spawnCount; i++)
            {
                MonsterSpecies species = i == 0
                    ? guaranteedFirstSpecies
                    : spawnableSpecies[UnityEngine.Random.Range(0, spawnableSpecies.Length)];
                if (!TryChooseSpawnPosition(
                        planeBounds,
                        minX,
                        maxX,
                        minZ,
                        maxZ,
                        minimumPlayerSpawnDistance * minimumPlayerSpawnDistance,
                        out Vector3 spawnPosition))
                {
                    Debug.LogError("[NetCombatSpawner] Could not find a valid wild monster spawn position.", this);
                    return;
                }

                ResolvedMonster config = ResolveMonster(species);
                spawnPosition.y = planeBounds.max.y + NetCombatRules.GetHeightOffset(species);
                SpawnMonster(config, spawnPosition, planeBounds);
            }
        }

        private void SpawnInitialBosses()
        {
            if (bossDefinitions == null || bossDefinitions.Length == 0)
            {
                Debug.LogError(
                    "[NetCombatSpawner] No boss definitions assigned (bossDefinitions is empty). " +
                    "Run Tools/Setup Net Bosses to assign them.",
                    this);
                return;
            }

            if (!TryValidateBossPrefab(out string error))
            {
                Debug.LogError(error, this);
                return;
            }

            var seenIds = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < bossDefinitions.Length; i++)
            {
                BossDefinition definition = bossDefinitions[i];
                if (definition == null || string.IsNullOrWhiteSpace(definition.Id))
                {
                    Debug.LogError("[NetCombatSpawner] Boss entry has no valid BossDefinition.", this);
                    continue;
                }

                string bossId = definition.Id.Trim();
                if (!seenIds.Add(bossId))
                {
                    Debug.LogError($"[NetCombatSpawner] Duplicate boss definition ID '{bossId}'.", this);
                    continue;
                }

                SpawnBoss(definition, true);
            }
        }

        private bool TryValidateBossPrefab(out string error)
        {
            error = null;
            if (netBossPrefab == null)
            {
                error = "[NetCombatSpawner] NetBoss prefab is missing.";
                return false;
            }

            if (netBossPrefab.GetComponent<NetworkObject>() == null ||
                netBossPrefab.GetComponent<NetWildMonster>() == null)
            {
                error = "[NetCombatSpawner] NetBoss prefab requires NetworkObject and NetWildMonster.";
                return false;
            }

            NetworkManager manager = NetworkManager.Singleton;
            if (manager == null ||
                manager.NetworkConfig == null ||
                !manager.NetworkConfig.Prefabs.Contains(netBossPrefab))
            {
                error = "[NetCombatSpawner] NetBoss prefab is not registered as a NetworkPrefab.";
                return false;
            }

            return true;
        }

        private NetWildMonster SpawnBoss(BossDefinition definition, bool logFailure)
        {
            if (definition == null || string.IsNullOrWhiteSpace(definition.Id))
            {
                return null;
            }

            string bossId = definition.Id.Trim();
            if (_activeBosses.ContainsKey(bossId))
            {
                return null;
            }

            if (_gridManager == null || !TryChooseBossSite(out HexCoord siteHex))
            {
                if (logFailure)
                {
                    Debug.LogError(
                        $"[NetCombatSpawner] Could not find a spawn site for boss '{bossId}'.",
                        this);
                }

                return null;
            }

            Vector3 position = _gridManager.HexToWorld(siteHex);
            if (_hasPlaneBounds)
            {
                position.y = _planeBounds.max.y;
            }

            position.y += NetCombatRules.GetHeightOffset(MonsterSpecies.Dog);
            return SpawnBossInstance(definition, bossId, position, siteHex, true, logFailure);
        }

        private NetWildMonster SpawnBossInstance(
            BossDefinition definition,
            string bossId,
            Vector3 position,
            HexCoord siteHex,
            bool trackForRespawn,
            bool logFailure)
        {
            if (!TryValidateBossPrefab(out string error))
            {
                if (logFailure)
                {
                    Debug.LogError(error, this);
                }

                return null;
            }

            GameObject bossObject = Instantiate(netBossPrefab, position, Quaternion.identity);
            bossObject.name = $"{GetBossDisplayName(definition)} Boss";
            NetworkObject networkObject = bossObject.GetComponent<NetworkObject>();
            NetWildMonster boss = bossObject.GetComponent<NetWildMonster>();
            if (networkObject == null || boss == null)
            {
                Destroy(bossObject);
                return null;
            }

            boss.ConfigureBoss(definition);
            if (trackForRespawn)
            {
                boss.Defeated += HandleBossDefeated;
                _activeBosses.Add(bossId, boss);
                _activeBossSites.Add(bossId, siteHex);
            }

            networkObject.Spawn();
            return boss;
        }

        private bool TryChooseBossSite(out HexCoord siteHex)
        {
            siteHex = default;
            if (_gridManager == null)
            {
                return false;
            }

            foreach (KeyValuePair<HexCoord, HexTileData> tileEntry in _gridManager.Tiles)
            {
                HexTileData tile = tileEntry.Value;
                if (tile.Biome == BiomeType.Mountain &&
                    tile.HasRareDragonSite &&
                    !IsActiveBossSite(tileEntry.Key))
                {
                    siteHex = tileEntry.Key;
                    return true;
                }
            }

            Vector3 referencePosition = ResolveBossSiteReferencePosition();
            HexCoord referenceHex = _gridManager.WorldToHex(referencePosition);
            bool foundUnownedTile = false;
            float closestDistanceSquared = float.PositiveInfinity;
            foreach (KeyValuePair<HexCoord, HexTileData> tileEntry in _gridManager.Tiles)
            {
                if (tileEntry.Value.IsOwned ||
                    tileEntry.Key.Equals(referenceHex) ||
                    IsActiveBossSite(tileEntry.Key))
                {
                    continue;
                }

                Vector3 tilePosition = _gridManager.HexToWorld(tileEntry.Key);
                float distanceSquared = (tilePosition - referencePosition).sqrMagnitude;
                if (distanceSquared < closestDistanceSquared)
                {
                    closestDistanceSquared = distanceSquared;
                    siteHex = tileEntry.Key;
                    foundUnownedTile = true;
                }
            }

            return foundUnownedTile;
        }

        private bool IsActiveBossSite(HexCoord siteHex)
        {
            foreach (KeyValuePair<string, HexCoord> entry in _activeBossSites)
            {
                if (entry.Value.Equals(siteHex))
                {
                    return true;
                }
            }

            return false;
        }

        private Vector3 ResolveBossSiteReferencePosition()
        {
            NetPlayerCombat[] players = FindObjectsByType<NetPlayerCombat>(
                FindObjectsInactive.Exclude,
                FindObjectsSortMode.None);
            for (int i = 0; i < players.Length; i++)
            {
                NetPlayerCombat player = players[i];
                if (player != null && player.IsSpawned)
                {
                    return player.transform.position;
                }
            }

            return transform.position;
        }

        private static string GetBossDisplayName(BossDefinition definition)
        {
            return string.IsNullOrWhiteSpace(definition.DisplayName)
                ? definition.Id
                : definition.DisplayName;
        }

        private void HandleBossDefeated(NetWildMonster boss)
        {
            if (boss == null)
            {
                return;
            }

            boss.Defeated -= HandleBossDefeated;
            string bossId = boss.BossId;
            if (string.IsNullOrWhiteSpace(bossId) && boss.BossDefinition != null)
            {
                bossId = boss.BossDefinition.Id;
            }

            if (string.IsNullOrWhiteSpace(bossId))
            {
                return;
            }

            bossId = bossId.Trim();
            _activeBosses.Remove(bossId);
            _activeBossSites.Remove(bossId);
            BossDefinition definition = boss.BossDefinition;
            if (definition == null)
            {
                return;
            }

            float delay = Mathf.Max(0f, definition.RespawnDelaySeconds);
            _pendingBossRespawns.Add(new PendingBossRespawn
            {
                BossId = bossId,
                Definition = definition,
                RemainingSeconds = delay
            });
            Debug.Log(
                $"{GetBossDisplayName(definition)} defeated! It will return in {delay:0.#} seconds.",
                this);
        }

        private void UpdateBossRespawns()
        {
            for (int i = _pendingBossRespawns.Count - 1; i >= 0; i--)
            {
                PendingBossRespawn entry = _pendingBossRespawns[i];
                if (entry == null || entry.Definition == null)
                {
                    _pendingBossRespawns.RemoveAt(i);
                    continue;
                }

                if (_activeBosses.ContainsKey(entry.BossId))
                {
                    _pendingBossRespawns.RemoveAt(i);
                    continue;
                }

                if (entry.RemainingSeconds > 0f)
                {
                    entry.RemainingSeconds = Mathf.Max(0f, entry.RemainingSeconds - Time.deltaTime);
                    if (entry.RemainingSeconds > 0f)
                    {
                        continue;
                    }
                }

                if (SpawnBoss(entry.Definition, false) != null)
                {
                    _pendingBossRespawns.RemoveAt(i);
                }
            }
        }

        private bool TryCachePlaneBounds(
            out Bounds planeBounds,
            out float minX,
            out float maxX,
            out float minZ,
            out float maxZ)
        {
            planeBounds = default;
            minX = maxX = minZ = maxZ = 0f;
            GameObject plane = GameObject.Find(GroundObjectName);
            Renderer planeRenderer = plane != null ? plane.GetComponent<Renderer>() : null;
            if (planeRenderer == null)
            {
                Debug.LogError($"[NetCombatSpawner] Requires {GroundObjectName} with a Renderer.", this);
                return false;
            }

            if (spawnBoundaryPadding < 0f || float.IsNaN(spawnBoundaryPadding) || float.IsInfinity(spawnBoundaryPadding) ||
                minimumPlayerSpawnDistance < 0f ||
                float.IsNaN(minimumPlayerSpawnDistance) ||
                float.IsInfinity(minimumPlayerSpawnDistance))
            {
                Debug.LogError("[NetCombatSpawner] Spawn distance and padding must be finite and non-negative.", this);
                return false;
            }

            planeBounds = planeRenderer.bounds;
            minX = planeBounds.min.x + spawnBoundaryPadding;
            maxX = planeBounds.max.x - spawnBoundaryPadding;
            minZ = planeBounds.min.z + spawnBoundaryPadding;
            maxZ = planeBounds.max.z - spawnBoundaryPadding;
            if (minX >= maxX || minZ >= maxZ)
            {
                Debug.LogError("[NetCombatSpawner] Spawn boundary padding leaves no usable area.", this);
                return false;
            }

            Vector3 origin = transform.position;
            float farthestX = Mathf.Max(Mathf.Abs(origin.x - minX), Mathf.Abs(origin.x - maxX));
            float farthestZ = Mathf.Max(Mathf.Abs(origin.z - minZ), Mathf.Abs(origin.z - maxZ));
            float minimumDistanceSquared = minimumPlayerSpawnDistance * minimumPlayerSpawnDistance;
            if (farthestX * farthestX + farthestZ * farthestZ < minimumDistanceSquared)
            {
                Debug.LogError(
                    "[NetCombatSpawner] The ground is too small to satisfy the minimum spawn distance.",
                    this);
                return false;
            }

            return true;
        }

        private MonsterSpecies[] BuildWildSpawnSpeciesTable()
        {
            var table = new List<MonsterSpecies>();
            if (monsterDefinitions != null)
            {
                for (int i = 0; i < monsterDefinitions.Length; i++)
                {
                    MonsterDefinition definition = monsterDefinitions[i];
                    if (definition == null || definition.WildSpawnWeight <= 0)
                    {
                        continue;
                    }

                    int weight = Mathf.Min(definition.WildSpawnWeight, 100);
                    for (int j = 0; j < weight; j++)
                    {
                        table.Add(definition.Species);
                    }
                }
            }

            if (table.Count == 0)
            {
                table.AddRange(FallbackSpawnableSpecies);
            }

            return table.ToArray();
        }

        private ResolvedMonster ResolveMonster(MonsterSpecies species)
        {
            MonsterDefinition definition = null;
            if (monsterDefinitions != null)
            {
                for (int i = 0; i < monsterDefinitions.Length; i++)
                {
                    MonsterDefinition candidate = monsterDefinitions[i];
                    if (candidate != null && candidate.Species == species)
                    {
                        definition = candidate;
                        break;
                    }
                }
            }

            if (definition == null)
            {
                return new ResolvedMonster(
                    species,
                    Mathf.Max(0.01f, maxHp),
                    Mathf.Max(0f, roamingRadius),
                    dogAttackDamage,
                    dogWindUpSeconds,
                    dogAttackRange,
                    dogChaseRange,
                    dogGiveUpRange,
                    dogChaseSpeedMultiplier,
                    dogAttackCooldownSeconds);
            }

            return new ResolvedMonster(
                species,
                Mathf.Max(0.01f, definition.MaxHp),
                Mathf.Max(0f, definition.RoamingRadius),
                definition.AttackDamage,
                definition.WindUpSeconds,
                definition.AttackRange,
                definition.ChaseRange,
                definition.GiveUpRange,
                definition.ChaseSpeedMultiplier,
                definition.AttackCooldownSeconds);
        }

        private bool TryChooseSpawnPosition(
            Bounds planeBounds,
            float minX,
            float maxX,
            float minZ,
            float maxZ,
            float minimumDistanceSquared,
            out Vector3 position)
        {
            position = default;
            Vector3 origin = transform.position;
            for (int attempt = 0; attempt < MaxSpawnAttempts; attempt++)
            {
                Vector3 candidate = new Vector3(
                    UnityEngine.Random.Range(minX, maxX),
                    planeBounds.max.y,
                    UnityEngine.Random.Range(minZ, maxZ));
                if (HorizontalDistanceSquared(candidate, origin) >= minimumDistanceSquared)
                {
                    position = candidate;
                    return true;
                }
            }

            Vector3[] corners =
            {
                new Vector3(minX, planeBounds.max.y, minZ),
                new Vector3(minX, planeBounds.max.y, maxZ),
                new Vector3(maxX, planeBounds.max.y, minZ),
                new Vector3(maxX, planeBounds.max.y, maxZ)
            };
            for (int i = 0; i < corners.Length; i++)
            {
                if (HorizontalDistanceSquared(corners[i], origin) >= minimumDistanceSquared)
                {
                    position = corners[i];
                    return true;
                }
            }

            return false;
        }

        private static float HorizontalDistanceSquared(Vector3 first, Vector3 second)
        {
            float deltaX = first.x - second.x;
            float deltaZ = first.z - second.z;
            return deltaX * deltaX + deltaZ * deltaZ;
        }

        private NetWildMonster SpawnMonster(
            ResolvedMonster config,
            Vector3 position,
            Bounds planeBounds,
            bool isForestHorse = false)
        {
            GameObject monsterObject = Instantiate(netWildMonsterPrefab, position, Quaternion.identity);
            monsterObject.name = $"Net Wild {NetCombatRules.GetDisplayName(config.Species)}";
            NetworkObject networkObject = monsterObject.GetComponent<NetworkObject>();
            NetWildMonster monster = monsterObject.GetComponent<NetWildMonster>();
            if (networkObject == null || monster == null)
            {
                Destroy(monsterObject);
                return null;
            }

            monster.Configure(
                config.Species,
                config.MaxHp,
                config.RoamingRadius,
                planeBounds,
                config.AttackDamage,
                config.WindUpSeconds,
                config.AttackRange,
                config.ChaseRange,
                config.GiveUpRange,
                config.ChaseSpeedMultiplier,
                config.AttackCooldownSeconds);
            if (isForestHorse)
            {
                monster.ConfigureHorseHabitat(_gridManager, _landManager);
                monster.Lost += HandleHorseLost;
            }

            networkObject.Spawn();
            return monster;
        }

        private MonsterDefinition FindMonsterDefinition(MonsterSpecies species)
        {
            if (monsterDefinitions == null)
            {
                return null;
            }

            for (int i = 0; i < monsterDefinitions.Length; i++)
            {
                MonsterDefinition candidate = monsterDefinitions[i];
                if (candidate != null && candidate.Species == species)
                {
                    return candidate;
                }
            }

            return null;
        }

        private int ResolveHorsePopulationCount()
        {
            MonsterDefinition definition = FindMonsterDefinition(MonsterSpecies.Horse);
            return definition != null
                ? Mathf.Max(0, definition.PopulationCount)
                : Mathf.Max(0, horseCount);
        }

        private float ResolveHorseRespawnDelay()
        {
            MonsterDefinition definition = FindMonsterDefinition(MonsterSpecies.Horse);
            return definition != null
                ? Mathf.Max(0f, definition.RespawnDelaySeconds)
                : Mathf.Max(0f, horseRespawnDelaySeconds);
        }

        private void HandleHorseLost(NetWildMonster horse)
        {
            if (horse != null)
            {
                horse.Lost -= HandleHorseLost;
            }

            float delay = ResolveHorseRespawnDelay();
            _pendingHorseRespawns.Add(Time.time + delay);
            Debug.Log($"A wild horse was lost. Respawning in Forest in {delay:0.#} seconds.", this);
        }

        private void UpdateHorseRespawns()
        {
            for (int i = _pendingHorseRespawns.Count - 1; i >= 0; i--)
            {
                if (Time.time < _pendingHorseRespawns[i])
                {
                    continue;
                }

                if (SpawnHorseInForest() != null)
                {
                    _pendingHorseRespawns.RemoveAt(i);
                }
                else
                {
                    _pendingHorseRespawns[i] = Time.time + HorseSpawnRetrySeconds;
                }
            }
        }

        private NetWildMonster SpawnHorseInForest()
        {
            if (_gridManager == null || !_hasPlaneBounds)
            {
                return null;
            }

            if (!TryChooseForestPosition(out Vector3 spawnPosition))
            {
                if (!_waitingForForestLogged)
                {
                    _waitingForForestLogged = true;
                    Debug.Log(
                        "No open Forest position is available for a wild horse; retrying later.",
                        this);
                }

                return null;
            }

            _waitingForForestLogged = false;
            ResolvedMonster config = ResolveMonster(MonsterSpecies.Horse);
            Vector3 position = spawnPosition;
            position.y = _planeBounds.max.y + NetCombatRules.GetHeightOffset(MonsterSpecies.Horse);
            return SpawnMonster(config, position, _planeBounds, true);
        }

        private bool TryChooseForestPosition(out Vector3 position)
        {
            position = default;
            var forestTiles = new List<HexCoord>();
            foreach (KeyValuePair<HexCoord, HexTileData> entry in _gridManager.Tiles)
            {
                if (entry.Value.Biome == BiomeType.Forest && !entry.Value.IsOwned)
                {
                    forestTiles.Add(entry.Key);
                }
            }

            if (forestTiles.Count == 0)
            {
                return false;
            }

            NetPlayerCombat[] players = FindObjectsByType<NetPlayerCombat>(
                FindObjectsInactive.Exclude,
                FindObjectsSortMode.None);
            Vector3 fallbackPlayerPosition = transform.position;
            float minimumDistanceSquared =
                minimumPlayerSpawnDistance * minimumPlayerSpawnDistance;
            NetWildMonster.CollectActiveWallSegments(
                _landManager,
                _gridManager,
                _spawnWallSegments);
            bool hasFallback = false;
            Vector3 fallback = default;
            float safeRadius = _gridManager.HexRadius * ForestSpawnInset;
            for (int attempt = 0; attempt < MaxSpawnAttempts; attempt++)
            {
                HexCoord coord = forestTiles[UnityEngine.Random.Range(0, forestTiles.Count)];
                Vector3 center = _gridManager.HexToWorld(coord);
                Vector2 offset = UnityEngine.Random.insideUnitCircle * safeRadius;
                Vector3 candidate = new Vector3(
                    Mathf.Clamp(center.x + offset.x, _minX, _maxX),
                    _planeBounds.max.y,
                    Mathf.Clamp(center.z + offset.y, _minZ, _maxZ));
                if (!IsOpenForest(candidate) || IsEnclosedByPerimeter(candidate))
                {
                    continue;
                }

                fallback = candidate;
                hasFallback = true;
                if (IsFarEnoughFromPlayers(candidate, players, fallbackPlayerPosition, minimumDistanceSquared))
                {
                    position = candidate;
                    return true;
                }
            }

            if (hasFallback)
            {
                position = fallback;
            }

            return hasFallback;
        }

        private static bool IsFarEnoughFromPlayers(
            Vector3 candidate,
            NetPlayerCombat[] players,
            Vector3 fallbackPlayerPosition,
            float minimumDistanceSquared)
        {
            if (players == null || players.Length == 0)
            {
                return HorizontalDistanceSquared(candidate, fallbackPlayerPosition) >= minimumDistanceSquared;
            }

            for (int i = 0; i < players.Length; i++)
            {
                NetPlayerCombat player = players[i];
                if (player == null || !player.IsSpawned)
                {
                    continue;
                }

                if (HorizontalDistanceSquared(candidate, player.transform.position) < minimumDistanceSquared)
                {
                    return false;
                }
            }

            return true;
        }

        private bool IsOpenForest(Vector3 position)
        {
            return _gridManager != null &&
                   _gridManager.Tiles.TryGetValue(_gridManager.WorldToHex(position), out HexTileData tile) &&
                   tile.Biome == BiomeType.Forest &&
                   !tile.IsOwned;
        }

        private bool IsEnclosedByPerimeter(Vector3 position)
        {
            if (_landManager == null)
            {
                return false;
            }

            Vector3 checkPoint = new Vector3(position.x, _planeBounds.max.y + 1f, position.z);
            float escapeDistance =
                Mathf.Max(_maxX - _minX, _maxZ - _minZ) + _gridManager.HexRadius;
            for (int i = 0; i < 8; i++)
            {
                float angle = i * Mathf.PI * 0.25f;
                Vector3 escapePoint = checkPoint + new Vector3(
                    Mathf.Cos(angle) * escapeDistance,
                    0f,
                    Mathf.Sin(angle) * escapeDistance);
                if (!NetWildMonster.IsPathBlockedByWalls(_spawnWallSegments, checkPoint, escapePoint))
                {
                    return false;
                }
            }

            return true;
        }
    }
}
