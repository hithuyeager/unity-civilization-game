using Unity.Netcode;
using UnityEngine;

namespace Civilization.Net
{
    public sealed class NetPlayerIdentity : NetworkBehaviour
    {
        public readonly NetworkVariable<ulong> OwnerKey = new NetworkVariable<ulong>(
            0UL,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server);

        public ulong ResolveOwnerKey()
        {
            ulong ownerKey = OwnerKey.Value;
            if (ownerKey != 0UL)
            {
                return ownerKey;
            }

            NetworkManager manager = NetworkManager.Singleton;
            if (manager != null &&
                manager.IsServer &&
                NetButtons.TryGetServerOwnerKeyForClient(OwnerClientId, out ownerKey))
            {
                return ownerKey;
            }

            return 0UL;
        }

        public static ulong ResolveOwnerKey(NetworkBehaviour behaviour)
        {
            if (behaviour == null)
            {
                return 0UL;
            }

            NetPlayerIdentity identity = behaviour.GetComponent<NetPlayerIdentity>();
            return identity != null ? identity.ResolveOwnerKey() : 0UL;
        }

        public override void OnNetworkSpawn()
        {
            if (!IsServer)
            {
                return;
            }

            if (!NetButtons.TryGetServerOwnerKeyForClient(OwnerClientId, out ulong ownerKey))
            {
                Debug.LogError($"[NetPlayerIdentity] No owner key was recorded for client {OwnerClientId}.", this);
                return;
            }

            if (OwnerKey.Value != ownerKey)
            {
                OwnerKey.Value = ownerKey;
            }
        }
    }
}
