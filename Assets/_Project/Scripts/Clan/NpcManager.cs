using Civilization.Building;
using Civilization.Player;
using Civilization.World;
using System;
using System.Collections.Generic;
using UnityEngine;

namespace Civilization.Clan
{
    /// <summary>
    /// Tracks NPC simulation data and creates simple capsule placeholders.
    /// </summary>
    public sealed class NpcManager : MonoBehaviour
    {
        public const float NpcScale = 0.8f;
        private const float NpcCenterOffsetFromHouse = -0.45f;

        private readonly List<NpcData> _npcs = new();
        private readonly List<GameObject> _npcObjects = new();
        private readonly Dictionary<string, GuardColliderState> _guardColliderStates =
            new(StringComparer.Ordinal);

        private sealed class GuardColliderState
        {
            public Collider[] Colliders;
            public bool[] EnabledStates;
        }
        private int _nextNpcId = 1;
        private LandPurchaseManager _landPurchaseManager;
        private BuildManager _buildManager;
        private PlayerInventory _playerInventory;

        /// <summary>
        /// Raised when a friendly NPC visual has been created.
        /// </summary>
        public event System.Action<GameObject> NpcSpawned;

        /// <summary>
        /// Gets the NPC state records managed by this component.
        /// </summary>
        public IReadOnlyList<NpcData> Npcs => _npcs;

        /// <summary>
        /// Gets the visual objects for the managed NPCs.
        /// </summary>
        public IReadOnlyList<GameObject> NpcObjects => _npcObjects;

        /// <summary>
        /// Gets the number of living male NPCs.
        /// </summary>
        public int MaleNpcCount
        {
            get
            {
                int count = 0;
                for (int i = 0; i < _npcs.Count; i++)
                {
                    if (!_npcs[i].IsFemale)
                    {
                        count++;
                    }
                }
                return count;
            }
        }

        /// <summary>
        /// Gets whether NPCs have been unlocked by placing a house.
        /// </summary>
        public bool NpcsUnlocked { get; private set; }

        private void Awake()
        {
            _landPurchaseManager = FindAnyObjectByType<LandPurchaseManager>();
            _buildManager = GetComponent<BuildManager>();
            PlayerGatherer gatherer = GetComponent<PlayerGatherer>();
            if (gatherer != null)
            {
                _playerInventory = gatherer.Inventory;
            }
        }

        /// <summary>
        /// Unlocks NPCs and creates two NPCs near the specified house.
        /// </summary>
        public string SpawnNpcsForHouse(Vector3 housePosition, ulong ownerId, string maleStableId = null)
        {
            // This manager is on WorldManager, so look up the player's components here.
            if (_buildManager == null)
            {
                _buildManager = FindAnyObjectByType<BuildManager>();
            }

            if (_playerInventory == null)
            {
                PlayerGatherer playerGatherer = FindAnyObjectByType<PlayerGatherer>();
                if (playerGatherer != null)
                {
                    _playerInventory = playerGatherer.Inventory;
                }
            }

            NpcsUnlocked = true;
            SpawnNpc(
                housePosition + new Vector3(-2.25f, NpcCenterOffsetFromHouse, 0f),
                ownerId,
                new Color(0.2f, 0.75f, 0.9f),
                true,
                housePosition,
                null);
            string resolvedMaleId = string.IsNullOrWhiteSpace(maleStableId)
                ? Guid.NewGuid().ToString("N")
                : maleStableId.Trim();
            SpawnNpc(
                housePosition + new Vector3(2.25f, NpcCenterOffsetFromHouse, 0f),
                ownerId,
                new Color(0.95f, 0.55f, 0.2f),
                false,
                housePosition,
                resolvedMaleId);

            Debug.Log($"NPCs unlocked. Total NPC count: {_npcs.Count}.", this);
            return resolvedMaleId;
        }

