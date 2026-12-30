using UnityEngine;

namespace Civilization.Clan
{
    /// <summary>
    /// Calculates defender damage from unchanged base values and the current clan level.
    /// </summary>
    public static class ClanCombatScaling
    {
        public const float DamageBonusPerLevel = 0.2f;
        public const float DefenderHealthBonusPerLevel = 0.2f;
        public const int MinClanLevel = 1;
        public const int MaxClanLevel = 3;

        public static float DamageMultiplier(int clanLevel)
        {
            int clampedLevel = Mathf.Clamp(clanLevel, MinClanLevel, MaxClanLevel);
            return 1f + (clampedLevel - MinClanLevel) * DamageBonusPerLevel;
        }

        public static float ScaleDamage(float baseDamage, int clanLevel)
        {
            return SanitizeNonNegative(baseDamage) * DamageMultiplier(clanLevel);
        }

        public static float DefenderHealthMultiplier(int clanLevel, float bonusPerLevelAboveMin = DefenderHealthBonusPerLevel)
        {
            int clampedLevel = Mathf.Clamp(clanLevel, MinClanLevel, MaxClanLevel);
            return 1f + (clampedLevel - MinClanLevel) * SanitizeNonNegative(bonusPerLevelAboveMin);
        }

        public static float ScaleDefenderHealth(
            float baseHealth,
            int clanLevel,
            float bonusPerLevelAboveMin = DefenderHealthBonusPerLevel)
        {
            return SanitizeMinimum(baseHealth, 0.01f) * DefenderHealthMultiplier(clanLevel, bonusPerLevelAboveMin);
        }

        private static bool IsFinite(float value)
        {
            return !float.IsNaN(value) && !float.IsInfinity(value);
        }

        private static float SanitizeNonNegative(float value)
        {
            return IsFinite(value) ? Mathf.Max(0f, value) : 0f;
        }

        private static float SanitizeMinimum(float value, float minimum)
        {
            return IsFinite(value) ? Mathf.Max(minimum, value) : minimum;
        }
    }
}
