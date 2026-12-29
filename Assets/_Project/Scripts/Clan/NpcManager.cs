using System.Collections.Generic;
using UnityEngine;

namespace Civilization.Clan
{
    /// <summary>
    /// Tracks NPC simulation data and creates simple capsule placeholders.
    /// </summary>
    public sealed class NpcManager : MonoBehaviour
    {
        private const float NpcScale = 0.8f;
        private const float NpcCenterOffsetFromHouse = -0.45f;

        private readonly List<NpcData> _npcs = new();
        private readonly List<GameObject> _npcObjects = new();
        private int _nextNpcId = 1;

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
        /// Gets whether NPCs have been unlocked by placing a house.
        /// </summary>
        public bool NpcsUnlocked { get; private set; }

        /// <summary>
        /// Unlocks NPCs and creates two NPCs near the specified house.
        /// </summary>
        public void SpawnNpcsForHouse(Vector3 housePosition, ulong ownerId)
        {
            NpcsUnlocked = true;
            SpawnNpc(
                housePosition + new Vector3(-2.25f, NpcCenterOffsetFromHouse, 0f),
                ownerId,
                new Color(0.2f, 0.75f, 0.9f));
            SpawnNpc(
                housePosition + new Vector3(2.25f, NpcCenterOffsetFromHouse, 0f),
                ownerId,
                new Color(0.95f, 0.55f, 0.2f));

            Debug.Log($"NPCs unlocked. Total NPC count: {_npcs.Count}.", this);
        }

        private void SpawnNpc(Vector3 position, ulong ownerId, Color color)
        {
            GameObject npcObject = GameObject.CreatePrimitive(PrimitiveType.Capsule);
            npcObject.name = $"NPC {_nextNpcId}";
            npcObject.transform.position = position;
            npcObject.transform.localScale = Vector3.one * NpcScale;
            npcObject.GetComponent<Renderer>().material.color = color;

            _npcs.Add(new NpcData
            {
                NpcId = _nextNpcId,
                Name = npcObject.name,
                Position = position,
                OwnerId = ownerId,
                CurrentJob = "None"
            });

            _npcObjects.Add(npcObject);
            NpcSpawned?.Invoke(npcObject);
            _nextNpcId++;
        }
    }
}
