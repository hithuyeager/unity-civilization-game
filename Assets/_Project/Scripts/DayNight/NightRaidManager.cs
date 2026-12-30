using System;
using System.Collections.Generic;
using Civilization.Building;
using Civilization.Core;
using Civilization.Player;
using Civilization.World;
using UnityEngine;

namespace Civilization.DayNight
{
    /// <summary>
    /// Owns nighttime raid eligibility, atomic spawn attempts, raid ticking, and cleanup.
    /// </summary>
    public sealed class NightRaidManager : MonoBehaviour
    {
        [Header("Scene References")]
        [SerializeField] private DayNightManager dayNightManager;
        [SerializeField] private GameSaveManager saveManager;
        [SerializeField] private LandPurchaseManager landPurchaseManager;
        [SerializeField] private GateAssignmentManager gateAssignmentManager;
        [SerializeField] private BuildManager buildManager;
        [SerializeField] private HexGridManager gridManager;
        [SerializeField] private ThirdPersonLandMover playerMover;

        [SerializeField] private RaidDefinition raidDefinition;

        [Header("Raid Rules")]
        [SerializeField, Min(1)] private int requiredClanLevel = 2;
        [SerializeField, Min(1)] private int vampireCount = 3;
        [SerializeField, Min(0f)] private float spawnRetrySeconds = 5f;

        [Header("Spawn Selection")]
        [SerializeField, Min(0f)] private float spawnDistanceMin = 2f;
        [SerializeField, Min(0f)] private float spawnDistanceMax = 8f;
        [SerializeField, Min(0.01f)] private float spawnDistanceStep = 2f;
        [SerializeField, Min(0f)] private float spawnAlongOffset = 3f;
        [SerializeField, Min(0f)] private float spawnMinimumSeparation = 2f;
        [SerializeField, Min(0f)] private float spawnBuildingClearance = 4.5f;
        [SerializeField, Min(0f)] private float spawnResourceClearance = 2.5f;
        [SerializeField, Min(0f)] private float spawnPerimeterClearance = 1.5f;
        [SerializeField, Min(0f)] private float spawnHeightOffset = 1f;

        [Header("Vampire Combat")]
        [SerializeField, Min(0.01f)] private float vampireMaxHp = 60f;
        [SerializeField, Min(0f)] private float vampireMoveSpeed = 3.5f;
        [SerializeField, Min(0f)] private float vampireAttackDamage = 12f;
        [SerializeField, Min(0f)] private float vampireWallDamage = 15f;
        [SerializeField, Min(0.01f)] private float vampireAttackIntervalSeconds = 1f;
        [SerializeField, Min(0f)] private float vampireAttackRange = 2f;
        [SerializeField, Min(0.01f)] private float vampireStuckCheckSeconds = 1.5f;
        [SerializeField, Min(0f)] private float vampireStuckMinProgress = 0.25f;
        [SerializeField, Min(0f)] private float vampireStuckRepositionDistance = 2f;
        [SerializeField, Min(0f)] private float vampireBreachInsetDistance = 2.5f;

        [Header("Vampire Presentation")]
        [SerializeField] private Vector3 vampireScale = new(0.85f, 1.05f, 0.85f);
        [SerializeField] private Color vampireColor = new(0.34f, 0.06f, 0.42f, 1f);

        private readonly List<VampireRaider> _activeVampires = new();
        private readonly List<NightRaidSpawnCandidate> _spawnCandidates = new();
        private readonly List<Vector3> _selectedSpawnPositions = new();
        private readonly List<Vector3> _buildingObstacles = new();
        private readonly List<Vector3> _resourceObstacles = new();
        private readonly List<PerimeterSegmentSnapshot> _spawnSegments = new();
        private NightRaidSession _session;
        private DayNightManager _subscribedDayNightManager;
        private GameSaveManager _subscribedSaveManager;

        /// <summary>
        /// Raised after a complete wave has spawned.
        /// </summary>
        public event Action RaidStarted;

