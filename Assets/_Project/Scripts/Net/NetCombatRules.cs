using Civilization.Core;
using Civilization.Monsters;
using UnityEngine;

namespace Civilization.Net
{
    /// <summary>
    /// Single-player combat and wild-monster values shared by the networked combat components.
    /// </summary>
    public static class NetCombatRules
    {
        public const float MaxHealth = 100f;

        public const float FirstHitDamage = 20f;
        public const float SecondHitDamage = 20f;
        public const float ThirdHitDamage = 35f;
        public const float AttackRange = 4f;
        public const float AttackCooldownSeconds = 0.5f;
        public const float AttackFacingDotMin = 0f;
        public const float ComboResetSeconds = 0.8f;
        public const float RespawnProtectionSeconds = 3f;

        public const int DefaultWildMonsterCount = 6;
        public const float DefaultMaxHp = 100f;
        public const float DefaultRoamingRadius = 3f;
        public const float DefaultMinimumPlayerSpawnDistance = 25f;
        public const float DefaultSpawnBoundaryPadding = 5f;

        public const float WildMoveSpeed = 1.25f;
        public const float BoundaryPadding = 2f;
        public const float FleeDistance = 12f;
        public const float FleeDuration = 3f;
        public const float FleeSpeedMultiplier = 2f;
        public const float DogFleeThreshold = 0.35f;

        public const float DogAttackDamage = 10f;
        public const float DogWindUpSeconds = 0.8f;
        public const float DogAttackRange = 2.5f;
        public const float DogChaseRange = 12f;
        public const float DogGiveUpRange = 18f;
        public const float DogChaseSpeedMultiplier = 1.8f;
        public const float DogAttackCooldownSeconds = 0.6f;

        public const float BossAttackRange = 6f;
        public const float BossAttackInterval = 2.5f;
        public const float BossSpawnHeight = 2.5f;
        public const float BossDamage = 25f;
        public const float BossInteractionRange = 6f;

        public const string DefaultDropItemId = ItemIds.Berries;
        public const int DefaultDropAmount = 1;

        public static float GetComboDamage(int comboIndex)
        {
            switch (comboIndex % 3)
            {
                case 0:
                    return FirstHitDamage;
                case 1:
                    return SecondHitDamage;
                default:
                    return ThirdHitDamage;
            }
        }

        public static int GetNextComboIndex(int comboIndex)
        {
            return (comboIndex + 1) % 3;
        }

        public static string GetDropItemId(MonsterSpecies species)
        {
            return DefaultDropItemId;
        }

        public static int GetDropAmount(MonsterSpecies species)
        {
            return DefaultDropAmount;
        }

        public static string GetDisplayName(MonsterSpecies species)
        {
            return species.ToString();
        }

        public static PrimitiveType GetPrimitiveType(MonsterSpecies species)
        {
            switch (species)
            {
                case MonsterSpecies.Bird:
                    return PrimitiveType.Sphere;
                case MonsterSpecies.Horse:
                case MonsterSpecies.Dog:
                default:
                    return PrimitiveType.Cube;
            }
        }

        public static Vector3 GetVisualScale(MonsterSpecies species)
        {
            switch (species)
            {
                case MonsterSpecies.Horse:
                    return new Vector3(1.5f, 1.2f, 2f);
                case MonsterSpecies.Bird:
                    return Vector3.one * 0.8f;
                case MonsterSpecies.Dog:
                    return new Vector3(1.2f, 0.9f, 1.4f);
                default:
                    return Vector3.one;
            }
        }

        public static float GetHeightOffset(MonsterSpecies species)
        {
            switch (species)
            {
                case MonsterSpecies.Horse:
                    return 0.6f;
                case MonsterSpecies.Bird:
                    return 2f;
                case MonsterSpecies.Dog:
                    return 0.45f;
                default:
                    return 0f;
            }
        }

        public static Color GetVisualColor(MonsterSpecies species)
        {
            switch (species)
            {
                case MonsterSpecies.Horse:
                    return new Color(0.45f, 0.24f, 0.1f);
                case MonsterSpecies.Bird:
                    return Color.cyan;
                case MonsterSpecies.Dog:
                    return new Color(0.72f, 0.55f, 0.35f);
                default:
                    return Color.white;
            }
        }
    }
}
