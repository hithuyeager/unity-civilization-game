using System;
using Civilization.World;
using Unity.Netcode;
using UnityEngine;

namespace Civilization.Net
{
    public sealed class NetWorldResources : NetworkBehaviour
    {
        private NetworkList<bool> _depleted;
        private ResourceNode[] _nodes = Array.Empty<ResourceNode>();

        private void Awake()
        {
            _depleted = new NetworkList<bool>();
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
    }
}