        /// <summary>
        /// Raised after the active or pending raid is cleaned up by sunrise, reset, or a world restore.
        /// </summary>
        public event Action RaidEnded;

        /// <summary>
        /// Raised when a spawn attempt cannot commit a complete wave.
        /// </summary>
        public event Action SpawnAttemptFailed;

        public NightRaidSession Session => _session;
        public RaidDefinition Definition => raidDefinition;
        public IReadOnlyList<VampireRaider> ActiveVampires => _activeVampires;
        public int ActiveVampireCount => _activeVampires.Count;
        public bool IsRaidActive => _session != null && _session.IsActive;
        public bool IsRaidPending => _session != null && _session.IsPending;
        public int LastSpawnCandidateCount { get; private set; }

        private void Awake()
        {
            ApplyRaidDefinition();
            _session = new NightRaidSession(new NightRaidSettings(
                requiredClanLevel,
                vampireCount,
                spawnRetrySeconds));
            WireReferences();
        }

        private void ApplyRaidDefinition()
        {
            if (raidDefinition == null)
            {
                return;
            }

            requiredClanLevel = Mathf.Max(1, raidDefinition.RequiredClanLevel);
            vampireCount = Mathf.Max(1, raidDefinition.VampireCount);
            spawnRetrySeconds = Mathf.Max(0f, raidDefinition.SpawnRetrySeconds);
            spawnDistanceMin = Mathf.Max(0f, raidDefinition.SpawnDistanceMin);
            spawnDistanceMax = Mathf.Max(spawnDistanceMin, raidDefinition.SpawnDistanceMax);
            spawnDistanceStep = Mathf.Max(0.01f, raidDefinition.SpawnDistanceStep);
            spawnAlongOffset = Mathf.Max(0f, raidDefinition.SpawnAlongOffset);
            spawnMinimumSeparation = Mathf.Max(0f, raidDefinition.SpawnMinimumSeparation);
            spawnBuildingClearance = Mathf.Max(0f, raidDefinition.SpawnBuildingClearance);
            spawnResourceClearance = Mathf.Max(0f, raidDefinition.SpawnResourceClearance);
            spawnPerimeterClearance = Mathf.Max(0f, raidDefinition.SpawnPerimeterClearance);
            spawnHeightOffset = Mathf.Max(0f, raidDefinition.SpawnHeightOffset);
            vampireMaxHp = Mathf.Max(0.01f, raidDefinition.VampireMaxHp);
            vampireMoveSpeed = Mathf.Max(0f, raidDefinition.VampireMoveSpeed);
            vampireAttackDamage = Mathf.Max(0f, raidDefinition.VampireAttackDamage);
            vampireWallDamage = Mathf.Max(0f, raidDefinition.VampireWallDamage);
            vampireAttackIntervalSeconds = Mathf.Max(0.01f, raidDefinition.VampireAttackIntervalSeconds);
            vampireAttackRange = Mathf.Max(0f, raidDefinition.VampireAttackRange);
            vampireStuckCheckSeconds = Mathf.Max(0.01f, raidDefinition.VampireStuckCheckSeconds);
            vampireStuckMinProgress = Mathf.Max(0f, raidDefinition.VampireStuckMinProgress);
            vampireStuckRepositionDistance = Mathf.Max(0f, raidDefinition.VampireStuckRepositionDistance);
            vampireBreachInsetDistance = Mathf.Max(0f, raidDefinition.VampireBreachInsetDistance);
            vampireScale = raidDefinition.VampireScale;
            vampireColor = raidDefinition.VampireColor;
        }

        private void Start()
        {
            WireReferences();
        }

        private void OnDestroy()
        {
            UnwireReferences();
            CleanupVampires();
        }

        private void Update()
        {
            Tick(Time.deltaTime);
        }

