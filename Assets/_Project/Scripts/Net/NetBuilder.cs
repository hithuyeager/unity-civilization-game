using System.Collections.Generic;
using Civilization.Building;
using Civilization.Core;
using Civilization.Economy;
using Civilization.World;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Civilization.Net
{
    /// <summary>
    /// Lets each player place one Home with B and NPC houses with N. The server
    /// validates, charges Wood, and spawns them.
    /// </summary>
    [RequireComponent(typeof(NetResourceGatherer))]
    public sealed class NetBuilder : NetworkBehaviour
    {
        private const float MinDirectionSqr = 0.001f;
        private const float OverlapTolerance = 0.001f;
        private const float NpcHousePromptRange = 3.5f;
        private const float StableInteractionRange = 3.5f;
        private const float HouseMatchToleranceSqr = 0.0001f;
        private const int StableWoodCostFallback = 20;
        private const float StableVerticalOffset = 1.25f;
        private static readonly Vector3 StableVisualSize = new Vector3(4f, 2.5f, 3f);

        [SerializeField] private BuildingDefinition homeDefinition;
        [SerializeField] private GameObject netHomePrefab;
        [SerializeField] private BuildingDefinition npcHouseDefinition;
        [SerializeField] private GameObject netNpcHousePrefab;
        [SerializeField] private GameObject netStablePrefab;
        [SerializeField, Min(0.5f)] private float placementDistance = 3f;
        [SerializeField, Min(0)] private int stableWoodCost = StableWoodCostFallback;

        private static ServerRegistry s_serverRegistry;

        private readonly NetworkVariable<bool> _hasStable = new NetworkVariable<bool>(
            false,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server);

        private readonly NetworkVariable<int> _ownedHorseCount = new NetworkVariable<int>(
            0,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server);

        private readonly NetworkVariable<ulong> _stableNetworkObjectId = new NetworkVariable<ulong>(
            0UL,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server);

        private bool _hasHome;
        private Transform _stableVisualTransform;
        private ulong _renderedStableId;
        private int _renderedHorseCount = -1;
        private bool _renderedMounted;
        private GameObject _stableHorsesRoot;
        private NetPlayerCombat _combat;

        public bool HasStable => _hasStable.Value;
        public int OwnedHorseCount => _ownedHorseCount.Value;
        private ulong OwnOwnerKey => NetPlayerIdentity.ResolveOwnerKey(this);

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetServerRegistry()
        {
            if (s_serverRegistry != null)
            {
                s_serverRegistry.Detach();
                s_serverRegistry = null;
            }
        }

        private void Update()
        {
            if (!IsSpawned)
            {
                return;
            }

            UpdateStableVisuals();

            if (!IsOwner)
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
                PlaceHomeRpc();
            }

            if (keyboard.nKey.wasPressedThisFrame)
            {
                PlaceNpcHouseRpc();
            }

            if (keyboard.kKey.wasPressedThisFrame)
            {
                CycleNpcHouseGatherRpc();
            }

            if (keyboard.gKey.wasPressedThisFrame)
            {
                PlaceStableRpc();
            }
        }

        public override void OnNetworkSpawn()
        {
            _combat = GetComponent<NetPlayerCombat>();
            if (!IsServer)
            {
                return;
            }

            ServerRegistry registry = EnsureServerRegistry();
            _hasHome = registry.PlacedHomeOwners.Contains(OwnOwnerKey);
        }

        /// <summary>
        /// Server-only horse limit copied from BuildManager: male NPCs owned by this player plus one.
        /// </summary>
        public int ServerGetHorseLimit()
        {
            int maleCount = 0;
            NetNpc[] npcs = FindObjectsByType<NetNpc>(
                FindObjectsInactive.Exclude,
                FindObjectsSortMode.None);
            for (int i = 0; i < npcs.Length; i++)
            {
                NetNpc npc = npcs[i];
                if (npc == null || !npc.IsSpawned ||
                    npc.OwnerId.Value != OwnOwnerKey ||
                    npc.IsFemale.Value)
                {
                    continue;
                }

                maleCount++;
            }

            return maleCount + 1;
        }

        /// <summary>
        /// Server-only: increments the replicated owned horse count after a successful capture.
        /// </summary>
        public void ServerIncrementOwnedHorses()
        {
            if (!IsServer || !IsSpawned)
            {
                return;
            }

            _ownedHorseCount.Value++;
        }

        /// <summary>
        /// Server-only: whether the position is within stable interaction range of this player's Stable.
        /// </summary>
        public bool ServerIsNearOwnedStable(Vector3 worldPosition)
        {
            if (!IsServer || !IsSpawned || !_hasStable.Value || !IsFinite(worldPosition))
            {
                return false;
            }

            Transform stableTransform = FindStableTransform(_stableNetworkObjectId.Value);
            if (stableTransform == null)
            {
                return false;
            }

            Vector3 local = Quaternion.Inverse(stableTransform.rotation) * (worldPosition - stableTransform.position);
            float halfWidth = Mathf.Max(0f, StableVisualSize.x) * 0.5f;
            float halfDepth = Mathf.Max(0f, StableVisualSize.z) * 0.5f;
            float deltaX = Mathf.Max(0f, Mathf.Abs(local.x) - halfWidth);
            float deltaZ = Mathf.Max(0f, Mathf.Abs(local.z) - halfDepth);
            return deltaX * deltaX + deltaZ * deltaZ <= StableInteractionRange * StableInteractionRange;
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Owner)]
        private void PlaceHomeRpc()
        {
            if (!IsServer || !IsSpawned)
            {
                return;
            }

            ServerRegistry registry = EnsureServerRegistry();

            if (_hasHome || registry.PlacedHomeOwners.Contains(OwnOwnerKey))
            {
                RejectPlacement("you already placed a house.");
                return;
            }

            if (homeDefinition == null || netHomePrefab == null)
            {
                RejectPlacement("the server's Home definition or NetHome prefab is missing.", true);
                return;
            }

            NetResourceGatherer gatherer = GetComponent<NetResourceGatherer>();
            if (gatherer == null)
            {
                RejectPlacement("your player has no resource gatherer on the server.", true);
                return;
            }

            NetLandManager landManager = FindAnyObjectByType<NetLandManager>();
            if (landManager == null)
            {
                RejectPlacement("the land manager is not available on the server.", true);
                return;
            }

            NetworkManager manager = NetworkManager.Singleton;
            if (manager == null || !manager.IsListening || !manager.IsServer || manager.ShutdownInProgress)
            {
                return;
            }

            if (netHomePrefab.GetComponent<NetworkObject>() == null)
            {
                RejectPlacement("the NetHome prefab has no NetworkObject component.", true);
                return;
            }

            if (!manager.NetworkConfig.Prefabs.Contains(netHomePrefab))
            {
                RejectPlacement("the NetHome prefab is not registered as a NetworkPrefab.", true);
                return;
            }

            Vector3 forward = GetFlatForward();
            Vector3 groundPosition = transform.position + forward * placementDistance;
            groundPosition.y = transform.position.y;
            Vector3 position = groundPosition + Vector3.up * homeDefinition.VerticalOffset;
            Quaternion rotation = Quaternion.LookRotation(forward, Vector3.up);
            if (!IsFinite(position))
            {
                return;
            }

            if (!landManager.TryGetHexAt(position, out HexCoord houseHex))
            {
                RejectPlacement("the house position is outside the playable hex grid.");
                return;
            }

            if (!landManager.CanClaimHexForHouse(OwnOwnerKey, houseHex, out string landRejection))
            {
                RejectPlacement(landRejection);
                return;
            }

            HomeFootprint footprint = CreateFootprint(position, rotation, homeDefinition.VisualSize);
            if (registry.OverlapsAnyPlacedBuilding(footprint))
            {
                RejectPlacement("the house would overlap another building.");
                return;
            }

            if (!gatherer.TrySpend(ItemIds.Wood, BuildPricing.HomeWoodCost))
            {
                RejectPlacement(
                    $"your bag does not have enough Wood; {BuildPricing.HomeWoodCost} Wood is required.");
                return;
            }

            NetworkObject homeObject = NetworkObject.InstantiateAndSpawn(
                netHomePrefab,
                manager,
                position: position,
                rotation: rotation);
            if (homeObject == null)
            {
                RejectPlacement("the server failed to spawn the NetHome prefab after deducting Wood.", true);
                return;
            }

            if (!landManager.ClaimHexForHouse(OwnOwnerKey, houseHex, out string claimRejection))
            {
                Debug.LogError(
                    $"House was spawned for player {OwnOwnerKey}, but claiming hex {houseHex} failed: " +
                    claimRejection,
                    this);
            }

            _hasHome = true;
            registry.PlacedHomeOwners.Add(OwnOwnerKey);
            registry.PlacedBuildings.Add(footprint);
            registry.PlacedHomePlacements[OwnOwnerKey] =
                new HomePlacement(position, rotation, homeDefinition.VisualSize);
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Owner)]
        private void PlaceNpcHouseRpc()
        {
            if (!IsServer || !IsSpawned)
            {
                return;
            }

            ServerRegistry registry = EnsureServerRegistry();

            if (!registry.PlacedHomeOwners.Contains(OwnOwnerKey))
            {
                RejectPlacement("A main Home is required before placing an NPC house.");
                return;
            }

            List<Vector3> ownedNpcHouses = registry.GetOrCreateNpcHouses(OwnOwnerKey);
            int clanLevel = NetLandPlayer.GetServerClanLevel(OwnOwnerKey);
            if (ownedNpcHouses.Count >= clanLevel)
            {
                RejectPlacement($"NPC house limit reached for clan level {clanLevel}.");
                return;
            }

            if (npcHouseDefinition == null || netNpcHousePrefab == null)
            {
                RejectPlacement("the server's NPC House definition or NetNpcHouse prefab is missing.", true);
                return;
            }

            NetResourceGatherer gatherer = GetComponent<NetResourceGatherer>();
            if (gatherer == null)
            {
                RejectPlacement("your player has no resource gatherer on the server.", true);
                return;
            }

            NetLandManager landManager = FindAnyObjectByType<NetLandManager>();
            if (landManager == null)
            {
                RejectPlacement("the land manager is not available on the server.", true);
                return;
            }

            NetworkManager manager = NetworkManager.Singleton;
            if (manager == null || !manager.IsListening || !manager.IsServer || manager.ShutdownInProgress)
            {
                return;
            }

            if (netNpcHousePrefab.GetComponent<NetworkObject>() == null)
            {
                RejectPlacement("the NetNpcHouse prefab has no NetworkObject component.", true);
                return;
            }

            if (!manager.NetworkConfig.Prefabs.Contains(netNpcHousePrefab))
            {
                RejectPlacement("the NetNpcHouse prefab is not registered as a NetworkPrefab.", true);
                return;
            }

            NetNpcSpawner npcSpawner = manager.GetComponent<NetNpcSpawner>();
            if (npcSpawner == null)
            {
                npcSpawner = FindAnyObjectByType<NetNpcSpawner>();
            }

            if (npcSpawner == null)
            {
                RejectPlacement("the NPC spawner is not available on the server.", true);
                return;
            }

            if (!npcSpawner.TryValidateConfiguration(out string npcConfigurationError))
            {
                RejectPlacement(npcConfigurationError, true);
                return;
            }

            Vector3 forward = GetFlatForward();
            Vector3 groundPosition = transform.position + forward * placementDistance;
            groundPosition.y = transform.position.y;
            Vector3 position = groundPosition + Vector3.up * npcHouseDefinition.VerticalOffset;
            Quaternion rotation = Quaternion.LookRotation(forward, Vector3.up);
            if (!IsFinite(position))
            {
                return;
            }

            if (!landManager.TryGetHexAt(position, out HexCoord houseHex))
            {
                RejectPlacement("the NPC house position is outside the playable hex grid.");
                return;
            }

            if (!landManager.TryGetOwner(houseHex, out ulong hexOwnerId) || hexOwnerId != OwnOwnerKey)
            {
                RejectPlacement("NPC houses must be placed on owned land.");
                return;
            }

            HomeFootprint footprint = CreateFootprint(position, rotation, npcHouseDefinition.VisualSize);
            if (registry.OverlapsAnyPlacedBuilding(footprint))
            {
                RejectPlacement("the NPC house would overlap another building.");
                return;
            }

            int woodCost = npcHouseDefinition.WoodCost;
            if (!gatherer.TrySpend(ItemIds.Wood, woodCost))
            {
                RejectPlacement(
                    $"your bag does not have enough Wood; {woodCost} Wood is required.");
                return;
            }

            NetworkObject houseObject = NetworkObject.InstantiateAndSpawn(
                netNpcHousePrefab,
                manager,
                position: position,
                rotation: rotation);
            if (houseObject == null)
            {
                RejectPlacement("the server failed to spawn the NetNpcHouse prefab after deducting Wood.", true);
                return;
            }

            ownedNpcHouses.Add(position);
            registry.PlacedBuildings.Add(footprint);
            npcSpawner.SpawnNpcsForHouse(position, OwnOwnerKey);
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Owner)]
        private void PlaceStableRpc()
        {
            if (!IsServer || !IsSpawned)
            {
                return;
            }

            ServerRegistry registry = EnsureServerRegistry();

            if (!registry.PlacedHomeOwners.Contains(OwnOwnerKey))
            {
                RejectPlacement("A main Home is required before placing a Stable.");
                return;
            }

            if (_hasStable.Value)
            {
                RejectPlacement("Only one Stable is allowed per player.");
                return;
            }

            if (netStablePrefab == null)
            {
                RejectPlacement("the server's NetStable prefab is missing.", true);
                return;
            }

            NetResourceGatherer gatherer = GetComponent<NetResourceGatherer>();
            if (gatherer == null)
            {
                RejectPlacement("your player has no resource gatherer on the server.", true);
                return;
            }

            NetLandManager landManager = FindAnyObjectByType<NetLandManager>();
            if (landManager == null)
            {
                RejectPlacement("the land manager is not available on the server.", true);
                return;
            }

            NetworkManager manager = NetworkManager.Singleton;
            if (manager == null || !manager.IsListening || !manager.IsServer || manager.ShutdownInProgress)
            {
                return;
            }

            if (netStablePrefab.GetComponent<NetworkObject>() == null)
            {
                RejectPlacement("the NetStable prefab has no NetworkObject component.", true);
                return;
            }

            if (!manager.NetworkConfig.Prefabs.Contains(netStablePrefab))
            {
                RejectPlacement("the NetStable prefab is not registered as a NetworkPrefab.", true);
                return;
            }

            Vector3 forward = GetFlatForward();
            Vector3 groundPosition = transform.position + forward * placementDistance;
            groundPosition.y = transform.position.y;
            Vector3 position = groundPosition + Vector3.up * StableVerticalOffset;
            Quaternion rotation = Quaternion.LookRotation(forward, Vector3.up);
            if (!IsFinite(position))
            {
                return;
            }

            if (!landManager.TryGetHexAt(position, out HexCoord stableHex))
            {
                RejectPlacement("the Stable position is outside the playable hex grid.");
                return;
            }

            if (!landManager.TryGetOwner(stableHex, out ulong hexOwnerId) || hexOwnerId != OwnOwnerKey)
            {
                RejectPlacement("The Stable must be placed on owned land.");
                return;
            }

            HomeFootprint footprint = CreateFootprint(position, rotation, StableVisualSize);
            if (registry.OverlapsAnyPlacedBuilding(footprint))
            {
                RejectPlacement("the Stable would overlap another building.");
                return;
            }

            int woodCost = Mathf.Max(0, stableWoodCost);
            if (!gatherer.TrySpend(ItemIds.Wood, woodCost))
            {
                RejectPlacement(
                    $"your bag does not have enough Wood; {woodCost} Wood is required.");
                return;
            }

            NetworkObject stableObject = NetworkObject.InstantiateAndSpawn(
                netStablePrefab,
                manager,
                position: position,
                rotation: rotation);
            if (stableObject == null)
            {
                RejectPlacement("the server failed to spawn the NetStable prefab after deducting Wood.", true);
                return;
            }

            _hasStable.Value = true;
            _stableNetworkObjectId.Value = stableObject.NetworkObjectId;
            _ownedHorseCount.Value = 0;
            registry.PlacedBuildings.Add(footprint);
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Owner)]
        private void CycleNpcHouseGatherRpc()
        {
            if (!IsServer || !IsSpawned)
            {
                return;
            }

            ServerRegistry registry = EnsureServerRegistry();

            if (!registry.TryFindNearestOwnedNpcHouse(OwnOwnerKey, transform.position, out Vector3 housePosition))
            {
                return;
            }

            NetNpc[] npcs = FindObjectsByType<NetNpc>(
                FindObjectsInactive.Exclude,
                FindObjectsSortMode.None);
            for (int i = 0; i < npcs.Length; i++)
            {
                NetNpc npc = npcs[i];
                if (npc == null || npc.OwnerId.Value != OwnOwnerKey)
                {
                    continue;
                }

                Vector3 delta = npc.HomePosition.Value - housePosition;
                if (delta.x * delta.x + delta.z * delta.z > HouseMatchToleranceSqr)
                {
                    continue;
                }

                npc.ServerCycleGatherResource();
            }
        }

        private void UpdateStableVisuals()
        {
            ulong stableId = _stableNetworkObjectId.Value;
            int horseCount = _ownedHorseCount.Value;
            if (stableId == 0UL)
            {
                if (_stableHorsesRoot != null)
                {
                    Destroy(_stableHorsesRoot);
                    _stableHorsesRoot = null;
                }

                _stableVisualTransform = null;
                _renderedStableId = 0UL;
                _renderedHorseCount = -1;
                _renderedMounted = false;
                return;
            }

            bool mounted = _combat != null && _combat.IsMounted;
            if (_stableVisualTransform == null || _renderedStableId != stableId)
            {
                _stableVisualTransform = FindStableTransform(stableId);
                _renderedStableId = stableId;
                _renderedHorseCount = -1;
            }

            if (_stableVisualTransform == null ||
                (_renderedHorseCount == horseCount && _renderedMounted == mounted))
            {
                return;
            }

            RefreshStableHorseVisuals(_stableVisualTransform, horseCount, mounted);
            _renderedHorseCount = horseCount;
            _renderedMounted = mounted;
        }

        private static Transform FindStableTransform(ulong stableId)
        {
            NetworkObject[] objects = FindObjectsByType<NetworkObject>(
                FindObjectsInactive.Exclude,
                FindObjectsSortMode.None);
            for (int i = 0; i < objects.Length; i++)
            {
                NetworkObject candidate = objects[i];
                if (candidate != null && candidate.IsSpawned && candidate.NetworkObjectId == stableId)
                {
                    return candidate.transform;
                }
            }

            return null;
        }

        private void RefreshStableHorseVisuals(Transform stableTransform, int horseCount, bool mounted)
        {
            if (_stableHorsesRoot != null)
            {
                _stableHorsesRoot.SetActive(false);
                Destroy(_stableHorsesRoot);
                _stableHorsesRoot = null;
            }

            if (stableTransform == null || horseCount <= 0)
            {
                return;
            }

            _stableHorsesRoot = new GameObject("Stable Horses");
            _stableHorsesRoot.transform.SetParent(stableTransform, false);
            int rows = Mathf.CeilToInt(horseCount / 3f);
            float corralLength = 2.4f + (rows - 1) * 1.8f;
            CreateVisualCube(
                _stableHorsesRoot.transform,
                "Stable Corral",
                new Vector3(0f, -1.2f, 2.1f + corralLength * 0.5f),
                new Vector3(8f, 0.1f, corralLength),
                new Color(0.68f, 0.52f, 0.3f));
            for (int i = 0; i < horseCount; i++)
            {
                int column = i % 3;
                int row = i / 3;
                GameObject horseVisual = CreateVisualCube(
                    _stableHorsesRoot.transform,
                    $"Stable Horse {i + 1}",
                    new Vector3((column - 1) * 2.4f, -0.65f, 3.2f + row * 1.8f),
                    new Vector3(1.5f, 1.2f, 2f),
                    new Color(0.48f, 0.27f, 0.12f));
                horseVisual.transform.localRotation = Quaternion.Euler(0f, 90f, 0f);
                if (mounted && i == 0)
                {
                    horseVisual.SetActive(false);
                }
            }
        }

        private static GameObject CreateVisualCube(
            Transform parent,
            string objectName,
            Vector3 localPosition,
            Vector3 localScale,
            Color color)
        {
            GameObject visual = GameObject.CreatePrimitive(PrimitiveType.Cube);
            visual.name = objectName;
            visual.transform.SetParent(parent, false);
            visual.transform.localPosition = localPosition;
            visual.transform.localScale = localScale;
            Renderer renderer = visual.GetComponent<Renderer>();
            if (renderer != null)
            {
                renderer.material.color = color;
            }

            Collider visualCollider = visual.GetComponent<Collider>();
            if (visualCollider != null)
            {
                Destroy(visualCollider);
            }

            return visual;
        }

        /// <summary>
        /// Server-only lookup of every placed building center, used for nighttime raid spawn clearance.
        /// </summary>
        public static void CopyServerBuildingPositions(List<Vector3> positions)
        {
            if (positions == null)
            {
                return;
            }

            positions.Clear();
            if (s_serverRegistry == null)
            {
                return;
            }

            for (int i = 0; i < s_serverRegistry.PlacedBuildings.Count; i++)
            {
                HomeFootprint footprint = s_serverRegistry.PlacedBuildings[i];
                positions.Add(new Vector3(footprint.Center.x, 0f, footprint.Center.y));
            }
        }

        /// <summary>
        /// Server-only lookup for the home placement of a player, used for death respawn.
        /// </summary>
        public static bool TryGetServerHomePlacement(
            ulong ownerId,
            out Vector3 position,
            out Quaternion rotation,
            out Vector3 visualSize)
        {
            if (s_serverRegistry != null &&
                s_serverRegistry.PlacedHomePlacements.TryGetValue(ownerId, out HomePlacement placement))
            {
                position = placement.Position;
                rotation = placement.Rotation;
                visualSize = placement.VisualSize;
                return true;
            }

            position = default;
            rotation = Quaternion.identity;
            visualSize = Vector3.zero;
            return false;
        }

        private void RejectPlacement(string reason, bool isConfigurationError = false)
        {
            string message = $"House placement rejected for player {OwnOwnerKey}: {reason}";
            if (isConfigurationError)
            {
                Debug.LogError(message, this);
            }
            else
            {
                Debug.LogWarning(message, this);
            }

            NotifyPlacementRejectedRpc(message);
        }

        [Rpc(SendTo.Owner, InvokePermission = RpcInvokePermission.Server)]
        private void NotifyPlacementRejectedRpc(string message)
        {
            if (!IsServer)
            {
                Debug.LogWarning(message, this);
            }
        }

        private Vector3 GetFlatForward()
        {
            Vector3 forward = transform.forward;
            forward.y = 0f;
            if (forward.sqrMagnitude < MinDirectionSqr)
            {
                return Vector3.forward;
            }

            return forward.normalized;
        }

        private static ServerRegistry EnsureServerRegistry()
        {
            NetworkManager manager = NetworkManager.Singleton;
            if (s_serverRegistry != null && s_serverRegistry.Manager != manager)
            {
                s_serverRegistry.Detach();
                s_serverRegistry = null;
            }

            if (s_serverRegistry == null)
            {
                s_serverRegistry = new ServerRegistry(manager);
            }

            return s_serverRegistry;
        }

        private static HomeFootprint CreateFootprint(Vector3 position, Quaternion rotation, Vector3 visualSize)
        {
            Vector3 right3 = rotation * Vector3.right;
            Vector2 right = new Vector2(right3.x, right3.z);
            if (right.sqrMagnitude < MinDirectionSqr)
            {
                right = Vector2.right;
            }
            else
            {
                right.Normalize();
            }

            Vector2 forward = new Vector2(-right.y, right.x);
            return new HomeFootprint(
                new Vector2(position.x, position.z),
                right,
                forward,
                Mathf.Max(0f, visualSize.x) * 0.5f,
                Mathf.Max(0f, visualSize.z) * 0.5f);
        }

        private static bool Overlaps(HomeFootprint a, HomeFootprint b)
        {
            Vector2 delta = b.Center - a.Center;
            return OverlapsOnAxis(a, b, delta, a.Right) &&
                   OverlapsOnAxis(a, b, delta, a.Forward) &&
                   OverlapsOnAxis(a, b, delta, b.Right) &&
                   OverlapsOnAxis(a, b, delta, b.Forward);
        }

        private static bool OverlapsOnAxis(
            HomeFootprint a,
            HomeFootprint b,
            Vector2 delta,
            Vector2 axis)
        {
            float distance = Mathf.Abs(Vector2.Dot(delta, axis));
            float radiusA = a.HalfWidth * Mathf.Abs(Vector2.Dot(a.Right, axis)) +
                            a.HalfDepth * Mathf.Abs(Vector2.Dot(a.Forward, axis));
            float radiusB = b.HalfWidth * Mathf.Abs(Vector2.Dot(b.Right, axis)) +
                            b.HalfDepth * Mathf.Abs(Vector2.Dot(b.Forward, axis));
            return distance < radiusA + radiusB - OverlapTolerance;
        }

        private static bool IsFinite(Vector3 value)
        {
            return float.IsFinite(value.x) &&
                   float.IsFinite(value.y) &&
                   float.IsFinite(value.z);
        }

        private sealed class ServerRegistry
        {
            public readonly List<HomeFootprint> PlacedBuildings = new List<HomeFootprint>();
            public readonly HashSet<ulong> PlacedHomeOwners = new HashSet<ulong>();
            public readonly Dictionary<ulong, HomePlacement> PlacedHomePlacements =
                new Dictionary<ulong, HomePlacement>();
            public readonly Dictionary<ulong, List<Vector3>> PlacedNpcHouses =
                new Dictionary<ulong, List<Vector3>>();

            public ServerRegistry(NetworkManager manager)
            {
                Manager = manager;
                if (Manager != null)
                {
                    Manager.OnServerStarted += HandleServerStarted;
                    Manager.OnServerStopped += HandleServerStopped;
                }
            }

            public NetworkManager Manager { get; private set; }

            public void Detach()
            {
                if (Manager != null)
                {
                    Manager.OnServerStarted -= HandleServerStarted;
                    Manager.OnServerStopped -= HandleServerStopped;
                }

                Manager = null;
            }

            public List<Vector3> GetOrCreateNpcHouses(ulong ownerId)
            {
                if (!PlacedNpcHouses.TryGetValue(ownerId, out List<Vector3> houses))
                {
                    houses = new List<Vector3>();
                    PlacedNpcHouses[ownerId] = houses;
                }

                return houses;
            }

            public bool TryFindNearestOwnedNpcHouse(
                ulong ownerId,
                Vector3 playerPosition,
                out Vector3 housePosition)
            {
                housePosition = default;
                if (!PlacedNpcHouses.TryGetValue(ownerId, out List<Vector3> houses))
                {
                    return false;
                }

                float maxDistanceSqr = NpcHousePromptRange * NpcHousePromptRange;
                float bestDistanceSqr = float.PositiveInfinity;
                bool found = false;
                for (int i = 0; i < houses.Count; i++)
                {
                    Vector3 candidate = houses[i];
                    float deltaX = candidate.x - playerPosition.x;
                    float deltaZ = candidate.z - playerPosition.z;
                    float distanceSqr = deltaX * deltaX + deltaZ * deltaZ;
                    if (distanceSqr <= maxDistanceSqr && distanceSqr < bestDistanceSqr)
                    {
                        bestDistanceSqr = distanceSqr;
                        housePosition = candidate;
                        found = true;
                    }
                }

                return found;
            }

            public bool OverlapsAnyPlacedBuilding(HomeFootprint candidate)
            {
                for (int i = 0; i < PlacedBuildings.Count; i++)
                {
                    if (Overlaps(candidate, PlacedBuildings[i]))
                    {
                        return true;
                    }
                }

                return false;
            }

            private void HandleServerStarted()
            {
                Clear();
            }

            private void HandleServerStopped(bool wasHost)
            {
                Clear();
            }

            private void Clear()
            {
                PlacedBuildings.Clear();
                PlacedHomeOwners.Clear();
                PlacedHomePlacements.Clear();
                PlacedNpcHouses.Clear();
            }
        }

        private readonly struct HomePlacement
        {
            public HomePlacement(Vector3 position, Quaternion rotation, Vector3 visualSize)
            {
                Position = position;
                Rotation = rotation;
                VisualSize = visualSize;
            }

            public Vector3 Position { get; }
            public Quaternion Rotation { get; }
            public Vector3 VisualSize { get; }
        }

        private readonly struct HomeFootprint
        {
            public HomeFootprint(
                Vector2 center,
                Vector2 right,
                Vector2 forward,
                float halfWidth,
                float halfDepth)
            {
                Center = center;
                Right = right;
                Forward = forward;
                HalfWidth = halfWidth;
                HalfDepth = halfDepth;
            }

            public Vector2 Center { get; }
            public Vector2 Right { get; }
            public Vector2 Forward { get; }
            public float HalfWidth { get; }
            public float HalfDepth { get; }
        }
    }
}
