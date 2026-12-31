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

        private void OnGUI()
        {
            if (!IsSpawned || !IsOwner) return;

            for (int i = 0; i < Ids.Length; i++)
            {
                int my = i < _bag.Count ? _bag[i] : 0;
                int clan = i < _clanStore.Count ? _clanStore[i] : 0;
                GUI.Label(new Rect(200, 20 + i * 20, 200, 20), $"My {Ids[i]}: {my}");
                GUI.Label(new Rect(360, 20 + i * 20, 200, 20), $"My clan {Ids[i]}: {clan}");
            }
        }
    }
}