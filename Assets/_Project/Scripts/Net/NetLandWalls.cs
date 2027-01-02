using System.Collections.Generic;
using Civilization.Building;
using Civilization.World;
using UnityEngine;

namespace Civilization.Net
{
    /// <summary>
    /// Rebuilds each player's perimeter walls and gate locally on every peer from replicated land state.
    /// Walls and gate colliders exist on every client; each owner's player colliders ignore only their own gate.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class NetLandWalls : MonoBehaviour
    {
        private static readonly Color GateColor = new Color(0.55f, 0.3f, 0.1f);

        [SerializeField] private NetLandManager landManager;
        [SerializeField] private HexGridManager hexGrid;
        [SerializeField] private BuildingDefinition wallDefinition;

        private readonly Dictionary<ulong, Collider> _gateColliders = new Dictionary<ulong, Collider>();
        private GameObject _root;
        private bool _subscribed;

        private void Awake()
        {
            if (landManager == null)
            {
                landManager = GetComponent<NetLandManager>();
            }

            if (landManager == null)
            {
                landManager = FindAnyObjectByType<NetLandManager>();
            }

            if (hexGrid == null)
            {
                hexGrid = FindAnyObjectByType<HexGridManager>();
            }
        }

        private void OnEnable()
        {
            Subscribe();
        }

        private void Start()
        {
            if (landManager != null && landManager.IsSpawned)
            {
                Rebuild();
            }
        }

        private void OnDisable()
        {
            Unsubscribe();
        }

        private void OnDestroy()
        {
            Unsubscribe();
            ClearWalls();
        }

        /// <summary>
        /// Rebuilds all wall and gate objects from the replicated land ownership and gate state.
        /// </summary>
        public void Rebuild()
        {
            ClearWalls();
            if (landManager == null || hexGrid == null || !landManager.IsSpawned)
            {
                return;
            }

            if (_root == null)
            {
                _root = new GameObject("Net Territory Walls");
                _root.transform.SetParent(transform, false);
            }

            HashSet<HexCoord> outsideHexes =
                LandPurchaseRules.FindOutsideHexes(hexGrid.Tiles, hexGrid.NeighborDirections);
            var owners = new List<ulong>();
            landManager.CopyOwnerIds(owners);
            owners.Sort();

            var exposedKeys = new List<WallEdgeKey>();
            var validGateKeys = new HashSet<WallEdgeKey>();
            for (int i = 0; i < owners.Count; i++)
            {
                ulong ownerId = owners[i];
                NetLandWallRules.BuildOwnerPerimeter(
                    hexGrid.Tiles,
                    hexGrid.NeighborDirections,
                    ownerId,
                    outsideHexes,
                    exposedKeys,
                    validGateKeys);

                bool hasGate = landManager.TryGetGateKey(ownerId, out WallEdgeKey gateKey);
                for (int j = 0; j < exposedKeys.Count; j++)
                {
                    WallEdgeKey key = exposedKeys[j];
                    if (landManager.TryGetWallHp(ownerId, key, out float hp) && hp <= 0f)
                    {
                        continue;
                    }

                    bool isGate = hasGate && key.Equals(gateKey);
                    CreateSegmentObjects(ownerId, key, isGate);
                }
            }

            ApplyAllGateCollision();
        }

        /// <summary>
        /// Applies gate passability for one spawned player against every gate on this peer.
        /// </summary>
        public void ApplyGateCollisionForPlayer(NetLandPlayer player)
        {
            if (player == null || !player.IsSpawned)
            {
                return;
            }

            ApplyGateCollisionForOwner(NetPlayerIdentity.ResolveOwnerKey(player), player);
        }

        private void Subscribe()
        {
            if (_subscribed || landManager == null)
            {
                return;
            }

            landManager.LandStateChanged += HandleLandStateChanged;
            landManager.LandStateCleared += HandleLandStateCleared;
            landManager.WallStateChanged += HandleWallStateChanged;
            _subscribed = true;
        }

        private void Unsubscribe()
        {
            if (!_subscribed)
            {
                return;
            }

            if (landManager != null)
            {
                landManager.LandStateChanged -= HandleLandStateChanged;
                landManager.LandStateCleared -= HandleLandStateCleared;
                landManager.WallStateChanged -= HandleWallStateChanged;
            }

            _subscribed = false;
        }

        private void HandleLandStateChanged()
        {
            Rebuild();
        }

        private void HandleWallStateChanged()
        {
            Rebuild();
        }

        private void HandleLandStateCleared()
        {
            ClearWalls();
        }

        private void CreateSegmentObjects(ulong ownerId, WallEdgeKey key, bool isGate)
        {
            TerritoryGeometry.GetHexEdgeGeometry(
                hexGrid.HexToWorld(key.Hex),
                hexGrid.HexRadius,
                key.EdgeIndex,
                out Vector3 start,
                out Vector3 end,
                out Vector3 midpoint,
                out Vector3 outward);

            if (!isGate)
            {
                CreateWallPart(ownerId, start, end, false);
                return;
            }

            Vector3 direction = (end - start).normalized;
            float width = Mathf.Min(
                NetLandWallRules.GateWidth,
                Vector3.Distance(start, end) * 0.5f);
            Vector3 halfGate = direction * (width * 0.5f);
            CreateWallPart(ownerId, start, midpoint - halfGate, false);
            CreateWallPart(ownerId, midpoint + halfGate, end, false);
            CreateWallPart(ownerId, midpoint - halfGate, midpoint + halfGate, true);
        }

        private void CreateWallPart(ulong ownerId, Vector3 start, Vector3 end, bool isGateCenter)
        {
            GameObject wall = BuildManager.CreateWallSegment(start, end, wallDefinition);
            if (isGateCenter)
            {
                wall.name = "Territory Gate";
                Renderer renderer = wall.GetComponent<Renderer>();
                if (renderer != null)
                {
                    renderer.material.color = GateColor;
                }
            }

            wall.transform.SetParent(_root.transform, true);
            if (!isGateCenter)
            {
                return;
            }

            Collider gateCollider = wall.GetComponent<Collider>();
            if (gateCollider != null)
            {
                _gateColliders[ownerId] = gateCollider;
            }
        }

        private void ApplyAllGateCollision()
        {
            NetLandPlayer[] players = FindObjectsByType<NetLandPlayer>(
                FindObjectsInactive.Exclude,
                FindObjectsSortMode.None);
            for (int i = 0; i < players.Length; i++)
            {
                NetLandPlayer player = players[i];
                if (player == null || !player.IsSpawned)
                {
                    continue;
                }

                ApplyGateCollisionForOwner(NetPlayerIdentity.ResolveOwnerKey(player), player);
            }
        }

        private void ApplyGateCollisionForOwner(ulong playerOwnerId, NetLandPlayer player)
        {
            if (_gateColliders.Count == 0)
            {
                return;
            }

            Collider[] playerColliders = player.GetComponentsInChildren<Collider>(true);
            if (playerColliders == null || playerColliders.Length == 0)
            {
                return;
            }

            foreach (KeyValuePair<ulong, Collider> entry in _gateColliders)
            {
                Collider gateCollider = entry.Value;
                if (gateCollider == null)
                {
                    continue;
                }

                bool canPass = entry.Key == playerOwnerId;
                for (int i = 0; i < playerColliders.Length; i++)
                {
                    Collider playerCollider = playerColliders[i];
                    if (playerCollider != null)
                    {
                        Physics.IgnoreCollision(gateCollider, playerCollider, canPass);
                    }
                }
            }
        }

        private void ClearWalls()
        {
            _gateColliders.Clear();
            if (_root == null)
            {
                return;
            }

            for (int i = _root.transform.childCount - 1; i >= 0; i--)
            {
                Transform child = _root.transform.GetChild(i);
                if (child == null)
                {
                    continue;
                }

                child.gameObject.SetActive(false);
                DestroyRuntimeObject(child.gameObject);
            }
        }

        private static void DestroyRuntimeObject(Object value)
        {
            if (value == null)
            {
                return;
            }

            if (Application.isPlaying)
            {
                Destroy(value);
            }
            else
            {
                DestroyImmediate(value);
            }
        }
    }
}
