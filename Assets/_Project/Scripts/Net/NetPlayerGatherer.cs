using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Civilization.Net
{
    public sealed class NetPlayerGatherer : NetworkBehaviour
    {
        private const int GatherAmount = 5;
        private const float GatherRange = 3f;

        private void Update()
        {
            if (!IsOwner)
            {
                return;
            }

            if (Keyboard.current != null && Keyboard.current.eKey.wasPressedThisFrame)
            {
                RequestGatherRpc();
            }
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Owner)]
        private void RequestGatherRpc()
        {
            NetResourceNode nearest = FindNearestAvailableNode();
            if (nearest == null)
            {
                return;
            }

            NetClanStore store = FindFirstObjectByType<NetClanStore>();
            if (store == null)
            {
                return;
            }

            int gathered = nearest.Gather(GatherAmount);
            if (gathered <= 0)
            {
                return;
            }

            store.Wood.Value += gathered;
        }

        private NetResourceNode FindNearestAvailableNode()
        {
            NetResourceNode nearest = null;
            float nearestSqrDistance = GatherRange * GatherRange;
            Vector3 origin = transform.position;

            NetResourceNode[] nodes = FindObjectsByType<NetResourceNode>(
                FindObjectsInactive.Exclude,
                FindObjectsSortMode.None);

            for (int i = 0; i < nodes.Length; i++)
            {
                NetResourceNode node = nodes[i];
                if (node == null || !node.IsSpawned || !node.IsAvailable.Value)
                {
                    continue;
                }

                float sqrDistance = (node.transform.position - origin).sqrMagnitude;
                if (sqrDistance > nearestSqrDistance)
                {
                    continue;
                }

                nearest = node;
                nearestSqrDistance = sqrDistance;
            }

            return nearest;
        }
    }
}
