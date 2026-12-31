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
    /// Lets each player place one Home with B. The server validates, charges Wood, and spawns it.
    /// </summary>
    [RequireComponent(typeof(NetResourceGatherer))]
    public sealed class NetBuilder : NetworkBehaviour
    {
        private const float MinDirectionSqr = 0.001f;
        private const float OverlapTolerance = 0.001f;

        [SerializeField] private BuildingDefinition homeDefinition;
        [SerializeField] private GameObject netHomePrefab;
        [SerializeField, Min(0.5f)] private float placementDistance = 3f;

        private static readonly List<HomeFootprint> PlacedHomes = new List<HomeFootprint>();
        private static readonly HashSet<ulong> PlacedHomeOwners = new HashSet<ulong>();
        private static readonly Dictionary<ulong, HomePlacement> PlacedHomePlacements =
            new Dictionary<ulong, HomePlacement>();
        private static NetworkManager _registryManager;

        private bool _hasHome;

        private void Update()
        {
            if (!IsSpawned || !IsOwner)
            {
                return;
            }

            Keyboard keyboard = Keyboard.current;
            if (keyboard != null && keyboard.bKey.wasPressedThisFrame)
            {
                PlaceHomeRpc();
            }
        }

        public override void OnNetworkSpawn()
        {
            if (!IsServer)
            {
                return;
            }

            EnsureServerRegistry();
            _hasHome = PlacedHomeOwners.Contains(OwnerClientId);
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Owner)]
        private void PlaceHomeRpc()
        {
            if (!IsServer || !IsSpawned)
            {
                return;
            }

            EnsureServerRegistry();

            if (_hasHome || PlacedHomeOwners.Contains(OwnerClientId))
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
            if (OverlapsAnyPlacedHome(footprint))
            {
                RejectPlacement("the house would overlap another house.");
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

            npcSpawner.SpawnNpcsForHouse(position, OwnerClientId);

            _hasHome = true;
            PlacedHomeOwners.Add(OwnerClientId);
            PlacedHomes.Add(footprint);
            PlacedHomePlacements[OwnerClientId] = new HomePlacement(position, rotation, homeDefinition.VisualSize);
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
            if (PlacedHomePlacements.TryGetValue(ownerId, out HomePlacement placement))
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

        private static void EnsureServerRegistry()
        {
            NetworkManager manager = NetworkManager.Singleton;
            if (manager == null || _registryManager == manager)
            {
                return;
            }

            _registryManager = manager;
            _registryManager.OnServerStarted += HandleServerStarted;
            _registryManager.OnServerStopped += HandleServerStopped;
            ClearRegistry();
        }

        private static void HandleServerStarted()
        {
            ClearRegistry();
        }

        private static void HandleServerStopped(bool wasHost)
        {
            ClearRegistry();
        }

        private static void ClearRegistry()
        {
            PlacedHomes.Clear();
            PlacedHomeOwners.Clear();
            PlacedHomePlacements.Clear();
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

        private static bool OverlapsAnyPlacedHome(HomeFootprint candidate)
        {
            for (int i = 0; i < PlacedHomes.Count; i++)
            {
                if (Overlaps(candidate, PlacedHomes[i]))
                {
                    return true;
                }
            }

            return false;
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
