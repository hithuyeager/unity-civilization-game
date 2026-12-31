using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Civilization.Net
{
    /// <summary>
    /// Sends the owning player's L key to the server so land purchases stay server-authoritative.
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(NetResourceGatherer))]
    public sealed class NetLandPlayer : NetworkBehaviour
    {
        public override void OnNetworkSpawn()
        {
            base.OnNetworkSpawn();
            NetLandWalls walls = FindAnyObjectByType<NetLandWalls>();
            if (walls != null)
            {
                walls.ApplyGateCollisionForPlayer(this);
            }
        }

        private void Update()
        {
            if (!IsSpawned || !IsOwner)
            {
                return;
            }

            Keyboard keyboard = Keyboard.current;
            if (keyboard == null)
            {
                return;
            }

            if (keyboard.lKey.wasPressedThisFrame)
            {
                RequestBuyStandingHexRpc();
            }

            if (keyboard.rKey.wasPressedThisFrame)
            {
                RequestRepairNearestRpc();
            }
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Owner)]
        private void RequestRepairNearestRpc()
        {
            if (!IsServer || !IsSpawned)
            {
                return;
            }

            NetLandManager manager = FindAnyObjectByType<NetLandManager>();
            if (manager == null)
            {
                return;
            }

            NetResourceGatherer gatherer = GetComponent<NetResourceGatherer>();
            if (gatherer == null)
            {
                return;
            }

            manager.TryRepairNearestSegment(OwnerClientId, transform.position, gatherer);
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Owner)]
        private void RequestBuyStandingHexRpc()
        {
            NetLandManager manager = FindAnyObjectByType<NetLandManager>();
            if (manager == null)
            {
                RejectOnServer("the land manager is not available on the server.");
                return;
            }

            NetResourceGatherer gatherer = GetComponent<NetResourceGatherer>();
            if (gatherer == null)
            {
                RejectOnServer("your player has no clan store component on the server.");
                return;
            }

            if (manager.TryBuyStandingHex(OwnerClientId, transform.position, gatherer, out string rejection))
            {
                return;
            }

            NotifyBuyRejectedRpc($"Land purchase rejected for player {OwnerClientId}: {rejection}");
        }

        private void RejectOnServer(string reason)
        {
            string message = $"Land purchase rejected for player {OwnerClientId}: {reason}";
            Debug.LogWarning(message, this);
            NotifyBuyRejectedRpc(message);
        }

        [Rpc(SendTo.Owner, InvokePermission = RpcInvokePermission.Server)]
        private void NotifyBuyRejectedRpc(string message)
        {
            if (!IsServer)
            {
                Debug.LogWarning(message, this);
            }
        }
    }
}
