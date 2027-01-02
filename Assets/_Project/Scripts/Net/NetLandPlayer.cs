using Civilization.Core;
using Civilization.Economy;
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
        private const int MinClanLevel = 1;
        private const int MaxClanLevel = 3;
        private const int Level2OwnedHexes = 2;
        private const int Level2WoodCost = 20;
        private const int Level3OwnedHexes = 4;
        private const int Level3WoodCost = 40;

        private static readonly BuildPricing ClanUpgradePricing = new BuildPricing(
            0,
            0,
            Level2OwnedHexes,
            Level2WoodCost,
            Level3OwnedHexes,
            Level3WoodCost);

        private readonly NetworkVariable<int> _clanLevel = new NetworkVariable<int>(
            MinClanLevel,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server);

        public int ClanLevel => _clanLevel.Value;

        private NetPlayerIdentity _identity;
        private ulong OwnOwnerKey => NetPlayerIdentity.ResolveOwnerKey(this);

        public int ServerGetClanLevel()
        {
            return _clanLevel.Value;
        }

        public static bool TryGetServerClanLevel(ulong ownerId, out int clanLevel)
        {
            NetLandPlayer[] players = FindObjectsByType<NetLandPlayer>(FindObjectsInactive.Exclude);
            for (int i = 0; i < players.Length; i++)
            {
                NetLandPlayer player = players[i];
                if (player == null || player.NetworkObject == null)
                {
                    continue;
                }

                if (NetPlayerIdentity.ResolveOwnerKey(player) == ownerId)
                {
                    clanLevel = player.ServerGetClanLevel();
                    return true;
                }
            }

            clanLevel = MinClanLevel;
            return false;
        }

        public static int GetServerClanLevel(ulong ownerId)
        {
            return TryGetServerClanLevel(ownerId, out int clanLevel) ? clanLevel : MinClanLevel;
        }

        public override void OnNetworkSpawn()
        {
            base.OnNetworkSpawn();
            if (IsServer)
            {
                _clanLevel.Value = MinClanLevel;
            }

            _identity = GetComponent<NetPlayerIdentity>();
            if (_identity != null)
            {
                _identity.OwnerKey.OnValueChanged += HandleOwnerKeyChanged;
            }

            NetLandWalls walls = FindAnyObjectByType<NetLandWalls>();
            if (walls != null)
            {
                walls.ApplyGateCollisionForPlayer(this);
            }
        }

        public override void OnNetworkDespawn()
        {
            if (_identity != null)
            {
                _identity.OwnerKey.OnValueChanged -= HandleOwnerKeyChanged;
                _identity = null;
            }

            base.OnNetworkDespawn();
        }

        private void HandleOwnerKeyChanged(ulong previousOwnerKey, ulong currentOwnerKey)
        {
            if (!IsSpawned)
            {
                return;
            }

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

            if (keyboard.uKey.wasPressedThisFrame)
            {
                RequestUpgradeClanRpc();
            }
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Owner)]
        private void RequestUpgradeClanRpc()
        {
            if (!IsServer || !IsSpawned)
            {
                return;
            }

            if (_clanLevel.Value >= MaxClanLevel)
            {
                RejectUpgradeOnServer("Clan level is already at the maximum.");
                return;
            }

            if (!NetBuilder.TryGetServerHomePlacement(OwnOwnerKey, out _, out _, out _))
            {
                RejectUpgradeOnServer("Clan upgrade requires a Home.");
                return;
            }

            NetLandManager manager = FindAnyObjectByType<NetLandManager>();
            if (manager == null)
            {
                RejectUpgradeOnServer("the land manager is not available on the server.");
                return;
            }

            int ownedHexes = manager.CountOwnedBy(OwnOwnerKey);
            if (!ClanUpgradePricing.CanUpgradeClanByLand(
                    _clanLevel.Value,
                    ownedHexes,
                    out int requiredHexes,
                    out int requiredWood))
            {
                RejectUpgradeOnServer(
                    $"Clan upgrade requires {requiredHexes} owned hexes; you own {ownedHexes} and need {requiredHexes - ownedHexes} more.");
                return;
            }

            NetResourceGatherer gatherer = GetComponent<NetResourceGatherer>();
            if (gatherer == null)
            {
                RejectUpgradeOnServer("your player has no clan store component on the server.");
                return;
            }

            int wood = gatherer.GetClanStoreAmount(ItemIds.Wood);
            if (wood < requiredWood)
            {
                RejectUpgradeOnServer(
                    $"Clan upgrade requires {requiredWood} Wood; your clan store has {wood} and needs {requiredWood - wood} more.");
                return;
            }

            if (!gatherer.TrySpendClanStore(0, requiredWood, out string fundsReason))
            {
                RejectUpgradeOnServer($"Clan upgrade could not be paid: {fundsReason}");
                return;
            }

            _clanLevel.Value++;
            Debug.Log($"Clan upgraded to level {_clanLevel.Value} for player {OwnOwnerKey}.", this);
        }

        private void RejectUpgradeOnServer(string reason)
        {
            string message = $"Clan upgrade rejected for player {OwnOwnerKey}: {reason}";
            Debug.LogWarning(message, this);
            NotifyUpgradeRejectedRpc($"Clan upgrade rejected: {reason}");
        }

        [Rpc(SendTo.Owner, InvokePermission = RpcInvokePermission.Server)]
        private void NotifyUpgradeRejectedRpc(string message)
        {
            if (!IsServer)
            {
                Debug.LogWarning(message, this);
            }

            NetPlayerCombat combat = GetComponent<NetPlayerCombat>();
            if (combat != null)
            {
                combat.ShowClanMessage(message);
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

            manager.TryRepairNearestSegment(OwnOwnerKey, transform.position, gatherer);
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

            if (manager.TryBuyStandingHex(OwnOwnerKey, transform.position, gatherer, out string rejection))
            {
                return;
            }

            NotifyBuyRejectedRpc($"Land purchase rejected for player {OwnOwnerKey}: {rejection}");
        }

        private void RejectOnServer(string reason)
        {
            string message = $"Land purchase rejected for player {OwnOwnerKey}: {reason}";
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