        private void SpawnNpc(
            Vector3 position,
            ulong ownerId,
            Color color,
            bool isFemale,
            Vector3 housePosition,
            string stableId)
        {
            GameObject npcObject = GameObject.CreatePrimitive(PrimitiveType.Capsule);
            npcObject.name = isFemale ? $"Female Gatherer {_nextNpcId}" : $"Male NPC {_nextNpcId}";
            npcObject.transform.SetPositionAndRotation(position, Quaternion.identity);
            npcObject.transform.localScale = Vector3.one * NpcScale;
            npcObject.GetComponent<Renderer>().material.color = color;

            if (isFemale)
            {
                NpcGatherer gatherer = npcObject.AddComponent<NpcGatherer>();
                gatherer.Initialize(housePosition, _landPurchaseManager, _buildManager, _playerInventory);
            }

            _npcs.Add(new NpcData
            {
                NpcId = _nextNpcId,
                StableId = stableId,
                Name = npcObject.name,
                Position = position,
                HomePosition = position,
                HomeRotation = Quaternion.identity,
                OwnerId = ownerId,
                CurrentJob = isFemale ? "Gathering Wood" : "Idle",
                IsFemale = isFemale
            });

            _npcObjects.Add(npcObject);
            NpcSpawned?.Invoke(npcObject);
            _nextNpcId++;
        }

        /// <summary>
        /// Finds an existing male NPC by its persistent stable ID.
        /// </summary>
        public bool TryGetMale(string stableId, out NpcData npc, out GameObject npcObject)
        {
            npc = null;
            npcObject = null;
            if (string.IsNullOrWhiteSpace(stableId))
            {
                return false;
            }

            string trimmedId = stableId.Trim();
            for (int i = 0; i < _npcs.Count && i < _npcObjects.Count; i++)
            {
                NpcData candidate = _npcs[i];
                if (candidate == null || candidate.IsFemale || candidate.StableId != trimmedId)
                {
                    continue;
                }

                npc = candidate;
                npcObject = _npcObjects[i];
                return npcObject != null;
            }

            return false;
        }

        /// <summary>
        /// Moves a male NPC to its gate station and makes it non-blocking.
        /// </summary>
        public bool StationMale(string stableId, Vector3 position, Quaternion rotation)
        {
            if (!TryGetMale(stableId, out NpcData npc, out GameObject npcObject))
            {
                return false;
            }

            if (!_guardColliderStates.TryGetValue(stableId, out GuardColliderState colliderState))
            {
                Collider[] colliders = npcObject.GetComponentsInChildren<Collider>(true);
                var enabledStates = new bool[colliders.Length];
                for (int i = 0; i < colliders.Length; i++)
                {
                    enabledStates[i] = colliders[i] != null && colliders[i].enabled;
                    if (colliders[i] != null)
                    {
                        colliders[i].enabled = false;
                    }
                }

                _guardColliderStates.Add(stableId, new GuardColliderState
                {
                    Colliders = colliders,
                    EnabledStates = enabledStates
                });
            }

            npcObject.transform.SetPositionAndRotation(position, rotation);
            npc.Position = position;
            npc.CurrentJob = "Guarding Gate";
            return true;
        }

        /// <summary>
        /// Returns a stationed male NPC to its original house position and collider state.
        /// </summary>
        public bool ReturnMaleHome(string stableId)
        {
            if (!TryGetMale(stableId, out NpcData npc, out GameObject npcObject))
            {
                return false;
            }

            if (_guardColliderStates.TryGetValue(stableId, out GuardColliderState colliderState))
            {
                for (int i = 0; i < colliderState.Colliders.Length; i++)
                {
                    Collider collider = colliderState.Colliders[i];
                    if (collider != null)
                    {
                        collider.enabled = colliderState.EnabledStates[i];
                    }
                }

                _guardColliderStates.Remove(stableId);
            }

            npcObject.transform.SetPositionAndRotation(npc.HomePosition, npc.HomeRotation);
            npc.Position = npc.HomePosition;
            npc.CurrentJob = "Idle";
            return true;
        }

        /// <summary>
        /// Removes existing NPC visuals and state records before rebuilding a save.
        /// </summary>
        public void ClearNpcs()
        {
            foreach (GameObject npcObject in _npcObjects)
            {
                if (npcObject != null)
                {
                    npcObject.SetActive(false);
                    Destroy(npcObject);
                }
            }

            _npcObjects.Clear();
            _npcs.Clear();
            _guardColliderStates.Clear();
            _nextNpcId = 1;
            NpcsUnlocked = false;
        }
    }
}