        private void OnGUI()
        {
            if (Event.current == null || Event.current.type != EventType.Repaint)
            {
                return;
            }

            Camera cam = Camera.main;
            if (cam == null || _activeVampires.Count == 0)
            {
                return;
            }

            const float margin = 40f;
            const float labelWidth = 90f;
            const float labelHeight = 22f;
            float maxX = Mathf.Max(margin, Screen.width - margin);
            float maxY = Mathf.Max(margin, Screen.height - margin);
            for (int i = 0; i < _activeVampires.Count; i++)
            {
                VampireRaider raider = _activeVampires[i];
                if (raider == null)
                {
                    continue;
                }

                Vector3 worldPosition = raider.transform.position + Vector3.up * 2.5f;
                Vector3 viewport = cam.WorldToViewportPoint(worldPosition);
                bool isBehind = viewport.z < 0f;
                bool isOnScreen = !isBehind &&
                                  viewport.x >= 0f && viewport.x <= 1f &&
                                  viewport.y >= 0f && viewport.y <= 1f;
                if (isBehind)
                {
                    viewport.x = 1f - viewport.x;
                    viewport.y = 1f - viewport.y;
                }

                float screenX = Mathf.Clamp(viewport.x * Screen.width, margin, maxX);
                float screenY = Mathf.Clamp((1f - viewport.y) * Screen.height, margin, maxY);
                Rect labelRect = new Rect(
                    screenX - labelWidth * 0.5f,
                    screenY - labelHeight - 6f,
                    labelWidth,
                    labelHeight);
                GUI.Label(labelRect, "VAMPIRE");

                if (!isOnScreen)
                {
                    float dx = screenX - Screen.width * 0.5f;
                    float dy = screenY - Screen.height * 0.5f;
                    string arrow;
                    if (Mathf.Abs(dx) > Mathf.Abs(dy))
                    {
                        arrow = dx >= 0f ? "→" : "←";
                    }
                    else
                    {
                        arrow = dy >= 0f ? "↓" : "↑";
                    }

                    Rect arrowRect = new Rect(screenX - 10f, screenY - 10f, 20f, 20f);
                    GUI.Label(arrowRect, arrow);
                }
            }
        }

        private void WireReferences()
        {
            if (dayNightManager == null)
            {
                dayNightManager = FindAnyObjectByType<DayNightManager>();
            }

            if (saveManager == null)
            {
                saveManager = FindAnyObjectByType<GameSaveManager>();
            }

            if (landPurchaseManager == null)
            {
                landPurchaseManager = FindAnyObjectByType<LandPurchaseManager>();
            }

            if (gateAssignmentManager == null)
            {
                gateAssignmentManager = FindAnyObjectByType<GateAssignmentManager>();
            }

            if (buildManager == null)
            {
                buildManager = FindAnyObjectByType<BuildManager>();
            }

            if (gridManager == null)
            {
                gridManager = FindAnyObjectByType<HexGridManager>();
            }

            if (playerMover == null)
            {
                playerMover = FindAnyObjectByType<ThirdPersonLandMover>();
            }

            if (dayNightManager != null && _subscribedDayNightManager != dayNightManager)
            {
                if (_subscribedDayNightManager != null)
                {
                    _subscribedDayNightManager.NightStarted -= HandleNightStarted;
                    _subscribedDayNightManager.DayStarted -= HandleDayStarted;
                    _subscribedDayNightManager.CycleReset -= HandleCycleReset;
                }

                _subscribedDayNightManager = dayNightManager;
                _subscribedDayNightManager.NightStarted += HandleNightStarted;
                _subscribedDayNightManager.DayStarted += HandleDayStarted;
                _subscribedDayNightManager.CycleReset += HandleCycleReset;
            }

            if (saveManager != null && _subscribedSaveManager != saveManager)
            {
                if (_subscribedSaveManager != null)
                {
                    _subscribedSaveManager.WorldRestored -= HandleWorldRestored;
                }

                _subscribedSaveManager = saveManager;
                _subscribedSaveManager.WorldRestored += HandleWorldRestored;
            }
        }

