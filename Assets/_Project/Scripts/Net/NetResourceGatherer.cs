using System;
using Civilization.Core;
using Civilization.World;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Civilization.Net
{
    public sealed class NetResourceGatherer : NetworkBehaviour
    {
        private const float GatherRange = 3f;
        private const int GatherAmount = 5;

        private static readonly string[] Ids =
        {
            ItemIds.Water, ItemIds.Wood, ItemIds.Coal,
            ItemIds.Gold, ItemIds.Berries, ItemIds.HealingHerb
        };

        private static readonly string[] RawResourceIds =
        {
            ItemIds.Water, ItemIds.Wood, ItemIds.Coal
        };

        private NetworkList<int> _bag;
        private NetworkList<int> _clanStore;

        private void Awake()
        {
            _bag = new NetworkList<int>();
            _clanStore = new NetworkList<int>();
        }

        public override void OnNetworkSpawn()
        {
            if (!IsServer) return;
            while (_bag.Count < Ids.Length) _bag.Add(0);
            while (_clanStore.Count < Ids.Length) _clanStore.Add(0);
        }

        private void Update()
        {
            if (!IsSpawned || !IsOwner) return;

            Keyboard keyboard = Keyboard.current;
            if (keyboard != null && keyboard.eKey.wasPressedThisFrame)
                RequestGatherRpc();
            if (keyboard != null && keyboard.mKey.wasPressedThisFrame) DepositRpc();
            if (keyboard != null && keyboard.oKey.wasPressedThisFrame) WithdrawRpc();
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Owner)]
        private void DepositRpc()
        {
            for (int i = 0; i < Ids.Length && i < _bag.Count && i < _clanStore.Count; i++)
            {
                int amount = _bag[i];
                if (amount <= 0) continue;
                _clanStore[i] += amount;
                _bag[i] = 0;
            }
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Owner)]
        private void WithdrawRpc()
        {
            for (int i = 0; i < Ids.Length && i < _bag.Count && i < _clanStore.Count; i++)
            {
                int take = Mathf.Min(GatherAmount, _clanStore[i]);
                if (take <= 0) continue;
                _clanStore[i] -= take;
                _bag[i] += take;
            }
        }

        /// <summary>
        /// Server-only: removes 25% (floored) of each raw resource from this player's bag.
        /// </summary>
        public void ServerApplyDeathResourceLoss()
        {
            if (!IsServer || _bag == null)
            {
                return;
            }

            for (int i = 0; i < RawResourceIds.Length; i++)
            {
                int index = Array.IndexOf(Ids, RawResourceIds[i]);
                if (index < 0 || index >= _bag.Count)
                {
                    continue;
                }

                int amount = _bag[index];
                int loss = Mathf.FloorToInt(amount * 0.25f);
                if (loss > 0)
                {
                    _bag[index] = amount - loss;
                }
            }
        }

        public bool TrySpend(string itemId, int amount)
        {
            if (!IsServer || _bag == null || string.IsNullOrEmpty(itemId) || amount < 0)
            {
                return false;
            }

            int index = Array.IndexOf(Ids, itemId);
            if (index < 0 || index >= _bag.Count || _bag[index] < amount)
            {
                return false;
            }

            _bag[index] -= amount;
            return true;
        }

        /// <summary>
        /// Server-only: adds a drop to this player's personal bag.
        /// </summary>
        public bool ServerAddItem(string itemId, int amount)
        {
            if (!IsServer || _bag == null || string.IsNullOrEmpty(itemId) || amount <= 0)
            {
                return false;
            }

            int index = Array.IndexOf(Ids, itemId);
            if (index < 0 || index >= _bag.Count)
            {
                return false;
            }

            _bag[index] += amount;
            return true;
        }

        /// <summary>
        /// Server-only: adds gathered resources directly to this player's clan store.
        /// </summary>
        public bool ServerAddClanItem(string itemId, int amount)
        {
            if (!IsServer || _clanStore == null || string.IsNullOrEmpty(itemId) || amount <= 0)
            {
                return false;
            }

            int index = Array.IndexOf(Ids, itemId);
            if (index < 0 || index >= _clanStore.Count)
            {
                return false;
            }

            _clanStore[index] += amount;
            return true;
        }

        /// <summary>
        /// Server-only: adds gathered resources to the clan store belonging to the given owner key.
        /// </summary>
        public static bool ServerAddClanItemForOwner(ulong ownerKey, string itemId, int amount)
        {
            NetworkManager manager = NetworkManager.Singleton;
            if (manager == null || !manager.IsListening || !manager.IsServer || manager.ShutdownInProgress)
            {
                return false;
            }

            NetResourceGatherer[] gatherers =
                FindObjectsByType<NetResourceGatherer>(FindObjectsInactive.Exclude);
            foreach (NetResourceGatherer gatherer in gatherers)
            {
                if (gatherer == null || gatherer.NetworkObject == null)
                {
                    continue;
                }

                if (NetPlayerIdentity.ResolveOwnerKey(gatherer) != ownerKey)
                {
                    continue;
                }

                return gatherer.ServerAddClanItem(itemId, amount);
            }

            return false;
        }

        /// <summary>
        /// Gets the replicated amount of an item in this player's personal bag.
        /// </summary>
        public int GetBagAmount(string itemId)
        {
            if (_bag == null || string.IsNullOrEmpty(itemId))
            {
                return 0;
            }

            int index = Array.IndexOf(Ids, itemId);
            if (index < 0 || index >= _bag.Count)
            {
                return 0;
            }

            return _bag[index];
        }

        /// <summary>
        /// Number of replicated resource types tracked by this gatherer.
        /// </summary>
        public static int ResourceCount => Ids.Length;

        /// <summary>
        /// Item id for the replicated resource at the given index.
        /// </summary>
        public static string ResourceIdAt(int index)
        {
            return index >= 0 && index < Ids.Length ? Ids[index] : string.Empty;
        }

        /// <summary>
        /// Gets the replicated amount of an item in this player's clan store.
        /// </summary>
        public int GetClanStoreAmount(string itemId)
        {
            if (_clanStore == null || string.IsNullOrEmpty(itemId))
            {
                return 0;
            }

            int index = Array.IndexOf(Ids, itemId);
            if (index < 0 || index >= _clanStore.Count)
            {
                return 0;
            }

            return _clanStore[index];
        }

        /// <summary>
        /// Atomically spends Gold and Wood from this player's server-owned clan store.
        /// </summary>
        public bool TrySpendClanStore(int goldCost, int woodCost, out string failureReason)
        {
            failureReason = null;
            if (!IsServer || _clanStore == null)
            {
                failureReason = "the clan store is not available on the server.";
                return false;
            }

            if (goldCost < 0 || woodCost < 0)
            {
                failureReason = $"the land cost is invalid ({goldCost} Gold and {woodCost} Wood).";
                return false;
            }

            int goldIndex = Array.IndexOf(Ids, ItemIds.Gold);
            int woodIndex = Array.IndexOf(Ids, ItemIds.Wood);
            if (goldIndex < 0 || woodIndex < 0 ||
                goldIndex >= _clanStore.Count || woodIndex >= _clanStore.Count)
            {
                failureReason = "your clan store is not initialized yet.";
                return false;
            }

            int gold = _clanStore[goldIndex];
            int wood = _clanStore[woodIndex];
            if (gold < goldCost || wood < woodCost)
            {
                failureReason =
                    $"your clan store has {gold} Gold and {wood} Wood, but {goldCost} Gold and {woodCost} Wood are required.";
                return false;
            }

            _clanStore[goldIndex] = gold - goldCost;
            _clanStore[woodIndex] = wood - woodCost;
            return true;
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Owner)]
        private void RequestGatherRpc()
        {
            NetWorldResources world = FindAnyObjectByType<NetWorldResources>();
            if (world == null) return;

            ResourceNode node = world.FindNearestAvailableNode(transform.position, GatherRange);
            if (node == null) return;

            int index = Array.IndexOf(Ids, node.ItemId);
            if (index < 0 || index >= _bag.Count) return;

            _bag[index] += node.Gather(GatherAmount);
        }
    }
}