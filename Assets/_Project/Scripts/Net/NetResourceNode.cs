using Civilization.World;
using Unity.Netcode;
using UnityEngine;

namespace Civilization.Net
{
    [RequireComponent(typeof(ResourceNode))]
    public sealed class NetResourceNode : NetworkBehaviour
    {
        private const float RefillDelaySeconds = 300f;

        public NetworkVariable<bool> IsAvailable = new NetworkVariable<bool>(
            true,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server);

        private ResourceNode _resourceNode;
        private Renderer[] _renderers = new Renderer[0];
        private Collider[] _colliders = new Collider[0];
        private bool _presentationCached;

        private void Awake()
        {
            _resourceNode = GetComponent<ResourceNode>();
            CachePresentation();
        }

        public override void OnNetworkSpawn()
        {
            if (_resourceNode == null)
            {
                _resourceNode = GetComponent<ResourceNode>();
            }

            if (IsServer)
            {
                _resourceNode.Initialize(_resourceNode.ItemId, _resourceNode.RemainingAmount, RefillDelaySeconds);
                IsAvailable.Value = _resourceNode.IsAvailable;
            }

            IsAvailable.OnValueChanged += HandleAvailabilityChanged;

            if (IsClient)
            {
                ApplyAvailability(IsAvailable.Value);
            }
        }

        public override void OnNetworkDespawn()
        {
            IsAvailable.OnValueChanged -= HandleAvailabilityChanged;
        }

        private void Update()
        {
            if (!IsServer)
            {
                return;
            }

            if (_resourceNode == null)
            {
                _resourceNode = GetComponent<ResourceNode>();
            }

            IsAvailable.Value = _resourceNode.IsAvailable;
        }

        public int Gather(int amount)
        {
            if (!IsServer)
            {
                return 0;
            }

            if (_resourceNode == null)
            {
                _resourceNode = GetComponent<ResourceNode>();
            }

            int gathered = _resourceNode.Gather(amount);
            IsAvailable.Value = _resourceNode.IsAvailable;
            return gathered;
        }

        private void HandleAvailabilityChanged(bool previousValue, bool newValue)
        {
            if (!IsClient)
            {
                return;
            }

            ApplyAvailability(newValue);
        }

        private void ApplyAvailability(bool isAvailable)
        {
            if (!IsClient)
            {
                return;
            }

            CachePresentation();

            for (int i = 0; i < _renderers.Length; i++)
            {
                if (_renderers[i] != null)
                {
                    _renderers[i].enabled = isAvailable;
                }
            }

            for (int i = 0; i < _colliders.Length; i++)
            {
                if (_colliders[i] != null)
                {
                    _colliders[i].enabled = isAvailable;
                }
            }
        }

        private void CachePresentation()
        {
            if (_presentationCached)
            {
                return;
            }

            _renderers = GetComponentsInChildren<Renderer>(true);
            _colliders = GetComponentsInChildren<Collider>(true);
            _presentationCached = true;
        }
    }
}