        private void UnwireReferences()
        {
            if (_subscribedDayNightManager != null)
            {
                _subscribedDayNightManager.NightStarted -= HandleNightStarted;
                _subscribedDayNightManager.DayStarted -= HandleDayStarted;
                _subscribedDayNightManager.CycleReset -= HandleCycleReset;
                _subscribedDayNightManager = null;
            }

            if (_subscribedSaveManager != null)
            {
                _subscribedSaveManager.WorldRestored -= HandleWorldRestored;
                _subscribedSaveManager = null;
            }
        }

        /// <summary>
        /// Advances spawn retries and ticks every active raider. Safe to call deterministically in tests.
        /// </summary>
        public void Tick(float deltaTime)
        {
            WireReferences();
            if (_session == null)
            {
                return;
            }

            if (float.IsNaN(deltaTime) || float.IsInfinity(deltaTime) || deltaTime <= 0f)
            {
                return;
            }

            if (_session.Tick(deltaTime))
            {
                AttemptSpawn();
            }

            for (int i = _activeVampires.Count - 1; i >= 0; i--)
            {
                VampireRaider raider = _activeVampires[i];
                if (raider == null)
                {
                    _activeVampires.RemoveAt(i);
                    continue;
                }

                raider.TickRaider(deltaTime);
            }
        }

        /// <summary>
        /// Destroys every tracked raider and clears the active raid state.
        /// </summary>
        public void ResetRaid()
        {
            bool hadRaid = _session != null && (_session.IsActive || _session.IsPending);
            CleanupVampires();
            _session?.Reset();
            if (hadRaid)
            {
                RaidEnded?.Invoke();
            }
        }

        private void HandleNightStarted()
        {
            WireReferences();
            if (_session == null)
            {
                return;
            }

            CleanupVampires();
            bool eligible = NightRaidRules.IsEligible(
                GetClanLevel(),
                GetHasHome(),
                GetIntactSegmentCount(),
                _session.Settings.RequiredClanLevel);
            if (_session.BeginNight(eligible))
            {
                AttemptSpawn();
            }
        }

        private void HandleDayStarted()
        {
            ResetRaid();
        }

        private void HandleCycleReset()
        {
            ResetRaid();
        }

        private void HandleWorldRestored()
        {
            ResetRaid();
        }

        private int GetClanLevel()
        {
            GameState state = playerMover != null ? playerMover.State : null;
            return state != null ? state.ClanLevel : 1;
        }

        private bool GetHasHome()
        {
            GameState state = playerMover != null ? playerMover.State : null;
            return state != null && state.HasHome;
        }

        private int GetIntactSegmentCount()
        {
            return landPurchaseManager != null ? landPurchaseManager.IntactSegmentCount : 0;
        }

        private void AttemptSpawn()
        {
            if (_session == null || !_session.IsPending)
            {
                return;
            }

            BuildSpawnCandidates();
            LastSpawnCandidateCount = _spawnCandidates.Count;
            _selectedSpawnPositions.Clear();
            bool selected = NightRaidSpawnSelector.TrySelect(
                _spawnCandidates,
                _session.Settings.VampireCount,
                spawnMinimumSeparation,
                _selectedSpawnPositions);
            if (!selected)
            {
                Debug.LogWarning($"[NightRaid] Spawn failed: {_spawnCandidates.Count} spawn candidate(s).", this);
                _session.NotifySpawnMissed();
                SpawnAttemptFailed?.Invoke();
                return;
            }

            var created = new List<VampireRaider>(_selectedSpawnPositions.Count);
            try
            {
                for (int i = 0; i < _selectedSpawnPositions.Count; i++)
                {
                    Vector3 spawnPosition = _selectedSpawnPositions[i];
                    bool isInsideOwnedTerritory = landPurchaseManager != null &&
                                                  landPurchaseManager.IsPointInsideTerritory(spawnPosition);
                    Debug.Log($"[NightRaid] Spawn position {spawnPosition}; inside owned territory: {isInsideOwnedTerritory}.", this);
                    VampireRaider raider = CreateVampire(spawnPosition);
                    if (raider == null)
                    {
                        break;
                    }

                    created.Add(raider);
                }
            }
            catch (Exception exception)
            {
                Debug.LogException(exception, this);
                DestroyCreatedVampires(created);
                created.Clear();
            }

            if (!NightRaidRules.CanCommitSpawn(created.Count, _session.Settings.VampireCount) ||
                !_session.NotifySpawnCommitted(created.Count))
            {
                Debug.LogWarning($"[NightRaid] Spawn failed: {_spawnCandidates.Count} spawn candidate(s).", this);
                DestroyCreatedVampires(created);
                _session.NotifySpawnMissed();
                SpawnAttemptFailed?.Invoke();
                return;
            }

            for (int i = 0; i < created.Count; i++)
            {
                VampireRaider raider = created[i];
                raider.Died += HandleVampireDied;
                _activeVampires.Add(raider);
            }

            RaidStarted?.Invoke();
        }

