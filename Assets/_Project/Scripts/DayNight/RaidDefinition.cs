using Civilization.Monsters;
using UnityEngine;

namespace Civilization.DayNight
{
    /// <summary>
    /// ScriptableObject configuration for a nighttime raid wave and its optional boss.
    /// </summary>
    [CreateAssetMenu(fileName = "RaidDefinition", menuName = "Civilization/Raid Definition")]
    public sealed class RaidDefinition : ScriptableObject
    {
        [SerializeField] private string id;
        [SerializeField] private string displayName;
        [SerializeField] private BossDefinition boss;

        [Header("Raid rules")]
        [SerializeField, Min(1)] private int requiredClanLevel = 2;
        [SerializeField, Min(1)] private int vampireCount = 3;
        [SerializeField, Min(0f)] private float spawnRetrySeconds = 5f;

        [Header("Spawn selection")]
        [SerializeField, Min(0f)] private float spawnDistanceMin = 2f;
        [SerializeField, Min(0f)] private float spawnDistanceMax = 8f;
        [SerializeField, Min(0.01f)] private float spawnDistanceStep = 2f;
        [SerializeField, Min(0f)] private float spawnAlongOffset = 3f;
        [SerializeField, Min(0f)] private float spawnMinimumSeparation = 2f;
        [SerializeField, Min(0f)] private float spawnBuildingClearance = 4.5f;
        [SerializeField, Min(0f)] private float spawnResourceClearance = 2.5f;
        [SerializeField, Min(0f)] private float spawnPerimeterClearance = 1.5f;
        [SerializeField, Min(0f)] private float spawnHeightOffset = 1f;

        [Header("Vampire combat")]
        [SerializeField, Min(0.01f)] private float vampireMaxHp = 60f;
        [SerializeField, Min(0f)] private float vampireMoveSpeed = 3.5f;
        [SerializeField, Min(0f)] private float vampireAttackDamage = 12f;
        [SerializeField, Min(0f)] private float vampireWallDamage = 15f;
        [SerializeField, Min(0.01f)] private float vampireAttackIntervalSeconds = 1f;
        [SerializeField, Min(0f)] private float vampireAttackRange = 2f;
        [SerializeField, Min(0.01f)] private float vampireStuckCheckSeconds = 1.5f;
        [SerializeField, Min(0f)] private float vampireStuckMinProgress = 0.25f;
        [SerializeField, Min(0f)] private float vampireStuckRepositionDistance = 2f;
        [SerializeField, Min(0f)] private float vampireBreachInsetDistance = 2.5f;

        [Header("Vampire presentation")]
        [SerializeField] private Vector3 vampireScale = new(0.85f, 1.05f, 0.85f);
        [SerializeField] private Color vampireColor = new(0.34f, 0.06f, 0.42f, 1f);

        public string Id => id;
        public string DisplayName => displayName;
        public BossDefinition Boss => boss;
        public int RequiredClanLevel => requiredClanLevel;
        public int VampireCount => vampireCount;
        public float SpawnRetrySeconds => spawnRetrySeconds;
        public float SpawnDistanceMin => spawnDistanceMin;
        public float SpawnDistanceMax => spawnDistanceMax;
        public float SpawnDistanceStep => spawnDistanceStep;
        public float SpawnAlongOffset => spawnAlongOffset;
        public float SpawnMinimumSeparation => spawnMinimumSeparation;
        public float SpawnBuildingClearance => spawnBuildingClearance;
        public float SpawnResourceClearance => spawnResourceClearance;
        public float SpawnPerimeterClearance => spawnPerimeterClearance;
        public float SpawnHeightOffset => spawnHeightOffset;
        public float VampireMaxHp => vampireMaxHp;
        public float VampireMoveSpeed => vampireMoveSpeed;
        public float VampireAttackDamage => vampireAttackDamage;
        public float VampireWallDamage => vampireWallDamage;
        public float VampireAttackIntervalSeconds => vampireAttackIntervalSeconds;
        public float VampireAttackRange => vampireAttackRange;
        public float VampireStuckCheckSeconds => vampireStuckCheckSeconds;
        public float VampireStuckMinProgress => vampireStuckMinProgress;
        public float VampireStuckRepositionDistance => vampireStuckRepositionDistance;
        public float VampireBreachInsetDistance => vampireBreachInsetDistance;
        public Vector3 VampireScale => vampireScale;
        public Color VampireColor => vampireColor;

        private void OnValidate()
        {
            id = id?.Trim();
            if (string.IsNullOrWhiteSpace(displayName))
            {
                displayName = string.IsNullOrWhiteSpace(id) ? name : id;
            }
            else
            {
                displayName = displayName.Trim();
            }

            requiredClanLevel = Mathf.Max(1, requiredClanLevel);
            vampireCount = Mathf.Max(1, vampireCount);
            spawnRetrySeconds = SanitizeNonNegative(spawnRetrySeconds);
            spawnDistanceMin = SanitizeNonNegative(spawnDistanceMin);
            spawnDistanceMax = Mathf.Max(spawnDistanceMin, SanitizeNonNegative(spawnDistanceMax));
            spawnDistanceStep = Mathf.Max(0.01f, SanitizeNonNegative(spawnDistanceStep));
            spawnAlongOffset = SanitizeNonNegative(spawnAlongOffset);
            spawnMinimumSeparation = SanitizeNonNegative(spawnMinimumSeparation);
            spawnBuildingClearance = SanitizeNonNegative(spawnBuildingClearance);
            spawnResourceClearance = SanitizeNonNegative(spawnResourceClearance);
            spawnPerimeterClearance = SanitizeNonNegative(spawnPerimeterClearance);
            spawnHeightOffset = SanitizeNonNegative(spawnHeightOffset);
            vampireMaxHp = Mathf.Max(0.01f, SanitizeNonNegative(vampireMaxHp));
            vampireMoveSpeed = SanitizeNonNegative(vampireMoveSpeed);
            vampireAttackDamage = SanitizeNonNegative(vampireAttackDamage);
            vampireWallDamage = SanitizeNonNegative(vampireWallDamage);
            vampireAttackIntervalSeconds = Mathf.Max(0.01f, SanitizeNonNegative(vampireAttackIntervalSeconds));
            vampireAttackRange = SanitizeNonNegative(vampireAttackRange);
            vampireStuckCheckSeconds = Mathf.Max(0.01f, SanitizeNonNegative(vampireStuckCheckSeconds));
            vampireStuckMinProgress = SanitizeNonNegative(vampireStuckMinProgress);
            vampireStuckRepositionDistance = SanitizeNonNegative(vampireStuckRepositionDistance);
            vampireBreachInsetDistance = SanitizeNonNegative(vampireBreachInsetDistance);
        }

        private static float SanitizeNonNegative(float value)
        {
            return value < 0f || float.IsNaN(value) || float.IsInfinity(value) ? 0f : value;
        }
    }
}
