using System.Collections.Generic;
using Civilization.Building;
using Civilization.Core;
using Civilization.Player;
using Civilization.World;
using UnityEngine;

namespace Civilization.Clan
{
    /// <summary>
    /// Gathers Wood and delivers it Home. Routes hex by hex so walls are only crossed at the gate.
    /// </summary>
    public sealed class NpcGatherer : MonoBehaviour
    {
        [SerializeField, Min(0.1f)] private float moveSpeed = 3f;
        [SerializeField, Min(0.1f)] private float gatherSeconds = 1f;
        [SerializeField, Min(0.1f)] private float arrivalDistance = 0.25f;
        [SerializeField, Min(1)] private int woodPerGather = 2;

        private readonly List<Vector3> _path = new List<Vector3>();
        private LandPurchaseManager _land;
        private HexGridManager _grid;
        private BuildManager _buildManager;
        private PlayerInventory _inventory;
        private GameState _state;
        private Vector3 _housePosition;
        private ResourceNode _targetNode;
        private Phase _phase = Phase.Waiting;
        private float _timer;
        private Vector3 _knownGate;
        private int _knownOwnedCount;
        private int _carriedAmount;
        private string _carriedItemId = ItemIds.Wood;
        private string _selectedItemId = ItemIds.Wood;

        private enum Phase { Waiting, ToNode, Gathering, ToHome }

        public void Initialize(
            Vector3 housePosition,
            LandPurchaseManager landPurchaseManager,
            BuildManager buildManager,
            PlayerInventory inventory,
            GameState state)
        {
            _housePosition = housePosition;
            _land = landPurchaseManager;
            _buildManager = buildManager;
            _inventory = inventory;
            _state = state;
            _selectedItemId = GetSelectedItemId();
            _grid = FindAnyObjectByType<HexGridManager>();
            _timer = 0f; // Plan on the first Update, after walls have been rebuilt.
        }

        private Vector3 HomePosition =>
            _buildManager != null && _buildManager.Home != null
                ? _buildManager.Home.transform.position
                : _housePosition;

        private void Update()
        {
            if (_inventory == null || _grid == null || _land == null)
            {
                return;
            }

            string selectedItemId = GetSelectedItemId();
            if (selectedItemId != _selectedItemId)
            {
                _selectedItemId = selectedItemId;
                if (_carriedAmount <= 0 &&
                    (_phase == Phase.Waiting || _phase == Phase.ToNode || _phase == Phase.Gathering))
                {
                    StartTrip();
                    return;
                }
            }

            if (TerritoryChanged() && (_phase == Phase.ToNode || _phase == Phase.ToHome))
            {
                Replan();
            }

            if ((_phase == Phase.ToNode || _phase == Phase.Gathering) &&
                (_targetNode == null || !_targetNode.IsAvailable))
            {
                StartTrip();
                return;
            }

            if (_phase == Phase.Waiting)
            {
                _timer -= Time.deltaTime;
                if (_timer <= 0f)
                {
                    StartTrip();
                }
                return;
            }

            if (_phase == Phase.Gathering)
            {
                _timer -= Time.deltaTime;
                if (_timer <= 0f)
                {
                    string gatheredItemId = _targetNode != null
                        ? _targetNode.ItemId
                        : _selectedItemId;
                    int gathered = _targetNode != null ? _targetNode.Gather(woodPerGather) : 0;
                    if (gathered > 0)
                    {
                        _carriedItemId = gatheredItemId;
                        _carriedAmount += gathered;
                        _phase = Phase.ToHome;
                        Replan();
                    }
                    else
                    {
                        StartTrip();
                    }
                }
                return;
            }

            if (_path.Count == 0)
            {
                // No route yet. Try again instead of walking through a wall.
                _timer -= Time.deltaTime;
                if (_timer <= 0f)
                {
                    Replan();
                }
                return;
            }

            Vector3 target = new Vector3(_path[0].x, transform.position.y, _path[0].z);
            transform.position = Vector3.MoveTowards(transform.position, target, moveSpeed * Time.deltaTime);
            if (Vector3.Distance(transform.position, target) > arrivalDistance)
            {
                return;
            }

            _path.RemoveAt(0);
            if (_path.Count > 0)
            {
                return;
            }

            if (_phase == Phase.ToNode)
            {
                _phase = Phase.Gathering;
                _timer = gatherSeconds;
            }
            else
            {
                if (_carriedAmount > 0 &&
                    _inventory.TryAdd(_carriedItemId, _carriedAmount))
                {
                    _carriedAmount = 0;
                }

                if (_carriedAmount > 0)
                {
                    _timer = 2f;
                    return;
                }

                StartTrip();
            }
        }

        private string GetSelectedItemId()
        {
            return _state != null
                ? _state.GetHouseGatherItemId(_housePosition)
                : NpcHouseGatherResources.DefaultItemId;
        }

        private void StartTrip()
        {
            if (_carriedAmount > 0)
            {
                Replan();
                return;
            }

            _selectedItemId = GetSelectedItemId();
            Vector3 origin = transform.position;
            _targetNode = null;
            var nodes = new List<ResourceNode>();
            foreach (ResourceNode node in FindObjectsByType<ResourceNode>(FindObjectsInactive.Exclude))
            {
                if (node.ItemId == _selectedItemId && node.IsAvailable)
                {
                    nodes.Add(node);
                }
            }
            nodes.Sort((a, b) => (a.transform.position - origin).sqrMagnitude
                .CompareTo((b.transform.position - origin).sqrMagnitude));

            foreach (ResourceNode node in nodes)
            {
                if (TryPlan(node.transform.position))
                {
                    _targetNode = node;
                    _phase = Phase.ToNode;
                    return;
                }
            }

            _phase = Phase.Waiting;
            _timer = 2f;
        }

