using System.Collections.Generic;
using Civilization.Clan;
using Civilization.Core;
using Civilization.Economy;
using Civilization.Monsters;
using Civilization.Player;
using Civilization.World;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Civilization.Building
{
    /// <summary>
    /// Places primitive buildings and stores their data independently of their visuals.
    /// </summary>
    public sealed class BuildManager : MonoBehaviour
    {
        [SerializeField] private Transform playerTransform;
        [SerializeField] private ThirdPersonLandMover playerMover;
        [SerializeField] private PlayerGatherer playerGatherer;
        [SerializeField] private NpcManager npcManager;
        [SerializeField] private LandPurchaseManager landPurchaseManager;
        [SerializeField, Min(0.5f)] private float placementDistance = 3f;
        [SerializeField] private bool freeBuildForTesting = true;
        [SerializeField, Min(0)] private int npcHouseWoodCost = 15;
        [SerializeField, Min(0)] private int stableWoodCost = 20;
        [SerializeField, Min(1)] private int level2OwnedHexes = 2;
        [SerializeField, Min(0)] private int level2WoodCost = 20;
        [SerializeField, Min(1)] private int level3OwnedHexes = 4;
        [SerializeField, Min(0)] private int level3WoodCost = 40;
        [SerializeField, Min(0f)] private float stableInteractionRange = 3.5f;
        [Header("Building definitions")]
        [SerializeField] private BuildingDefinition[] buildingDefinitions = System.Array.Empty<BuildingDefinition>();

        private readonly List<BuildingData> _buildings = new();
        private readonly List<HomeBuilding> _homes = new();
        private GameSaveManager _saveManager;
        private GameObject _stableObject;
        private Transform _stableBarn;
        private Transform _stableCorral;
        private GameObject _stableHorsesRoot;
        private GameObject _mountedHorseVisual;

        private readonly struct ResolvedBuilding
        {
            public ResolvedBuilding(
                PrimitiveType primitiveType,
                Vector3 visualSize,
                Color visualColor,
                float verticalOffset,
                int woodCost,
                float interactionRange)
            {
                PrimitiveType = primitiveType;
                VisualSize = visualSize;
                VisualColor = visualColor;
                VerticalOffset = verticalOffset;
                WoodCost = woodCost;
                InteractionRange = interactionRange;
            }

            public PrimitiveType PrimitiveType { get; }
            public Vector3 VisualSize { get; }
            public Color VisualColor { get; }
            public float VerticalOffset { get; }
            public int WoodCost { get; }
            public float InteractionRange { get; }
        }

        private BuildPricing Pricing => new BuildPricing(
            ResolveBuilding(BuildingType.NpcHouse).WoodCost,
            ResolveBuilding(BuildingType.Stable).WoodCost,
            level2OwnedHexes,
            level2WoodCost,
            level3OwnedHexes,
            level3WoodCost);

        /// <summary>
        /// Resolves a configured building definition by type, or null when none is assigned.
        /// </summary>
        public BuildingDefinition GetBuildingDefinition(BuildingType type)
        {
            if (buildingDefinitions == null)
            {
                return null;
            }

            for (int i = 0; i < buildingDefinitions.Length; i++)
            {
                BuildingDefinition candidate = buildingDefinitions[i];
                if (candidate != null && candidate.Type == type)
                {
                    return candidate;
                }
            }

            return null;
        }

        private ResolvedBuilding ResolveBuilding(BuildingType type)
        {
            PrimitiveType fallbackPrimitive = PrimitiveType.Cube;
            Vector3 fallbackSize;
            Color fallbackColor;
            float fallbackVerticalOffset;
            int fallbackWoodCost;
            float fallbackInteractionRange;

            switch (type)
            {
                case BuildingType.Home:
                    fallbackSize = new Vector3(4f, 3f, 4f);
                    fallbackColor = new Color(0.78f, 0.42f, 0.2f);
                    fallbackVerticalOffset = 1.5f;
                    fallbackWoodCost = BuildPricing.HomeWoodCost;
                    fallbackInteractionRange = 0f;
                    break;
                case BuildingType.Wall:
                    fallbackSize = new Vector3(0.5f, 2f, 1f);
                    fallbackColor = new Color(0.48f, 0.49f, 0.5f);
                    fallbackVerticalOffset = 0f;
                    fallbackWoodCost = 0;
                    fallbackInteractionRange = 0f;
                    break;
                case BuildingType.NpcHouse:
                    fallbackSize = new Vector3(3f, 2.5f, 3f);
                    fallbackColor = new Color(0.35f, 0.62f, 0.55f);
                    fallbackVerticalOffset = 1.25f;
                    fallbackWoodCost = npcHouseWoodCost;
                    fallbackInteractionRange = 0f;
                    break;
                case BuildingType.Stable:
                    fallbackSize = new Vector3(4f, 2.5f, 3f);
                    fallbackColor = new Color(0.55f, 0.34f, 0.18f);
                    fallbackVerticalOffset = 1.25f;
                    fallbackWoodCost = stableWoodCost;
                    fallbackInteractionRange = stableInteractionRange;
                    break;
                default:
                    fallbackSize = Vector3.one;
                    fallbackColor = Color.white;
                    fallbackVerticalOffset = 0f;
                    fallbackWoodCost = 0;
                    fallbackInteractionRange = 0f;
                    break;
            }

            BuildingDefinition definition = GetBuildingDefinition(type);
            if (definition == null)
            {
                return new ResolvedBuilding(
                    fallbackPrimitive,
                    fallbackSize,
                    fallbackColor,
                    fallbackVerticalOffset,
                    fallbackWoodCost,
                    fallbackInteractionRange);
            }

            return new ResolvedBuilding(
                definition.PrimitiveType,
                definition.VisualSize,
                definition.VisualColor,
                definition.VerticalOffset,
                definition.WoodCost,
                definition.InteractionRange);
        }

        /// <summary>
        /// Gets the data for all buildings placed by this manager.
        /// </summary>
        public IReadOnlyList<BuildingData> Buildings => _buildings;

        /// <summary>
        /// Gets the single Home managed by this player.
        /// </summary>
        public HomeBuilding Home => _homes.Count > 0 ? _homes[0] : null;

        /// <summary>
        /// Gets whether this clan has a stable.
        /// </summary>
        public bool HasStable => _stableObject != null;

        /// <summary>
        /// Gets the current horse limit from the NPC manager that creates the houses.
        /// </summary>
        public int HorseLimit => (npcManager != null ? npcManager.MaleNpcCount : 0) + 1;

        /// <summary>
        /// Gets the number of placed NPC houses.
        /// </summary>
        public int NpcHouseCount
        {
            get
            {
                int count = 0;
                foreach (BuildingData building in _buildings)
                {
                    if (building.Type == BuildingType.NpcHouse)
                    {
                        count++;
                    }
                }
                return count;
            }
        }

        private void Awake()
        {
            _saveManager = GetComponent<GameSaveManager>();

            if (playerTransform == null)
            {
                playerTransform = transform;
            }

            if (playerMover == null)
            {
                playerMover = GetComponent<ThirdPersonLandMover>();
            }

            if (playerGatherer == null)
            {
                playerGatherer = GetComponent<PlayerGatherer>();
            }

            if (npcManager == null)
            {
                npcManager = GetComponent<NpcManager>();
            }

            if (landPurchaseManager == null)
            {
                landPurchaseManager = FindAnyObjectByType<LandPurchaseManager>();
            }

            if (playerMover == null)
            {
                Debug.LogError("BuildManager requires a ThirdPersonLandMover reference.", this);
            }

            if (playerGatherer == null)
            {
                Debug.LogError("BuildManager requires a PlayerGatherer reference.", this);
            }

            if (landPurchaseManager == null)
            {
                Debug.LogError("BuildManager requires a LandPurchaseManager reference.", this);
            }

            if (_saveManager == null)
            {
                Debug.LogError("BuildManager requires a GameSaveManager reference.", this);
            }

            _homes.AddRange(FindObjectsByType<HomeBuilding>(FindObjectsInactive.Include));
        }

        private void Update()
        {
            if (playerMover == null || playerGatherer == null)
            {
                return;
            }

            Keyboard keyboard = Keyboard.current;
            if (keyboard == null)
            {
                return;
            }

            if (playerMover.IsDragonActive)
            {
                if (keyboard.bKey.wasPressedThisFrame ||
                    keyboard.nKey.wasPressedThisFrame ||
                    keyboard.uKey.wasPressedThisFrame ||
                    keyboard.gKey.wasPressedThisFrame)
                {
                    Civilization.UI.PlayerVitalsHud.ShowRefusedAction("Dismiss the Dragon first");
                }

                return;
            }

            if (keyboard.bKey.wasPressedThisFrame)
            {
                PlaceHome();
            }

            if (keyboard.nKey.wasPressedThisFrame)
            {
                PlaceNpcHouse();
            }

            if (keyboard.uKey.wasPressedThisFrame)
            {
                TryUpgradeClan();
            }

            if (keyboard.gKey.wasPressedThisFrame)
            {
                PlaceStable();
            }
        }

        private void PlaceHome()
        {
            if (IsBuildActionBlockedByDragon())
            {
                return;
            }

            if (_homes.Count > 0)
            {
                Debug.LogWarning("Only one Home is allowed.", this);
                return;
            }

            if (landPurchaseManager == null)
            {
                Debug.LogError("Cannot place a Home without a LandPurchaseManager reference.", this);
                return;
            }

            Vector3 forward = GetFlatForward();
            Vector3 groundPosition = GetGroundPosition(forward);
            if (IsPlacementConflictingWithDragon(groundPosition))
            {
                return;
            }

            if (!landPurchaseManager.TryGetHexAt(groundPosition, out HexCoord homeHex))
            {
                Debug.Log("Cannot place a Home outside the hex grid.", this);
                return;
            }

            ResolvedBuilding homeConfig = ResolveBuilding(BuildingType.Home);
            int homeWoodCost = homeConfig.WoodCost;
            if (!freeBuildForTesting && !TryPayWood(homeWoodCost))
            {
                return;
            }

            Vector3 position = groundPosition + Vector3.up * homeConfig.VerticalOffset;
            Quaternion rotation = Quaternion.LookRotation(forward, Vector3.up);

            GameObject homeObject = CreateHomeObject(homeConfig, position, rotation);

            if (!landPurchaseManager.TryClaimHexForHome(homeHex, playerMover.State.OwnerId))
            {
                Destroy(homeObject);
                if (!freeBuildForTesting && !playerGatherer.Inventory.TryAdd(ItemIds.Wood, homeWoodCost))
                {
                    Debug.LogError("Failed to refund the Home cost after the hex claim failed.", this);
                }

                Debug.LogError($"Failed to claim the Home hex {homeHex}.", this);
                return;
            }

            HomeBuilding home = homeObject.AddComponent<HomeBuilding>();
            _homes.Add(home);
            playerMover.State.HomePosition = homeObject.transform.position;
            playerMover.State.HasHome = true;
            AddBuildingData(BuildingType.Home, homeObject.transform);
            _saveManager?.SaveNow();
        }

        /// <summary>
        /// Recreates the saved Home without charging resources or claiming land again.
        /// </summary>
        public void RestoreHomeFromState(GameState gameState)
        {
            if (gameState == null)
            {
                throw new System.ArgumentNullException(nameof(gameState));
            }

            HomeBuilding[] existingHomes = FindObjectsByType<HomeBuilding>(FindObjectsInactive.Include);
            foreach (HomeBuilding existingHome in existingHomes)
            {
                if (existingHome != null)
                {
                    existingHome.gameObject.SetActive(false);
                    Destroy(existingHome.gameObject);
                }
            }

            _homes.Clear();
            _buildings.RemoveAll(building => building.Type == BuildingType.Home);
            if (!gameState.HasHome)
            {
                return;
            }

            GameObject homeObject = CreateHomeObject(
                ResolveBuilding(BuildingType.Home),
                gameState.HomePosition,
                Quaternion.identity);
            HomeBuilding home = homeObject.AddComponent<HomeBuilding>();
            _homes.Add(home);
            AddBuildingData(BuildingType.Home, homeObject.transform);
        }

        /// <summary>
        /// Recreates NPC houses and NPC pairs from saved positions without charging resources.
        /// Returns whether the persisted male NPC identities changed.
        /// </summary>
        public bool RestoreNpcHousesFromState(GameState gameState)
        {
            if (gameState == null)
            {
                throw new System.ArgumentNullException(nameof(gameState));
            }

            _buildings.RemoveAll(building => building.Type == BuildingType.NpcHouse);

            if (npcManager == null)
            {
                Debug.LogError("Cannot restore NPC houses without an NpcManager reference.", this);
                return false;
            }

            npcManager.ClearNpcs();
            for (int i = transform.childCount - 1; i >= 0; i--)
            {
                Transform child = transform.GetChild(i);
                if (child.name == "NPC House")
                {
                    child.gameObject.SetActive(false);
                    Destroy(child.gameObject);
                }
            }

            GameObject[] existingHouses = GameObject.FindGameObjectsWithTag("Untagged");
            foreach (GameObject existingHouse in existingHouses)
            {
                if (existingHouse != null &&
                    existingHouse.name == "NPC House" &&
                    existingHouse.transform.parent == null)
                {
                    existingHouse.SetActive(false);
                    Destroy(existingHouse);
                }
            }

            gameState.EnsureInitialized();
            var savedIdentitiesByHouse = new Dictionary<Vector3, string>();
            var savedHousePositions = new HashSet<Vector3>();
            for (int i = 0; i < gameState.NpcIdentities.Count; i++)
            {
                NpcIdentityRecord record = gameState.NpcIdentities[i];
                if (record == null ||
                    string.IsNullOrWhiteSpace(record.StableId) ||
                    !IsFinite(record.HousePosition) ||
                    !savedHousePositions.Add(record.HousePosition))
                {
                    continue;
                }

                savedIdentitiesByHouse[record.HousePosition] = record.StableId.Trim();
            }

            var uniquePositions = new HashSet<Vector3>();
            var usedStableIds = new HashSet<string>(System.StringComparer.Ordinal);
            var restoredIdentities = new List<NpcIdentityRecord>();
            bool identitiesChanged = false;
            int restoreLimit = Mathf.Clamp(gameState.ClanLevel, 1, 3);
            foreach (Vector3 savedPosition in gameState.NpcHousePositions)
            {
                if (NpcHouseCount >= restoreLimit ||
                    !IsFinite(savedPosition) ||
                    !uniquePositions.Add(savedPosition))
                {
                    continue;
                }

                string stableId = null;
                if (savedIdentitiesByHouse.TryGetValue(savedPosition, out string savedStableId) &&
                    usedStableIds.Add(savedStableId))
                {
                    stableId = savedStableId;
                }
                else
                {
                    identitiesChanged = true;
                }

                Quaternion rotation = Quaternion.identity;
                GameObject houseObject = CreateNpcHouseObject(
                    ResolveBuilding(BuildingType.NpcHouse),
                    savedPosition,
                    rotation);
                AddBuildingData(BuildingType.NpcHouse, houseObject.transform);
                string assignedStableId = npcManager.SpawnNpcsForHouse(
                    savedPosition,
                    gameState.OwnerId,
                    stableId);
                usedStableIds.Add(assignedStableId);
                restoredIdentities.Add(new NpcIdentityRecord
                {
                    StableId = assignedStableId,
                    HousePosition = savedPosition
                });
            }

            gameState.NpcHousePositions.Clear();
            foreach (BuildingData building in _buildings)
            {
                if (building.Type == BuildingType.NpcHouse &&
                    !gameState.NpcHousePositions.Contains(building.Position))
                {
                    gameState.NpcHousePositions.Add(building.Position);
                }
            }

            if (restoredIdentities.Count != gameState.NpcIdentities.Count)
            {
                identitiesChanged = true;
            }
            else
            {
                for (int i = 0; i < restoredIdentities.Count; i++)
                {
                    NpcIdentityRecord existing = gameState.NpcIdentities[i];
                    NpcIdentityRecord restored = restoredIdentities[i];
                    if (existing == null ||
                        existing.StableId != restored.StableId ||
                        existing.HousePosition != restored.HousePosition)
                    {
                        identitiesChanged = true;
                        break;
                    }
                }
            }

            if (identitiesChanged)
            {
                gameState.NpcIdentities.Clear();
                gameState.NpcIdentities.AddRange(restoredIdentities);
            }

            return identitiesChanged;
        }

        /// <summary>
        /// Recreates the saved stable and passive owned-horse visuals without charging resources.
        /// </summary>
        public void RestoreStableFromState(GameState gameState)
        {
            if (gameState == null)
            {
                throw new System.ArgumentNullException(nameof(gameState));
            }

            ClearStable();
            if (!gameState.HasStable)
            {
                return;
            }

            SetStableObject(CreateStableObject(
                ResolveBuilding(BuildingType.Stable),
                gameState.StablePosition,
                Quaternion.identity));
            AddBuildingData(BuildingType.Stable, _stableObject.transform);
            RefreshStableHorseVisuals(gameState);
        }

        /// <summary>
        /// Gets whether the supplied position is within the configured horizontal range of the barn or corral.
        /// </summary>
        public bool IsNearStable(Vector3 worldPosition)
        {
            if (_stableObject == null || !IsFinite(worldPosition))
            {
                return false;
            }

            float interactionRange = ResolveBuilding(BuildingType.Stable).InteractionRange;
            float maxDistanceSqr = interactionRange * interactionRange;
            if (_stableBarn != null &&
                HorizontalDistanceSqrToFootprint(worldPosition, _stableBarn) <= maxDistanceSqr)
            {
                return true;
            }

            return _stableCorral != null &&
                   HorizontalDistanceSqrToFootprint(worldPosition, _stableCorral) <= maxDistanceSqr;
        }

        /// <summary>
        /// Rebuilds the passive horse visuals shown at the stable from GameState.
        /// </summary>
        public void RefreshStableHorseVisuals(GameState gameState)
        {
            if (gameState == null)
            {
                throw new System.ArgumentNullException(nameof(gameState));
            }

            _stableCorral = null;
            if (_stableHorsesRoot != null)
            {
                _stableHorsesRoot.SetActive(false);
                Destroy(_stableHorsesRoot);
                _stableHorsesRoot = null;
            }

            if (_stableObject == null)
            {
                return;
            }

            gameState.EnsureInitialized();
            _stableHorsesRoot = new GameObject("Stable Horses");
            _stableHorsesRoot.transform.SetParent(_stableObject.transform, false);

            int horseCount = gameState.OwnedHorses.Count;
            if (horseCount == 0)
            {
                return;
            }

            int rows = Mathf.CeilToInt(horseCount / 3f);
            float corralLength = 2.4f + (rows - 1) * 1.8f;
            GameObject corralVisual = CreateVisualCube(
                _stableHorsesRoot.transform,
                "Stable Corral",
                new Vector3(0f, -1.2f, 2.1f + corralLength * 0.5f),
                new Vector3(8f, 0.1f, corralLength),
                new Color(0.68f, 0.52f, 0.3f),
                false);
            _stableCorral = corralVisual.transform;

            string mountedHorseId = playerMover != null && playerMover.IsMounted
                ? playerMover.MountedHorseId
                : "";
            for (int i = 0; i < horseCount; i++)
            {
                int column = i % 3;
                int row = i / 3;
                MonsterData horse = gameState.OwnedHorses[i];
                string horseName = horse != null && !string.IsNullOrEmpty(horse.Id)
                    ? $"Stable Horse {horse.Id}"
                    : $"Stable Horse {i + 1}";
                GameObject horseVisual = CreateVisualCube(
                    _stableHorsesRoot.transform,
                    horseName,
                    new Vector3((column - 1) * 2.4f, -0.65f, 3.2f + row * 1.8f),
                    new Vector3(1.5f, 1.2f, 2f),
                    new Color(0.48f, 0.27f, 0.12f),
                    false);
                horseVisual.transform.localRotation = Quaternion.Euler(0f, 90f, 0f);
                if (!string.IsNullOrEmpty(mountedHorseId) &&
                    horse != null &&
                    string.Equals(horse.Id, mountedHorseId, System.StringComparison.Ordinal))
                {
                    horseVisual.SetActive(false);
                }
            }
        }

        /// <summary>
        /// Refreshes the rider cube and stable horse visuals for the current mounted state.
        /// </summary>
        public void RefreshHorseRidingVisuals(GameState gameState)
        {
            if (_mountedHorseVisual != null)
            {
                _mountedHorseVisual.SetActive(false);
                Destroy(_mountedHorseVisual);
                _mountedHorseVisual = null;
            }

            if (playerMover != null && playerMover.IsMounted && playerTransform != null)
            {
                _mountedHorseVisual = CreateVisualCube(
                    playerTransform,
                    "Mounted Horse",
                    new Vector3(0f, -0.65f, 0f),
                    new Vector3(0.9f, 0.7f, 1.6f),
                    new Color(0.48f, 0.27f, 0.12f),
                    false);
            }

            RefreshStableHorseVisuals(gameState);
        }

        private void ClearStable()
        {
            if (_stableObject != null)
            {
                _stableObject.SetActive(false);
                Destroy(_stableObject);
            }

            _stableObject = null;
            _stableBarn = null;
            _stableCorral = null;
            _stableHorsesRoot = null;
            _buildings.RemoveAll(building => building.Type == BuildingType.Stable);
        }

        private void SetStableObject(GameObject stableObject)
        {
            _stableObject = stableObject;
            _stableBarn = stableObject != null ? stableObject.transform.Find("Stable Barn") : null;
        }

        private void PlaceStable()
        {
            if (IsBuildActionBlockedByDragon())
            {
                return;
            }

            if (playerMover == null || landPurchaseManager == null)
            {
                Debug.LogError("Stable placement requires player and land references.", this);
                return;
            }

            GameState state = playerMover.State;
            if (Home == null || !state.HasHome)
            {
                Debug.Log("A main Home is required before placing a Stable.", this);
                Civilization.UI.PlayerVitalsHud.ShowRefusedAction("Place Home first");
                return;
            }

            if (HasStable || state.HasStable)
            {
                Debug.Log("Only one Stable is allowed per clan.", this);
                Civilization.UI.PlayerVitalsHud.ShowRefusedAction("Stable already built");
                return;
            }

            Vector3 forward = GetFlatForward();
            Vector3 groundPosition = GetGroundPosition(forward);
            if (IsPlacementConflictingWithDragon(groundPosition))
            {
                return;
            }

            if (!landPurchaseManager.TryGetHexAt(groundPosition, out HexCoord stableHex) ||
                !landPurchaseManager.IsHexOwned(stableHex))
            {
                Debug.Log("The Stable must be placed on owned land.", this);
                Civilization.UI.PlayerVitalsHud.ShowRefusedAction("Stable needs owned land");
                return;
            }

            ResolvedBuilding stableConfig = ResolveBuilding(BuildingType.Stable);
            if (!freeBuildForTesting && !TryPayWood(stableConfig.WoodCost))
            {
                return;
            }

            Vector3 position = groundPosition + Vector3.up * stableConfig.VerticalOffset;
            Quaternion rotation = Quaternion.LookRotation(forward, Vector3.up);
            SetStableObject(CreateStableObject(stableConfig, position, rotation));
            state.HasStable = true;
            state.StablePosition = position;
            AddBuildingData(BuildingType.Stable, _stableObject.transform);
            RefreshStableHorseVisuals(state);
            _saveManager?.SaveNow();
        }

        private static GameObject CreateStableObject(
            ResolvedBuilding config,
            Vector3 position,
            Quaternion rotation)
        {
            GameObject stableObject = new GameObject("Stable");
            stableObject.transform.SetPositionAndRotation(position, rotation);
            CreateVisualPrimitive(
                config.PrimitiveType,
                stableObject.transform,
                "Stable Barn",
                Vector3.zero,
                config.VisualSize,
                config.VisualColor);
            return stableObject;
        }

        private static GameObject CreateVisualCube(
            Transform parent,
            string objectName,
            Vector3 localPosition,
            Vector3 localScale,
            Color color,
            bool keepCollider = true)
        {
            return CreateVisualPrimitive(
                PrimitiveType.Cube,
                parent,
                objectName,
                localPosition,
                localScale,
                color,
                keepCollider);
        }

        private static GameObject CreateVisualPrimitive(
            PrimitiveType primitiveType,
            Transform parent,
            string objectName,
            Vector3 localPosition,
            Vector3 localScale,
            Color color,
            bool keepCollider = true)
        {
            GameObject visual = GameObject.CreatePrimitive(primitiveType);
            visual.name = objectName;
            visual.transform.SetParent(parent, false);
            visual.transform.localPosition = localPosition;
            visual.transform.localScale = localScale;
            visual.GetComponent<Renderer>().material.color = color;
            if (!keepCollider)
            {
                Collider visualCollider = visual.GetComponent<Collider>();
                if (visualCollider != null)
                {
                    visualCollider.enabled = false;
                    Destroy(visualCollider);
                }
            }
            return visual;
        }

        private static GameObject CreateBuildingObject(
            ResolvedBuilding config,
            string objectName,
            Vector3 position,
            Quaternion rotation)
        {
            GameObject buildingObject = GameObject.CreatePrimitive(config.PrimitiveType);
            buildingObject.name = objectName;
            buildingObject.transform.SetPositionAndRotation(position, rotation);
            buildingObject.transform.localScale = config.VisualSize;
            buildingObject.GetComponent<Renderer>().material.color = config.VisualColor;
            return buildingObject;
        }

        private static GameObject CreateHomeObject(
            ResolvedBuilding config,
            Vector3 position,
            Quaternion rotation)
        {
            return CreateBuildingObject(config, "Home", position, rotation);
        }

        private static GameObject CreateNpcHouseObject(
            ResolvedBuilding config,
            Vector3 position,
            Quaternion rotation)
        {
            return CreateBuildingObject(config, "NPC House", position, rotation);
        }

        /// <summary>
        /// Creates a wall visual spanning the supplied hex edge.
        /// </summary>
        public static GameObject CreateWallSegment(
            Vector3 start,
            Vector3 end,
            BuildingDefinition definition = null)
        {
            Vector3 wallSize = definition != null
                ? definition.VisualSize
                : new Vector3(0.5f, 2f, 1f);
            float wallHeight = wallSize.y;
            float wallThickness = wallSize.x;
            Color wallColor = definition != null
                ? definition.VisualColor
                : new Color(0.48f, 0.49f, 0.5f);
            PrimitiveType wallPrimitive = definition != null
                ? definition.PrimitiveType
                : PrimitiveType.Cube;
            Vector3 direction = end - start;
            float length = direction.magnitude;
            if (length <= 0f)
            {
                throw new System.ArgumentException("Wall edge endpoints must be different.", nameof(end));
            }

            GameObject wallObject = GameObject.CreatePrimitive(wallPrimitive);
            wallObject.name = "Territory Wall";
            wallObject.transform.SetPositionAndRotation(
                (start + end) * 0.5f + Vector3.up * (wallHeight * 0.5f),
                Quaternion.LookRotation(direction / length, Vector3.up));
            wallObject.transform.localScale = new Vector3(wallThickness, wallHeight, length + wallThickness);
            wallObject.GetComponent<Renderer>().material.color = wallColor;
            return wallObject;
        }

        private void PlaceNpcHouse()
        {
            if (IsBuildActionBlockedByDragon())
            {
                return;
            }

            if (npcManager == null)
            {
                Debug.LogError("NPC House placement requires an NpcManager reference.", this);
                return;
            }

            if (Home == null || !playerMover.State.HasHome)
            {
                Debug.Log("A main Home is required before placing an NPC house.", this);
                Civilization.UI.PlayerVitalsHud.ShowRefusedAction("Place Home first");
                return;
            }

            if (NpcHouseCount >= playerMover.State.ClanLevel)
            {
                Debug.Log($"NPC house limit reached for clan level {playerMover.State.ClanLevel}.", this);
                Civilization.UI.PlayerVitalsHud.ShowRefusedAction("House limit reached");
                return;
            }

            Vector3 forward = GetFlatForward();
            Vector3 groundPosition = GetGroundPosition(forward);
            if (IsPlacementConflictingWithDragon(groundPosition))
            {
                return;
            }

            if (!landPurchaseManager.TryGetHexAt(groundPosition, out HexCoord houseHex) ||
                !landPurchaseManager.IsHexOwned(houseHex))
            {
                Debug.Log("NPC houses must be placed on owned land.", this);
                return;
            }

            int npcHouseCost = Pricing.NpcHouseWoodCost;
            int currentWood = playerGatherer.Inventory.GetAmount(ItemIds.Wood);
            bool spendSucceeded = true;
            if (!freeBuildForTesting)
            {
                spendSucceeded = TryPayWood(npcHouseCost);
            }

            Debug.Log(
                $"N house placement: freeBuildForTesting={freeBuildForTesting}, " +
                $"Wood={currentWood}, cost={npcHouseCost}, Spend={(freeBuildForTesting ? "bypassed" : spendSucceeded.ToString())}",
                this);

            if (!spendSucceeded)
            {
                return;
            }

            ResolvedBuilding npcHouseConfig = ResolveBuilding(BuildingType.NpcHouse);
            Vector3 position = groundPosition + Vector3.up * npcHouseConfig.VerticalOffset;
            Quaternion rotation = Quaternion.LookRotation(forward, Vector3.up);
            GameObject houseObject = CreateNpcHouseObject(npcHouseConfig, position, rotation);

            AddBuildingData(BuildingType.NpcHouse, houseObject.transform);
            playerMover.State.EnsureInitialized();
            string maleStableId = npcManager.SpawnNpcsForHouse(position, playerMover.State.OwnerId);
            playerMover.State.NpcIdentities.Add(new NpcIdentityRecord
            {
                StableId = maleStableId,
                HousePosition = position
            });
            if (!playerMover.State.NpcHousePositions.Contains(position))
            {
                playerMover.State.NpcHousePositions.Add(position);
            }
            _saveManager?.SaveNow();
        }

        /// <summary>
        /// Attempts to upgrade the clan using owned land and Wood requirements.
        /// </summary>
        public bool TryUpgradeClan()
        {
            if (IsBuildActionBlockedByDragon())
            {
                return false;
            }

            if (playerMover == null)
            {
                return false;
            }

            GameState state = playerMover.State;
            if (state.ClanLevel >= 3)
            {
                Debug.Log("Clan level is already at the maximum.", this);
                return false;
            }

            if (!Pricing.CanUpgradeClanByLand(
                    state.ClanLevel,
                    state.OwnedHexes.Count,
                    out int requiredHexes,
                    out int requiredWood))
            {
                Debug.Log($"Clan upgrade requires {requiredHexes} owned hexes.", this);
                return false;
            }

            if (!freeBuildForTesting && !TryPayWood(requiredWood))
            {
                return false;
            }

            state.ClanLevel++;
            Debug.Log($"Clan upgraded to level {state.ClanLevel}.", this);
            _saveManager?.SaveNow();
            return true;
        }

        private bool TryPayWood(int amount)
        {
            if (!playerGatherer.Inventory.Spend(ResourceCosts.ForWood(amount)))
            {
                Debug.LogWarning($"Not enough Wood to build. Required: {amount}.", this);
                Civilization.UI.PlayerVitalsHud.ShowRefusedAction("Not enough resources");
                return false;
            }

            Debug.Log($"Inventory: {playerGatherer.Inventory}", this);
            return true;
        }

        private Vector3 GetFlatForward()
        {
            Vector3 forward = playerTransform.forward;
            forward.y = 0f;

            if (forward.sqrMagnitude < 0.001f)
            {
                return Vector3.forward;
            }

            return forward.normalized;
        }

        private Vector3 GetGroundPosition(Vector3 forward)
        {
            Vector3 groundPosition = playerTransform.position + forward * placementDistance;
            groundPosition.y = playerTransform.position.y;
            return groundPosition;
        }

        private void AddBuildingData(BuildingType type, Transform buildingTransform)
        {
            _buildings.Add(new BuildingData
            {
                Type = type,
                Position = buildingTransform.position,
                Rotation = buildingTransform.rotation,
                OwnerId = playerMover.State.OwnerId
            });
        }

        private bool IsBuildActionBlockedByDragon()
        {
            if (playerMover == null || !playerMover.IsDragonActive)
            {
                return false;
            }

            Civilization.UI.PlayerVitalsHud.ShowRefusedAction("Dismiss the Dragon first");
            return true;
        }

        private bool IsPlacementConflictingWithDragon(Vector3 groundPosition)
        {
            DragonFlightController dragon = playerMover != null ? playerMover.DragonController : null;
            if (dragon == null || !dragon.IsPositionNearActiveDragon(groundPosition))
            {
                return false;
            }

            Civilization.UI.PlayerVitalsHud.ShowRefusedAction("Too close to the Dragon");
            return true;
        }

        private static float HorizontalDistanceSqrToFootprint(Vector3 worldPosition, Transform footprint)
        {
            Vector3 delta = worldPosition - footprint.position;
            Vector3 right = footprint.right;
            Vector3 forward = footprint.forward;
            right.y = 0f;
            forward.y = 0f;
            if (right.sqrMagnitude > 0.0001f)
            {
                right.Normalize();
            }

            if (forward.sqrMagnitude > 0.0001f)
            {
                forward.Normalize();
            }

            float localX = Vector3.Dot(delta, right);
            float localZ = Vector3.Dot(delta, forward);
            Vector3 scale = footprint.lossyScale;
            float dx = Mathf.Max(0f, Mathf.Abs(localX) - Mathf.Abs(scale.x) * 0.5f);
            float dz = Mathf.Max(0f, Mathf.Abs(localZ) - Mathf.Abs(scale.z) * 0.5f);
            return dx * dx + dz * dz;
        }

        private static bool IsFinite(Vector3 value)
        {
            return float.IsFinite(value.x) &&
                   float.IsFinite(value.y) &&
                   float.IsFinite(value.z);
        }

    }
}
