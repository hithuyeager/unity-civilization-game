using System;
using Civilization.World;
using Unity.Netcode;
using UnityEngine;

namespace Civilization.Net
{
    public sealed class NetWorldResources : NetworkBehaviour
    {
        private struct NodePresentation
        {
            public Renderer[] Renderers;
            public Collider[] Colliders;
            public bool StateApplied;
            public bool Visible;
        }

        private NetworkList<bool> _depleted;
        private ResourceNode[] _nodes = Array.Empty<ResourceNode>();
        private NodePresentation[] _presentations = Array.Empty<NodePresentation>();
        private bool _initialized;
        private bool _subscribed;

        private void Awake()
        {
            _depleted = new NetworkList<bool>(
                default,
                NetworkVariableReadPermission.Everyone,
                NetworkVariableWritePermission.Server);
        }

        public override void OnNetworkSpawn()
        {
            if (!_subscribed)
            {
                _depleted.OnListChanged += HandleDepletedChanged;
                _subscribed = true;
            }

            _initialized = false;
            TryInitialize();
        }

        public override void OnNetworkDespawn()
        {
            Unsubscribe();
            _initialized = false;
            _presentations = Array.Empty<NodePresentation>();
        }

        private void OnDestroy()
        {
            Unsubscribe();
        }

        private void Update()
        {
            if (!IsSpawned)
            {
                return;
            }

            if (!_initialized && !TryInitialize())
            {
                return;
            }

            if (IsServer)
            {
                ServerSync();
            }
        }

        private bool TryInitialize()
        {
            if (!CollectNodes())
            {
                return false;
            }

            if (!IsServer)
            {
                if (_depleted == null || _depleted.Count < _nodes.Length)
                {
                    return false;
                }

                CachePresentations();
                ApplyAllFromReplicated();
            }

            _initialized = true;
            return true;
        }

        private bool CollectNodes()
        {
            if (_nodes.Length > 0)
            {
                return true;
            }

            ResourceSpawner spawner = FindAnyObjectByType<ResourceSpawner>();
            if (spawner == null)
            {
                return false;
            }

            _nodes = spawner.GetComponentsInChildren<ResourceNode>(true);
            return _nodes.Length > 0;
        }

        private void CachePresentations()
        {
            _presentations = new NodePresentation[_nodes.Length];
            for (int i = 0; i < _nodes.Length; i++)
            {
                ResourceNode node = _nodes[i];
                _presentations[i] = new NodePresentation
                {
                    Renderers = node != null
                        ? node.GetComponentsInChildren<Renderer>(true)
                        : Array.Empty<Renderer>(),
                    Colliders = node != null
                        ? node.GetComponentsInChildren<Collider>(true)
                        : Array.Empty<Collider>()
                };
            }
        }

        private void ApplyAllFromReplicated()
        {
            int count = Mathf.Min(_nodes.Length, _depleted.Count);
            for (int i = 0; i < count; i++)
            {
                ApplyNodeVisibility(i, !_depleted[i]);
            }
        }

        private void ServerSync()
        {
            while (_depleted.Count < _nodes.Length)
            {
                _depleted.Add(false);
            }

            for (int i = 0; i < _nodes.Length; i++)
            {
                ResourceNode node = _nodes[i];
                bool empty = node == null || !node.IsAvailable;
                if (_depleted[i] != empty)
                {
                    _depleted[i] = empty;
                }
            }
        }

        private void HandleDepletedChanged(NetworkListEvent<bool> changeEvent)
        {
            if (IsServer || !_initialized)
            {
                return;
            }

            switch (changeEvent.Type)
            {
                case NetworkListEvent<bool>.EventType.Value:
                    ApplyNodeVisibility(changeEvent.Index, !changeEvent.Value);
                    break;
                case NetworkListEvent<bool>.EventType.Add:
                case NetworkListEvent<bool>.EventType.Insert:
                    ApplyNodeVisibility(changeEvent.Index, !changeEvent.Value);
                    break;
                case NetworkListEvent<bool>.EventType.Remove:
                case NetworkListEvent<bool>.EventType.RemoveAt:
                    ApplyNodeVisibility(changeEvent.Index, true);
                    break;
                case NetworkListEvent<bool>.EventType.Clear:
                    for (int i = 0; i < _nodes.Length; i++)
                    {
                        ApplyNodeVisibility(i, true);
                    }

                    break;
                case NetworkListEvent<bool>.EventType.Full:
                    ApplyAllFromReplicated();
                    break;
            }
        }

        private void ApplyNodeVisibility(int index, bool visible)
        {
            if (index < 0 || index >= _nodes.Length || index >= _presentations.Length)
            {
                return;
            }

            NodePresentation presentation = _presentations[index];
            if (presentation.StateApplied && presentation.Visible == visible)
            {
                return;
            }

            Renderer[] renderers = presentation.Renderers;
            for (int i = 0; i < renderers.Length; i++)
            {
                if (renderers[i] != null)
                {
                    renderers[i].enabled = visible;
                }
            }

            Collider[] colliders = presentation.Colliders;
            for (int i = 0; i < colliders.Length; i++)
            {
                if (colliders[i] != null)
                {
                    colliders[i].enabled = visible;
                }
            }

            presentation.Visible = visible;
            presentation.StateApplied = true;
            _presentations[index] = presentation;
        }

        private void Unsubscribe()
        {
            if (!_subscribed || _depleted == null)
            {
                return;
            }

            _depleted.OnListChanged -= HandleDepletedChanged;
            _subscribed = false;
        }

        public ResourceNode FindNearestAvailableNode(Vector3 origin, float range)
        {
            if (_nodes.Length == 0)
            {
                CollectNodes();
            }

            ResourceNode nearest = null;
            float best = range * range;

            foreach (ResourceNode node in _nodes)
            {
                if (node == null)
                {
                    continue;
                }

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
