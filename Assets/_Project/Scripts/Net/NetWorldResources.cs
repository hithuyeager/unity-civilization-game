using System;
using Civilization.Core;
using Civilization.World;
using Unity.Netcode;
using UnityEngine;

namespace Civilization.Net
{
    public sealed class NetWorldResources : NetworkBehaviour
    {
        private static readonly string[] Ids =
        {
            ItemIds.Water, ItemIds.Wood, ItemIds.Coal,
            ItemIds.Gold, ItemIds.Berries, ItemIds.HealingHerb
        };

        private NetworkList<bool> _depleted;
        private NetworkList<int> _totals;
        private ResourceNode[] _nodes = Array.Empty<ResourceNode>();

        private void Awake()
        {
            _depleted = new NetworkList<bool>();
            _totals = new NetworkList<int>();
        }

        private void Update()
        {
            if (!IsSpawned) return;
            if (_nodes.Length == 0 && !CollectNodes()) return;

            if (IsServer) ServerSync();
            else ClientApply();
        }

        private bool CollectNodes()
        {
            ResourceSpawner spawner = FindAnyObjectByType<ResourceSpawner>();
            if (spawner == null) return false;

            _nodes = spawner.GetComponentsInChildren<ResourceNode>(true);
            return _nodes.Length > 0;
        }

        private void ServerSync()
        {
            while (_totals.Count < Ids.Length) _totals.Add(0);
            while (_depleted.Count < _nodes.Length) _depleted.Add(false);

            for (int i = 0; i < _nodes.Length; i++)
            {
                bool empty = !_nodes[i].IsAvailable;
                if (_depleted[i] != empty) _depleted[i] = empty;
            }
        }

        private void ClientApply()
        {
            int count = Mathf.Min(_nodes.Length, _depleted.Count);
            for (int i = 0; i < count; i++)
            {
                bool visible = !_depleted[i];
                foreach (Renderer r in _nodes[i].GetComponentsInChildren<Renderer>(true))
                    r.enabled = visible;
                foreach (Collider c in _nodes[i].GetComponentsInChildren<Collider>(true))
                    c.enabled = visible;
            }
        }

        public ResourceNode FindNearestAvailableNode(Vector3 origin, float range)
        {
            ResourceNode nearest = null;
            float best = range * range;

            foreach (ResourceNode node in _nodes)
            {
                float distance = (node.transform.position - origin).sqrMagnitude;
                if (node.IsAvailable && distance <= best)
                {
                    best = distance;
                    nearest = node;
                }
            }

            return nearest;
        }

        public void ServerAddTotal(string itemId, int amount)
        {
            int index = Array.IndexOf(Ids, itemId);
            if (IsServer && index >= 0 && index < _totals.Count)
                _totals[index] += amount;
        }

        public int ClanAmount(string itemId)
        {
            int index = Array.IndexOf(Ids, itemId);
            return index >= 0 && index < _totals.Count ? _totals[index] : -1;
        }

        private void OnGUI()
        {
            if (!IsSpawned) return;

            for (int i = 0; i < Ids.Length && i < _totals.Count; i++)
            {
                GUI.Label(new Rect(360, 20 + i * 20, 200, 20), $"Clan {Ids[i]}: {_totals[i]}");
            }
        }
    }
}