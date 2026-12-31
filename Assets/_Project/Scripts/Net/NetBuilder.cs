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
        private const float HouseMatchToleranceSqr = 0.0001f;

        [SerializeField] private BuildingDefinition homeDefinition;
        [SerializeField] private GameObject netHomePrefab;
        [SerializeField] private BuildingDefinition npcHouseDefinition;
        [SerializeField] private GameObject netNpcHousePrefab;
        [SerializeField, Min(0.5f)] private float placementDistance = 3f;

        private static ServerRegistry s_serverRegistry;

        private bool _hasHome;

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
            if (!IsSpawned || !IsOwner)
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
        }

        public override void OnNetworkSpawn()
        {
            if (!IsServer)
            {
                return;
            }

            ServerRegistry registry = EnsureServerRegistry();
            _hasHome = registry.PlacedHomeOwners.Contains(OwnerClientId);
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Owner)]
        private void PlaceHomeRpc()
        {
            if (!IsServer || !IsSpawned)
            {
                return;
            }

            ServerRegistry registry = EnsureServerRegistry();

            if (_hasHome || registry.PlacedHomeOwners.Contains(OwnerClientId))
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

            if (!landManager.CanClaimHexForHouse(OwnerClientId, houseHex, out string landRejection))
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

            if (!landManager.ClaimHexForHouse(OwnerClientId, houseHex, out string claimRejection))
            {
                Debug.LogError(
                    $"House was spawned for player {OwnerClientId}, but claiming hex {houseHex} failed: " +
                    claimRejection,
                    this);
            }

            _hasHome = true;
            registry.PlacedHomeOwners.Add(OwnerClientId);
            registry.PlacedBuildings.Add(footprint);
            registry.PlacedHomePlacements[OwnerClientId] =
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

            if (!registry.PlacedHomeOwners.Contains(OwnerClientId))
            {
                RejectPlacement("A main Home is required before placing an NPC house.");
                return;
            }

            List<Vector3> ownedNpcHouses = registry.GetOrCreateNpcHouses(OwnerClientId);
            int clanLevel = NetLandPlayer.GetServerClanLevel(OwnerClientId);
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

            if (!landManager.TryGetOwner(houseHex, out ulong hexOwnerId) || hexOwnerId != OwnerClientId)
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
            npcSpawner.SpawnNpcsForHouse(position, OwnerClientId);
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Owner)]
        private void CycleNpcHouseGatherRpc()
        {
            if (!IsServer || !IsSpawned)
            {
                return;
            }

            ServerRegistry registry = EnsureServerRegistry();

            if (!registry.TryFindNearestOwnedNpcHouse(OwnerClientId, transform.position, out Vector3 housePosition))
            {
                return;
            }

            NetNpc[] npcs = FindObjectsByType<NetNpc>(
                FindObjectsInactive.Exclude,
                FindObjectsSortMode.None);
            for (int i = 0; i < npcs.Length; i++)
            {
                NetNpc npc = npcs[i];
                if (npc == null || npc.OwnerId.Value != OwnerClientId)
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
            string message = $"House placement rejected for player {OwnerClientId}: {reason}";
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