        private void BuildSpawnCandidates()
        {
            _spawnCandidates.Clear();
            _spawnSegments.Clear();
            _buildingObstacles.Clear();
            _resourceObstacles.Clear();
            if (landPurchaseManager == null || gridManager == null)
            {
                return;
            }

            landPurchaseManager.CopyPerimeterSegments(_spawnSegments);
            _spawnSegments.Sort((first, second) =>
                NightRaidTargeting.CompareWallKeys(first.Key, second.Key));

            if (buildManager != null && buildManager.Buildings != null)
            {
                for (int i = 0; i < buildManager.Buildings.Count; i++)
                {
                    BuildingData building = buildManager.Buildings[i];
                    if (building != null)
                    {
                        _buildingObstacles.Add(building.Position);
                    }
                }
            }

            ResourceNode[] resourceNodes = FindObjectsByType<ResourceNode>(FindObjectsInactive.Exclude);
            for (int i = 0; i < resourceNodes.Length; i++)
            {
                ResourceNode node = resourceNodes[i];
                if (node != null)
                {
                    _resourceObstacles.Add(node.transform.position);
                }
            }

            float minDistance = Mathf.Max(0f, spawnDistanceMin);
            float maxDistance = Mathf.Max(minDistance, spawnDistanceMax);
            float distanceStep = Mathf.Max(0.01f, spawnDistanceStep);
            float alongOffset = Mathf.Max(0f, spawnAlongOffset);
            for (int segmentIndex = 0; segmentIndex < _spawnSegments.Count; segmentIndex++)
            {
                PerimeterSegmentSnapshot segment = _spawnSegments[segmentIndex];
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
                Vector3 tangent = new(-outward.z, 0f, outward.x);
                int stepGuard = 0;
                for (float distance = minDistance;
                     distance <= maxDistance + 0.0001f && stepGuard < 256;
                     distance += distanceStep, stepGuard++)
                {
                    ConsiderSpawnPosition(segment.Midpoint + outward * distance);
                    if (alongOffset > 0f)
                    {
                        ConsiderSpawnPosition(segment.Midpoint + outward * distance + tangent * alongOffset);
                        ConsiderSpawnPosition(segment.Midpoint + outward * distance - tangent * alongOffset);
                    }
                }
            }
        }

        private void ConsiderSpawnPosition(Vector3 position)
        {
            bool isFinite = IsFinite(position);
            bool isInsideMap = false;
            bool isWalkable = false;
            if (isFinite && gridManager != null)
            {
                HexCoord coord = gridManager.WorldToHex(position);
                if (gridManager.Tiles.TryGetValue(coord, out HexTileData tile))
                {
                    isInsideMap = true;
                    isWalkable = tile.Biome != BiomeType.RiverLake;
                }
            }

            bool isExterior = isFinite &&
                              landPurchaseManager != null &&
                              landPurchaseManager.IsExteriorPerimeterPoint(position) &&
                              !landPurchaseManager.IsPointInsideTerritory(position);
            bool isClear = isFinite && IsPointClearOfObstacles(position);
            Vector3 candidatePosition = new(position.x, 0f, position.z);
            _spawnCandidates.Add(new NightRaidSpawnCandidate(
                candidatePosition,
                isExterior,
                isWalkable,
                isClear,
                isInsideMap));
        }