        private void Replan()
        {
            if (_carriedAmount > 0)
            {
                _phase = Phase.ToHome;
                if (!TryPlan(HomePosition))
                {
                    _timer = 2f;
                }
                return;
            }

            if (_phase == Phase.ToNode)
            {
                if (_targetNode == null ||
                    !_targetNode.IsAvailable ||
                    !TryPlan(_targetNode.transform.position))
                {
                    StartTrip();
                }
            }
            else if (!TryPlan(HomePosition))
            {
                _timer = 2f;
            }
        }

        private bool TerritoryChanged()
        {
            _land.TryGetGatePosition(out Vector3 gate);
            int owned = 0;
            foreach (var tile in _grid.Tiles.Values)
            {
                if (tile.IsOwned)
                {
                    owned++;
                }
            }

            bool changed = gate != _knownGate || owned != _knownOwnedCount;
            _knownGate = gate;
            _knownOwnedCount = owned;
            return changed;
        }

        private bool TryPlan(Vector3 goal)
        {
            _path.Clear();
            if (!_land.TryGetGatePosition(out Vector3 gate))
            {
                _path.Add(goal); // No walls yet.
                return true;
            }

            HexCoord start = _grid.WorldToHex(transform.position);
            HexCoord end = _grid.WorldToHex(goal);
            bool startInside = _land.IsHexOwned(start);
            bool endInside = _land.IsHexOwned(end);

            bool found;
            if (startInside == endInside)
            {
                found = AddHexRoute(start, end, startInside);
            }
            else
            {
                found = _land.TryGetGateHexes(out HexCoord inner, out HexCoord outer)
                    && AddHexRoute(start, startInside ? inner : outer, startInside);
                if (found)
                {
                    _path.Add(gate);
                    found = AddHexRoute(endInside ? inner : outer, end, endInside);
                }
            }

            if (found)
            {
                _path.Add(goal);
                if (_path.Count >= 2 && SegmentStaysOnSide(transform.position, _path[1], startInside))
                {
                    _path.RemoveAt(0);
                }
            }
            else
            {
                _path.Clear();
            }
            return found;
        }

        // Checks the straight XZ segment against every hex on the opposite side.
        private bool SegmentStaysOnSide(Vector3 from, Vector3 to, bool inside)
        {
            float apothem = _grid.HexRadius * Mathf.Sqrt(3f) * 0.5f;
            foreach (var pair in _grid.Tiles)
            {
                if (_land.IsHexOwned(pair.Key) == inside)
                {
                    continue;
                }

                if (SegmentIntersectsHex(from, to, _grid.HexToWorld(pair.Key), apothem))
                {
                    return false;
                }
            }

            return true;
        }

        private static bool SegmentIntersectsHex(Vector3 from, Vector3 to, Vector3 center, float apothem)
        {
            float x0 = from.x - center.x;
            float z0 = from.z - center.z;
            float dx = to.x - from.x;
            float dz = to.z - from.z;
            float halfSqrt3 = Mathf.Sqrt(3f) * 0.5f;
            float tMin = 0f;
            float tMax = 1f;
            return ClipHexAxis(z0, dz, apothem, ref tMin, ref tMax)
                && ClipHexAxis(x0 * halfSqrt3 + z0 * 0.5f, dx * halfSqrt3 + dz * 0.5f, apothem, ref tMin, ref tMax)
                && ClipHexAxis(-x0 * halfSqrt3 + z0 * 0.5f, -dx * halfSqrt3 + dz * 0.5f, apothem, ref tMin, ref tMax);
        }

        private static bool ClipHexAxis(float start, float delta, float limit, ref float tMin, ref float tMax)
        {
            if (Mathf.Abs(delta) < 1e-6f)
            {
                return Mathf.Abs(start) <= limit;
            }

            float t1 = (-limit - start) / delta;
            float t2 = (limit - start) / delta;
            if (t1 > t2)
            {
                float swap = t1;
                t1 = t2;
                t2 = swap;
            }

            tMin = Mathf.Max(tMin, t1);
            tMax = Mathf.Min(tMax, t2);
            return tMin <= tMax;
        }

        // Breadth-first search through hexes on one side of the wall, adding their centres.
        private bool AddHexRoute(HexCoord from, HexCoord to, bool inside)
        {
            var cameFrom = new Dictionary<HexCoord, HexCoord> { { from, from } };
            var queue = new Queue<HexCoord>();
            queue.Enqueue(from);

            while (queue.Count > 0 && !cameFrom.ContainsKey(to))
            {
                HexCoord current = queue.Dequeue();
                foreach (HexCoord step in _grid.NeighborDirections)
                {
                    var next = new HexCoord(current.q + step.q, current.r + step.r);
                    if (cameFrom.ContainsKey(next) || !_grid.Tiles.ContainsKey(next)
                        || _land.IsHexOwned(next) != inside)
                    {
                        continue;
                    }
                    cameFrom.Add(next, current);
                    queue.Enqueue(next);
                }
            }

            if (!cameFrom.ContainsKey(to))
            {
                return false;
            }

            int insertAt = _path.Count;
            for (HexCoord hex = to; ; hex = cameFrom[hex])
            {
                _path.Insert(insertAt, _grid.HexToWorld(hex));
                if (hex.Equals(from))
                {
                    return true;
                }
            }
        }
    }
}