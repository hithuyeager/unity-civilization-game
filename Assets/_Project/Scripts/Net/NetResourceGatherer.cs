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

        private void Awake()
        {
            _bag = new NetworkList<int>();
        }

        public override void OnNetworkSpawn()
        {
            if (!IsServer) return;
            while (_bag.Count < Ids.Length) _bag.Add(0);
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
    NetWorldResources world = FindAnyObjectByType<NetWorldResources>();
    if (world == null) return;

    for (int i = 0; i < Ids.Length && i < _bag.Count; i++)
    {
        if (_bag[i] <= 0 || world.ClanAmount(Ids[i]) < 0) continue;
        world.ServerAddTotal(Ids[i], _bag[i]);
        _bag[i] = 0;
    }
}

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Owner)]
        private void WithdrawRpc()
        {
            NetWorldResources world = FindAnyObjectByType<NetWorldResources>();
            if (world == null) return;

            for (int i = 0; i < Ids.Length && i < _bag.Count; i++)
            {
                int take = Mathf.Min(GatherAmount, world.ClanAmount(Ids[i]));
                if (take <= 0) continue;
                world.ServerAddTotal(Ids[i], -take);
                _bag[i] += take;
            }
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

            for (int i = 0; i < Ids.Length && i < _bag.Count; i++)
                GUI.Label(new Rect(200, 20 + i * 20, 200, 20), $"My {Ids[i]}: {_bag[i]}");
        }
    }
}