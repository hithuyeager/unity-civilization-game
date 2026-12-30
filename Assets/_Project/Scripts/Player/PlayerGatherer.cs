using System.Collections.Generic;
using Civilization.Core;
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

        [SerializeField] private ItemDefinition[] itemDefinitions;

        private readonly Collider[] _overlapResults = new Collider[32];
        private ThirdPersonLandMover _playerMover;
        private PlayerInventory _inventory;

        /// <summary>
        /// Gets the inventory used by this player's gathering and building actions.
        /// </summary>
        public PlayerInventory Inventory => _inventory;

        /// <summary>
        /// Gets the authoritative game state shared with the player mover.
        /// </summary>
        public GameState State => _playerMover != null ? _playerMover.State : null;

        /// <summary>
        /// Gets the item definitions configured for this player's inventory.
        /// </summary>
        public IReadOnlyList<ItemDefinition> ItemDefinitions => itemDefinitions;

        private void Awake()
        {
            _playerMover = GetComponent<ThirdPersonLandMover>();
            if (_playerMover == null)
            {
                Debug.LogError("PlayerGatherer requires a ThirdPersonLandMover reference.", this);
                enabled = false;
                return;
            }

            _playerMover.State.EnsureInitialized();
            _inventory = new PlayerInventory(_playerMover.State.Inventory, itemDefinitions);
        }

        private void Update()
        {
            Keyboard keyboard = Keyboard.current;
            if (keyboard == null)
            {
                return;
            }

            if (keyboard.digit1Key.wasPressedThisFrame)
            {
                UseConsumable(ItemIds.Berries);
            }

            if (keyboard.digit2Key.wasPressedThisFrame)
            {
                UseConsumable(ItemIds.HealingHerb);
            }

            if (!keyboard.eKey.wasPressedThisFrame ||
                (_playerMover != null && _playerMover.IsDragonMounted))
            {
                return;
            }

            ResourceNode nearestNode = FindNearestNode();
            if (nearestNode == null)
            {
                return;
            }

            int gatherAmount = Mathf.Min(
                GatherAmount,
                _inventory.GetAvailableCapacity(nearestNode.ItemId));
            if (gatherAmount == 0)
            {
                return;
            }

            int gatheredAmount = nearestNode.Gather(gatherAmount);
            if (gatheredAmount > 0)
            {
                if (!_inventory.TryAdd(nearestNode.ItemId, gatheredAmount))
                {
                    Debug.LogError($"Failed to add gathered item '{nearestNode.ItemId}' to the inventory.", this);
                    return;
                }

                Debug.Log($"Inventory: {_inventory}", this);
            }
        }

        private void UseConsumable(string itemId)
        {
            for (int i = 0; i < itemDefinitions.Length; i++)
            {
                ItemDefinition definition = itemDefinitions[i];
                if (definition != null && definition.Id == itemId)
                {
                    _playerMover.State.TryUseConsumable(definition, _inventory);
                    return;
                }
            }

            Debug.LogError($"PlayerGatherer is missing the ItemDefinition for '{itemId}'.", this);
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
                if (node == null || !node.IsAvailable)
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
