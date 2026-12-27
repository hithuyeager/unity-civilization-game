using UnityEngine;

namespace Civilization.Monsters
{
    /// <summary>
    /// Spawns a small group of easy-to-find wild monster placeholders.
    /// </summary>
    public sealed class MonsterSpawner : MonoBehaviour
    {
        [SerializeField] private Transform playerTransform;
        [SerializeField, Min(1f)] private float maxHp = 100f;
        [SerializeField, Min(0f)] private float roamingRadius = 3f;

        private void Start()
        {
            if (playerTransform == null)
            {
                playerTransform = transform;
            }

            Vector3 center = playerTransform.position;

            SpawnMonster(
                MonsterSpecies.Horse,
                PrimitiveType.Cube,
                center + new Vector3(-2f, 0.6f, -1f),
                new Vector3(1.5f, 1.2f, 2f),
                new Color(0.45f, 0.24f, 0.1f));
            SpawnMonster(
                MonsterSpecies.Horse,
                PrimitiveType.Cube,
                center + new Vector3(-2f, 0.6f, 1f),
                new Vector3(1.5f, 1.2f, 2f),
                new Color(0.45f, 0.24f, 0.1f));

            SpawnMonster(
                MonsterSpecies.Bird,
                PrimitiveType.Sphere,
                center + new Vector3(-1f, 2f, 2f),
                Vector3.one * 0.8f,
                Color.cyan);
            SpawnMonster(
                MonsterSpecies.Bird,
                PrimitiveType.Sphere,
                center + new Vector3(1f, 2f, 2f),
                Vector3.one * 0.8f,
                Color.cyan);

            SpawnMonster(
                MonsterSpecies.Dog,
                PrimitiveType.Cube,
                center + new Vector3(2f, 0.45f, -1f),
                new Vector3(1.2f, 0.9f, 1.4f),
                new Color(0.72f, 0.55f, 0.35f));
            SpawnMonster(
                MonsterSpecies.Dog,
                PrimitiveType.Cube,
                center + new Vector3(2f, 0.45f, 1f),
                new Vector3(1.2f, 0.9f, 1.4f),
                new Color(0.72f, 0.55f, 0.35f));
        }

        private void SpawnMonster(
            MonsterSpecies species,
            PrimitiveType primitiveType,
            Vector3 position,
            Vector3 scale,
            Color color)
        {
            GameObject monsterObject = GameObject.CreatePrimitive(primitiveType);
            monsterObject.name = $"Wild {species}";
            monsterObject.transform.position = position;
            monsterObject.transform.localScale = scale;
            monsterObject.GetComponent<Renderer>().material.color = color;

            WildMonster monster = monsterObject.AddComponent<WildMonster>();
            monster.Initialize(species, maxHp, roamingRadius);
        }
    }
}
