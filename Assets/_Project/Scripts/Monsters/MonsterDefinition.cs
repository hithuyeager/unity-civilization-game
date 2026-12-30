using UnityEngine;

namespace Civilization.Monsters
{
    /// <summary>
    /// ScriptableObject configuration for one wild monster species.
    /// </summary>
    [CreateAssetMenu(fileName = "MonsterDefinition", menuName = "Civilization/Monster Definition")]
    public sealed class MonsterDefinition : ScriptableObject
    {
        [SerializeField] private MonsterSpecies species;
        [SerializeField] private string displayName;
        [SerializeField, Min(0.01f)] private float maxHp = 100f;
        [SerializeField, Min(0f)] private float roamingRadius = 3f;
        [SerializeField, Min(0)] private int wildSpawnWeight;
        [SerializeField, Min(0)] private int populationCount;
        [SerializeField, Min(0f)] private float respawnDelaySeconds;

        [Header("Visuals")]
        [SerializeField] private PrimitiveType primitiveType = PrimitiveType.Cube;
        [SerializeField] private Vector3 visualScale = Vector3.one;
        [SerializeField, Min(0f)] private float heightOffset;
        [SerializeField] private Color color = Color.white;

        [Header("Dog (wolf) combat")]
        [SerializeField, Min(0f)] private float attackDamage = 10f;
        [SerializeField, Min(0.01f)] private float windUpSeconds = 0.8f;
        [SerializeField, Min(0f)] private float attackRange = 2.5f;
        [SerializeField, Min(0f)] private float chaseRange = 12f;
        [SerializeField, Min(0f)] private float giveUpRange = 18f;
        [SerializeField, Min(0f)] private float chaseSpeedMultiplier = 1.8f;
        [SerializeField, Min(0f)] private float attackCooldownSeconds = 0.6f;
        [SerializeField, Min(0f)] private float defenderAttackDamage = 5f;
        [SerializeField, Min(0.01f)] private float defenderAttackIntervalSeconds = 1.5f;

        public MonsterSpecies Species => species;
        public string DisplayName => displayName;
        public float MaxHp => maxHp;
        public float RoamingRadius => roamingRadius;
        public int WildSpawnWeight => wildSpawnWeight;
        public int PopulationCount => populationCount;
        public float RespawnDelaySeconds => respawnDelaySeconds;
        public PrimitiveType PrimitiveType => primitiveType;
        public Vector3 VisualScale => visualScale;
        public float HeightOffset => heightOffset;
        public Color Color => color;
        public float AttackDamage => attackDamage;
        public float WindUpSeconds => windUpSeconds;
        public float AttackRange => attackRange;
        public float ChaseRange => chaseRange;
        public float GiveUpRange => giveUpRange;
        public float ChaseSpeedMultiplier => chaseSpeedMultiplier;
        public float AttackCooldownSeconds => attackCooldownSeconds;
        public float DefenderAttackDamage => defenderAttackDamage;
        public float DefenderAttackIntervalSeconds => defenderAttackIntervalSeconds;

        private void OnValidate()
        {
            if (string.IsNullOrWhiteSpace(displayName))
            {
                displayName = species.ToString();
            }
            else
            {
                displayName = displayName.Trim();
            }

            if (maxHp <= 0f || float.IsNaN(maxHp) || float.IsInfinity(maxHp))
            {
                maxHp = 100f;
            }

            if (roamingRadius < 0f || float.IsNaN(roamingRadius) || float.IsInfinity(roamingRadius))
            {
                roamingRadius = 0f;
            }

            if (wildSpawnWeight < 0)
            {
                wildSpawnWeight = 0;
            }

            if (populationCount < 0)
            {
                populationCount = 0;
            }

            if (respawnDelaySeconds < 0f ||
                float.IsNaN(respawnDelaySeconds) ||
                float.IsInfinity(respawnDelaySeconds))
            {
                respawnDelaySeconds = 0f;
            }

            if (visualScale.x <= 0f || float.IsNaN(visualScale.x) || float.IsInfinity(visualScale.x) ||
                visualScale.y <= 0f || float.IsNaN(visualScale.y) || float.IsInfinity(visualScale.y) ||
                visualScale.z <= 0f || float.IsNaN(visualScale.z) || float.IsInfinity(visualScale.z))
            {
                visualScale = Vector3.one;
            }

            if (heightOffset < 0f || float.IsNaN(heightOffset) || float.IsInfinity(heightOffset))
            {
                heightOffset = 0f;
            }

            if (attackDamage < 0f || float.IsNaN(attackDamage) || float.IsInfinity(attackDamage))
            {
                attackDamage = 0f;
            }

            if (windUpSeconds <= 0f || float.IsNaN(windUpSeconds) || float.IsInfinity(windUpSeconds))
            {
                windUpSeconds = 0.01f;
            }

            if (attackRange < 0f || float.IsNaN(attackRange) || float.IsInfinity(attackRange))
            {
                attackRange = 0f;
            }

            if (chaseRange < 0f || float.IsNaN(chaseRange) || float.IsInfinity(chaseRange))
            {
                chaseRange = 0f;
            }

            if (giveUpRange < chaseRange || float.IsNaN(giveUpRange) || float.IsInfinity(giveUpRange))
            {
                giveUpRange = chaseRange;
            }

            if (chaseSpeedMultiplier < 0f ||
                float.IsNaN(chaseSpeedMultiplier) ||
                float.IsInfinity(chaseSpeedMultiplier))
            {
                chaseSpeedMultiplier = 0f;
            }

            if (attackCooldownSeconds < 0f ||
                float.IsNaN(attackCooldownSeconds) ||
                float.IsInfinity(attackCooldownSeconds))
            {
                attackCooldownSeconds = 0f;
            }

            if (defenderAttackDamage < 0f ||
                float.IsNaN(defenderAttackDamage) ||
                float.IsInfinity(defenderAttackDamage))
            {
                defenderAttackDamage = 0f;
            }

            if (defenderAttackIntervalSeconds <= 0f ||
                float.IsNaN(defenderAttackIntervalSeconds) ||
                float.IsInfinity(defenderAttackIntervalSeconds))
            {
                defenderAttackIntervalSeconds = 0.01f;
            }
        }
    }
}
