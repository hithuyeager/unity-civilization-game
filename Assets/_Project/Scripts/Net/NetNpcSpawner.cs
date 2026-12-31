using System;
using Unity.Netcode;
using UnityEngine;

namespace Civilization.Net
{
    /// <summary>
    /// Server-side spawner for house NPCs. Mirrors NpcManager.SpawnNpcsForHouse
    /// using networked NetNpc prefabs so every client (including late joiners) sees them.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class NetNpcSpawner : MonoBehaviour
    {
        private const float SpawnVerticalOffset = -0.45f;

        [SerializeField] private GameObject netNpcPrefab;
        [SerializeField, Min(0f)] private float horizontalOffset = 2.25f;
        [SerializeField] private Color femaleColor = new Color(0.2f, 0.75f, 0.9f);
        [SerializeField] private Color maleColor = new Color(0.95f, 0.55f, 0.2f);
        [SerializeField, Min(0.01f)] private float visualScale = 1f;
        [SerializeField] private string femaleJob = "Gatherer";
        [SerializeField] private string maleJob = "None";

        private int _nextNpcId;

        public bool TryValidateConfiguration(out string reason)
        {
            NetworkManager manager = NetworkManager.Singleton;
            if (manager == null || !manager.IsListening || !manager.IsServer || manager.ShutdownInProgress)
            {
                reason = "the network server is not running.";
                return false;
            }

            if (netNpcPrefab == null)
            {
                reason = "the NetNpc prefab is missing on the NetNpcSpawner.";
                return false;
            }

            if (netNpcPrefab.GetComponent<NetworkObject>() == null)
            {
                reason = "the NetNpc prefab has no NetworkObject component.";
                return false;
            }

            if (netNpcPrefab.GetComponent<NetNpc>() == null)
            {
                reason = "the NetNpc prefab has no NetNpc component.";
                return false;
            }

            if (manager.NetworkConfig == null || !manager.NetworkConfig.Prefabs.Contains(netNpcPrefab))
            {
                reason = "the NetNpc prefab is not registered as a NetworkPrefab.";
                return false;
            }

            reason = null;
            return true;
        }

        /// <summary>
        /// Server-only. Spawns the female and male NPCs for a placed house and
        /// returns the male's persistent stable ID.
        /// </summary>
        public string SpawnNpcsForHouse(Vector3 housePosition, ulong ownerId, string maleStableId = null)
        {
            if (!TryValidateConfiguration(out string reason))
            {
                Debug.LogError($"Cannot spawn Net NPCs: {reason}", this);
                return null;
            }

            Vector3 femalePosition = housePosition + new Vector3(-horizontalOffset, SpawnVerticalOffset, 0f);
            SpawnNpc(
                femalePosition,
                housePosition,
                ownerId,
                femaleColor,
                true,
                null);

            string resolvedMaleId = string.IsNullOrWhiteSpace(maleStableId)
                ? Guid.NewGuid().ToString("N")
                : maleStableId.Trim();
            Vector3 malePosition = housePosition + new Vector3(horizontalOffset, SpawnVerticalOffset, 0f);
            SpawnNpc(
                malePosition,
                housePosition,
                ownerId,
                maleColor,
                false,
                resolvedMaleId);

            return resolvedMaleId;
        }

        private void SpawnNpc(
            Vector3 position,
            Vector3 housePosition,
            ulong ownerId,
            Color color,
            bool isFemale,
            string stableId)
        {
            int npcId = _nextNpcId++;
            string displayName = isFemale ? $"Female Gatherer {npcId}" : $"Male NPC {npcId}";

            GameObject npcObject = Instantiate(netNpcPrefab, position, Quaternion.identity);
            npcObject.name = displayName;
            npcObject.transform.localScale = Vector3.one * visualScale;

            NetNpc netNpc = npcObject.GetComponent<NetNpc>();
            netNpc.ConfigureServer(
                npcId,
                ownerId,
                isFemale,
                position,
                housePosition,
                Quaternion.identity,
                visualScale,
                color,
                stableId,
                displayName,
                isFemale ? femaleJob : maleJob);

            NetworkObject networkObject = npcObject.GetComponent<NetworkObject>();
            networkObject.Spawn(true);
        }
    }
}