        private bool IsPointClearOfObstacles(Vector3 position)
        {
            for (int i = 0; i < _buildingObstacles.Count; i++)
            {
                if (NightRaidTargeting.FlatDistance(position, _buildingObstacles[i]) < spawnBuildingClearance)
                {
                    return false;
                }
            }

            for (int i = 0; i < _resourceObstacles.Count; i++)
            {
                if (NightRaidTargeting.FlatDistance(position, _resourceObstacles[i]) < spawnResourceClearance)
                {
                    return false;
                }
            }

            for (int i = 0; i < _spawnSegments.Count; i++)
            {
                PerimeterSegmentSnapshot segment = _spawnSegments[i];
                if (!segment.IsIntact)
                {
                    continue;
                }

                Vector3 closest = NightRaidTargeting.ClosestPointOnSegmentXZ(
                    position,
                    segment.Start,
                    segment.End);
                if (NightRaidTargeting.FlatDistance(position, closest) < spawnPerimeterClearance)
                {
                    return false;
                }
            }

            return true;
        }

        private VampireRaider CreateVampire(Vector3 spawnPosition)
        {
            GameObject vampireObject = GameObject.CreatePrimitive(PrimitiveType.Capsule);
            vampireObject.name = "Vampire Raider";
            float groundY = gridManager != null ? HexGridManager.RegionGroundY : 0f;
            vampireObject.transform.position = new Vector3(
                spawnPosition.x,
                groundY + spawnHeightOffset,
                spawnPosition.z);
            vampireObject.transform.localScale = vampireScale;

            Renderer renderer = vampireObject.GetComponent<Renderer>();
            if (renderer != null)
            {
                Material material = renderer.material;
                material.color = vampireColor;
                material.EnableKeyword("_EMISSION");
                material.SetColor("_EmissionColor", vampireColor);
                material.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
            }

            VampireRaider raider = vampireObject.AddComponent<VampireRaider>();
            raider.Initialize(
                landPurchaseManager,
                gateAssignmentManager,
                playerMover,
                gridManager,
                new VampireRaiderSettings(
                    vampireMaxHp,
                    vampireMoveSpeed,
                    vampireAttackDamage,
                    vampireWallDamage,
                    vampireAttackIntervalSeconds,
                    vampireAttackRange,
                    vampireStuckCheckSeconds,
                    vampireStuckMinProgress,
                    vampireStuckRepositionDistance,
                    vampireBreachInsetDistance));
            return raider;
        }

        private void HandleVampireDied(VampireRaider raider)
        {
            if (raider == null)
            {
                return;
            }

            raider.Died -= HandleVampireDied;
            _activeVampires.Remove(raider);
        }

        private void CleanupVampires()
        {
            for (int i = 0; i < _activeVampires.Count; i++)
            {
                VampireRaider raider = _activeVampires[i];
                if (raider == null)
                {
                    continue;
                }

                raider.Died -= HandleVampireDied;
                if (raider.gameObject != null)
                {
                    raider.gameObject.SetActive(false);
                    if (Application.isPlaying)
                    {
                        Destroy(raider.gameObject);
                    }
                    else
                    {
                        DestroyImmediate(raider.gameObject);
                    }
                }
            }

            _activeVampires.Clear();
        }

        private static void DestroyCreatedVampires(List<VampireRaider> created)
        {
            for (int i = 0; i < created.Count; i++)
            {
                VampireRaider raider = created[i];
                if (raider == null)
                {
                    continue;
                }

                if (raider.gameObject != null)
                {
                    raider.gameObject.SetActive(false);
                    if (Application.isPlaying)
                    {
                        Destroy(raider.gameObject);
                    }
                    else
                    {
                        DestroyImmediate(raider.gameObject);
                    }
                }
            }

            created.Clear();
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
