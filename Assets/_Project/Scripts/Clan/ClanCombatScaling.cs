using UnityEngine;

namespace Civilization.Clan
{
    /// <summary>
    /// Calculates defender damage from unchanged base values and the current clan level.
    /// </summary>
    public static class ClanCombatScaling
    {
        public const float DamageBonusPerLevel = 0.2f;
        public const int MinClanLevel = 1;
        public const int MaxClanLevel = 3;

        public static float DamageMultiplier(int clanLevel)
        {
            int clampedLevel = Mathf.Clamp(clanLevel, MinClanLevel, MaxClanLevel);
            return 1f + (clampedLevel - MinClanLevel) * DamageBonusPerLevel;
        }

        public static float ScaleDamage(float baseDamage, int clanLevel)
        {
            return Mathf.Max(0f, baseDamage) * DamageMultiplier(clanLevel);
        }
    }
}
