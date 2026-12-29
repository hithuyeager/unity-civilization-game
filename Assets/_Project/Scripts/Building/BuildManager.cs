using System.Collections.Generic;
using Civilization.Clan;
using Civilization.Core;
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
        private const int HomeWoodCost = 10;
        [SerializeField] private Transform playerTransform;
        [SerializeField] private ThirdPersonLandMover playerMover;
        [SerializeField] private PlayerGatherer playerGatherer;
        [SerializeField] private NpcManager npcManager;
        [SerializeField] private LandPurchaseManager landPurchaseManager;
        [SerializeField] private DogRaidDirector raidDirector;
        [SerializeField, Min(0.5f)] private float placementDistance = 3f;
        [SerializeField] private bool freeBuildForTesting = true;
        [SerializeField, Min(0)] private int npcHouseWoodCost = 15;
        [SerializeField, Min(1)] private int level2OwnedHexes = 2;
        [SerializeField, Min(0)] private int level2WoodCost = 20;
        [SerializeField, Min(1)] private int level3OwnedHexes = 4;
        [SerializeField, Min(0)] private int level3WoodCost = 40;

        private readonly List<BuildingData> _buildings = new();
        private readonly List<HomeBuilding> _homes = new();
        private GameSaveManager _saveManager;

        /// <summary>
        /// Gets the data for all buildings placed by this manager.
        /// </summary>
        public IReadOnlyList<BuildingData> Buildings => _buildings;

        /// <summary>
        /// Gets the single Home managed by this player.
        /// </summary>
        public HomeBuilding Home => _homes.Count > 0 ? _homes[0] : null;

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

            if (raidDirector == null)
            {
                raidDirector = FindAnyObjectByType<DogRaidDirector>();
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
        }

        private void PlaceHome()
        {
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
            if (!landPurchaseManager.TryGetHexAt(groundPosition, out HexCoord homeHex))
            {
                Debug.Log("Cannot place a Home outside the hex grid.", this);
                return;
            }

            if (!freeBuildForTesting && !TryPayWood(HomeWoodCost))
            {
                return;
            }

            Vector3 position = groundPosition + Vector3.up * 1.5f;
            Quaternion rotation = Quaternion.LookRotation(forward, Vector3.up);

            GameObject homeObject = CreateHomeObject(position, rotation);

            if (!landPurchaseManager.TryClaimHexForHome(homeHex, playerMover.State.OwnerId))
            {
                Destroy(homeObject);
                if (!freeBuildForTesting && !playerGatherer.Inventory.TryAdd(ItemIds.Wood, HomeWoodCost))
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
            raidDirector?.NotifyHomePlaced();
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

            GameObject homeObject = CreateHomeObject(gameState.HomePosition, Quaternion.identity);
            HomeBuilding home = homeObject.AddComponent<HomeBuilding>();
            _homes.Add(home);
            AddBuildingData(BuildingType.Home, homeObject.transform);
        }

        /// <summary>
        /// Recreates NPC houses and NPC pairs from saved positions without charging resources.
        /// </summary>
        public void RestoreNpcHousesFromState(GameState gameState)
        {
            if (gameState == null)
            {
                throw new System.ArgumentNullException(nameof(gameState));
            }

            _buildings.RemoveAll(building => building.Type == BuildingType.NpcHouse);

            if (npcManager == null)
            {
                Debug.LogError("Cannot restore NPC houses without an NpcManager reference.", this);
                return;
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
            var uniquePositions = new HashSet<Vector3>();
            int restoreLimit = Mathf.Clamp(gameState.ClanLevel, 1, 3);
            foreach (Vector3 savedPosition in gameState.NpcHousePositions)
            {
                if (NpcHouseCount >= restoreLimit ||
                    !IsFinite(savedPosition) ||
                    !uniquePositions.Add(savedPosition))
                {
                    continue;
                }

                Quaternion rotation = Quaternion.identity;
                GameObject houseObject = CreateNpcHouseObject(savedPosition, rotation);
                AddBuildingData(BuildingType.NpcHouse, houseObject.transform);
                npcManager.SpawnNpcsForHouse(savedPosition, gameState.OwnerId);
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
        }

        private static GameObject CreateHomeObject(Vector3 position, Quaternion rotation)
        {
            GameObject homeObject = GameObject.CreatePrimitive(PrimitiveType.Cube);
            homeObject.name = "Home";
            homeObject.transform.SetPositionAndRotation(position, rotation);
            homeObject.transform.localScale = new Vector3(4f, 3f, 4f);
            homeObject.GetComponent<Renderer>().material.color = new Color(0.78f, 0.42f, 0.2f);
            return homeObject;
        }

        private static GameObject CreateNpcHouseObject(Vector3 position, Quaternion rotation)
        {
            GameObject houseObject = GameObject.CreatePrimitive(PrimitiveType.Cube);
            houseObject.name = "NPC House";
            houseObject.transform.SetPositionAndRotation(position, rotation);
            houseObject.transform.localScale = new Vector3(3f, 2.5f, 3f);
            houseObject.GetComponent<Renderer>().material.color = new Color(0.35f, 0.62f, 0.55f);
            return houseObject;
        }

        /// <summary>
        /// Creates a wall visual spanning the supplied hex edge.
        /// </summary>
        public static GameObject CreateWallSegment(Vector3 start, Vector3 end)
        {
            const float wallHeight = 2f;
            const float wallThickness = 0.5f;
            Vector3 direction = end - start;
            float length = direction.magnitude;
            if (length <= 0f)
            {
                throw new System.ArgumentException("Wall edge endpoints must be different.", nameof(end));
            }

            GameObject wallObject = GameObject.CreatePrimitive(PrimitiveType.Cube);
            wallObject.name = "Territory Wall";
            wallObject.transform.SetPositionAndRotation(
                (start + end) * 0.5f + Vector3.up * (wallHeight * 0.5f),
                Quaternion.LookRotation(direction / length, Vector3.up));
            wallObject.transform.localScale = new Vector3(wallThickness, wallHeight, length + wallThickness);
            wallObject.GetComponent<Renderer>().material.color = new Color(0.48f, 0.49f, 0.5f);
            return wallObject;
        }

        private void PlaceNpcHouse()
        {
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
            if (!landPurchaseManager.TryGetHexAt(groundPosition, out HexCoord houseHex) ||
                !landPurchaseManager.IsHexOwned(houseHex))
            {
                Debug.Log("NPC houses must be placed on owned land.", this);
                return;
            }

            int currentWood = playerGatherer.Inventory.GetAmount(ItemIds.Wood);
            bool spendSucceeded = true;
            if (!freeBuildForTesting)
            {
                spendSucceeded = TryPayWood(npcHouseWoodCost);
            }

            Debug.Log(
                $"N house placement: freeBuildForTesting={freeBuildForTesting}, " +
                $"Wood={currentWood}, cost={npcHouseWoodCost}, Spend={(freeBuildForTesting ? "bypassed" : spendSucceeded.ToString())}",
                this);

            if (!spendSucceeded)
            {
                return;
            }

            Vector3 position = groundPosition + Vector3.up * 1.25f;
            Quaternion rotation = Quaternion.LookRotation(forward, Vector3.up);
            GameObject houseObject = CreateNpcHouseObject(position, rotation);

            AddBuildingData(BuildingType.NpcHouse, houseObject.transform);
            npcManager.SpawnNpcsForHouse(position, playerMover.State.OwnerId);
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

            int requiredHexes;
            int requiredWood;
            if (state.ClanLevel == 1)
            {
                requiredHexes = level2OwnedHexes;
                requiredWood = level2WoodCost;
            }
            else
            {
                requiredHexes = level3OwnedHexes;
                requiredWood = level3WoodCost;
            }

            if (state.OwnedHexes.Count < requiredHexes)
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
            var cost = new Dictionary<string, int>
            {
                { ItemIds.Wood, amount }
            };
            if (!playerGatherer.Inventory.Spend(cost))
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

        private static bool IsFinite(Vector3 value)
        {
            return float.IsFinite(value.x) &&
                   float.IsFinite(value.y) &&
                   float.IsFinite(value.z);
        }

    }
}
