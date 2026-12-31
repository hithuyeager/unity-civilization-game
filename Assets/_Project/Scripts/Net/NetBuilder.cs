using System.Collections.Generic;
using Civilization.Building;
using Civilization.Core;
using Civilization.Economy;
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
                Debug.Log("Only one Home is allowed per player.", this);
                return;
            }

            if (homeDefinition == null || netHomePrefab == null)
            {
                Debug.LogError("NetBuilder requires a Home definition and a NetHome prefab.", this);
                return;
            }

            NetResourceGatherer gatherer = GetComponent<NetResourceGatherer>();
            if (gatherer == null)
            {
                Debug.LogError("NetBuilder requires a NetResourceGatherer on the player.", this);
                return;
            }

            NetworkManager manager = NetworkManager.Singleton;
            if (manager == null || !manager.IsListening || !manager.IsServer || manager.ShutdownInProgress)
            {
                return;
            }

            if (netHomePrefab.GetComponent<NetworkObject>() == null)
            {
                Debug.LogError("The NetHome prefab requires a NetworkObject component.", this);
                return;
            }

            if (!manager.NetworkConfig.Prefabs.Contains(netHomePrefab))
            {
                Debug.LogError("The NetHome prefab must be registered as a NetworkPrefab.", this);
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

            HomeFootprint footprint = CreateFootprint(position, rotation, homeDefinition.VisualSize);
            if (OverlapsAnyPlacedHome(footprint))
            {
                Debug.Log("Cannot place a Home: it overlaps another house.", this);
                return;
            }

            if (!gatherer.TrySpend(ItemIds.Wood, BuildPricing.HomeWoodCost))
            {
                Debug.Log($"Cannot place a Home: {BuildPricing.HomeWoodCost} Wood is required in your bag.", this);
                return;
            }

            NetworkObject homeObject = NetworkObject.InstantiateAndSpawn(
                netHomePrefab,
                manager,
                position: position,
                rotation: rotation);
            if (homeObject == null)
            {
                Debug.LogError("Failed to spawn the NetHome prefab after deducting Wood.", this);
                return;
            }

            _hasHome = true;
            PlacedHomeOwners.Add(OwnerClientId);
            PlacedHomes.Add(footprint);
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
