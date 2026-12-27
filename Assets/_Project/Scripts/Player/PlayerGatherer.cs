using Civilization.World;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Civilization.Player
{
    /// <summary>
    /// Gathers a nearby resource node when the player presses E.
    /// </summary>
    public sealed class PlayerGatherer : MonoBehaviour
    {
        private const float GatherRange = 3f;
        private const int GatherAmount = 5;

        private readonly Collider[] _overlapResults = new Collider[32];
        private readonly PlayerInventory _inventory = new();

        /// <summary>
        /// Gets the inventory used by this player's gathering and building actions.
        /// </summary>
        public PlayerInventory Inventory => _inventory;

        private void Update()
        {
            Keyboard keyboard = Keyboard.current;
            if (keyboard == null || !keyboard.eKey.wasPressedThisFrame)
            {
                return;
            }

            ResourceNode nearestNode = FindNearestNode();
            if (nearestNode == null)
            {
                return;
            }

            int gatheredAmount = nearestNode.Gather(GatherAmount);
            if (gatheredAmount > 0)
            {
                _inventory.Add(nearestNode.ResourceType, gatheredAmount);
                _inventory.LogInventory();
            }
        }

        private ResourceNode FindNearestNode()
        {
            int hitCount = Physics.OverlapSphereNonAlloc(
                transform.position,
                GatherRange,
                _overlapResults);

            ResourceNode nearestNode = null;
            float nearestDistanceSquared = GatherRange * GatherRange;

            for (int i = 0; i < hitCount; i++)
            {
                Collider hit = _overlapResults[i];
                if (hit == null)
                {
                    continue;
                }

                ResourceNode node = hit.GetComponent<ResourceNode>();
                if (node == null || node.RemainingAmount <= 0)
                {
                    continue;
                }

                float distanceSquared = (node.transform.position - transform.position).sqrMagnitude;
                if (distanceSquared <= nearestDistanceSquared)
                {
                    nearestDistanceSquared = distanceSquared;
                    nearestNode = node;
                }
            }

            return nearestNode;
        }
    }
}
