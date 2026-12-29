using Civilization.Building;
using Civilization.Core;
using Civilization.Player;
using Civilization.World;
using UnityEngine;

namespace Civilization.Clan
{
    /// <summary>
    /// Moves a female gatherer between Wood nodes, the territory gate, and the Home.
    /// </summary>
    public sealed class NpcGatherer : MonoBehaviour
    {
        [SerializeField, Min(0.1f)] private float moveSpeed = 3f;
        [SerializeField, Min(0.1f)] private float gatherSeconds = 1f;
        [SerializeField, Min(0.1f)] private float arrivalDistance = 0.25f;
        [SerializeField, Min(1)] private int woodPerGather = 2;

        private LandPurchaseManager _landPurchaseManager;
        private BuildManager _buildManager;
        private PlayerInventory _inventory;
        private Vector3 _housePosition;
        private ResourceNode _targetNode;
        private Vector3 _waypoint;
        private GatherPhase _phase = GatherPhase.MovingToNode;
        private float _gatherRemaining;
        private float _retryRemaining;

        /// <summary>
        /// Initializes this gatherer's route dependencies and Home position.
        /// </summary>
        public void Initialize(
            Vector3 housePosition,
            LandPurchaseManager landPurchaseManager,
            BuildManager buildManager,
            PlayerInventory inventory)
        {
            _housePosition = housePosition;
            _landPurchaseManager = landPurchaseManager;
            _buildManager = buildManager;
            _inventory = inventory;
            BeginNodeRoute();
        }

        private void Update()
        {
            if (_inventory == null)
            {
                return;
            }

            if (_phase == GatherPhase.WaitingForNode)
            {
                _retryRemaining -= Time.deltaTime;
                if (_retryRemaining <= 0f)
                {
                    BeginNodeRoute();
                }
                return;
            }

            if (_phase == GatherPhase.Gathering)
            {
                _gatherRemaining -= Time.deltaTime;
                if (_gatherRemaining <= 0f)
                {
                    if (_targetNode != null)
                    {
                        int gathered = _targetNode.Gather(woodPerGather);
                        if (gathered > 0)
                        {
                            _inventory.TryAdd(ItemIds.Wood, gathered);
                        }
                    }

                    BeginReturnRoute();
                }
                return;
            }

            Vector3 flatPosition = new Vector3(transform.position.x, 0f, transform.position.z);
            Vector3 flatWaypoint = new Vector3(_waypoint.x, 0f, _waypoint.z);
            if (Vector3.Distance(flatPosition, flatWaypoint) <= arrivalDistance)
            {
                transform.position = new Vector3(_waypoint.x, transform.position.y, _waypoint.z);
                AdvanceRoute();
                return;
            }

            Vector3 direction = (flatWaypoint - flatPosition).normalized;
            transform.position += direction * (moveSpeed * Time.deltaTime);
        }

        private void BeginNodeRoute()
        {
            _targetNode = FindNearestWoodNode();
            if (_targetNode == null)
            {
                _phase = GatherPhase.WaitingForNode;
                _retryRemaining = 2f;
                return;
            }

            bool nodeInsideOwnedLand = _landPurchaseManager != null &&
                                       _landPurchaseManager.TryGetHexAt(_targetNode.transform.position, out HexCoord nodeHex) &&
                                       _landPurchaseManager.IsHexOwned(nodeHex);

            if (!nodeInsideOwnedLand &&
                _landPurchaseManager != null &&
                _landPurchaseManager.TryGetGatePosition(out Vector3 gatePosition))
            {
                _waypoint = gatePosition;
                _phase = GatherPhase.MovingToNodeViaGate;
            }
            else
            {
                _waypoint = _targetNode.transform.position;
                _phase = GatherPhase.MovingToNode;
            }
        }

        private void AdvanceRoute()
        {
            if (_phase == GatherPhase.MovingToNodeViaGate)
            {
                _waypoint = _targetNode.transform.position;
                _phase = GatherPhase.MovingToNode;
            }
            else if (_phase == GatherPhase.MovingToNode)
            {
                _phase = GatherPhase.Gathering;
                _gatherRemaining = gatherSeconds;
            }
            else if (_phase == GatherPhase.ReturningViaGate)
            {
                if (_buildManager != null && _buildManager.Home != null)
                {
                    _waypoint = _buildManager.Home.transform.position;
                    _phase = GatherPhase.MovingToHome;
                }
                else
                {
                    _waypoint = _housePosition;
                    _phase = GatherPhase.MovingToHome;
                }
            }
            else if (_phase == GatherPhase.MovingToHome)
            {
                BeginNodeRoute();
            }
        }

        private void BeginReturnRoute()
        {
            if (_landPurchaseManager != null &&
                _landPurchaseManager.TryGetGatePosition(out Vector3 gatePosition))
            {
                _waypoint = gatePosition;
                _phase = GatherPhase.ReturningViaGate;
            }
            else if (_buildManager != null && _buildManager.Home != null)
            {
                _waypoint = _buildManager.Home.transform.position;
                _phase = GatherPhase.MovingToHome;
            }
            else
            {
                _waypoint = _housePosition;
                _phase = GatherPhase.MovingToHome;
            }
        }

        private ResourceNode FindNearestWoodNode()
        {
            ResourceNode nearest = null;
            float nearestDistanceSquared = float.PositiveInfinity;
            ResourceNode[] nodes = FindObjectsByType<ResourceNode>(FindObjectsInactive.Exclude);
            foreach (ResourceNode node in nodes)
            {
                if (node == null ||
                    node.ItemId != ItemIds.Wood ||
                    node.RemainingAmount <= 0)
                {
                    continue;
                }

                float distanceSquared = (node.transform.position - transform.position).sqrMagnitude;
                if (distanceSquared < nearestDistanceSquared)
                {
                    nearestDistanceSquared = distanceSquared;
                    nearest = node;
                }
            }

            return nearest;
        }

        private enum GatherPhase
        {
            WaitingForNode,
            MovingToNodeViaGate,
            MovingToNode,
            Gathering,
            ReturningViaGate,
            MovingToHome
        }
    }
}
