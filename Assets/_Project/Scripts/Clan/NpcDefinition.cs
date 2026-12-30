using UnityEngine;

namespace Civilization.Clan
{
    /// <summary>
    /// Identifies the NPC configuration templates used by NpcManager.
    /// </summary>
    public enum NpcRole
    {
        Villager,
        Guard
    }

    /// <summary>
    /// ScriptableObject configuration for friendly NPC visuals, spawn layout, and guard behaviour.
    /// </summary>
    [CreateAssetMenu(fileName = "NpcDefinition", menuName = "Civilization/NPC Definition")]
    public sealed class NpcDefinition : ScriptableObject
    {
        [SerializeField] private NpcRole role;
        [SerializeField] private string id;
        [SerializeField] private string displayName;

        [Header("Villager visuals")]
        [SerializeField] private PrimitiveType primitiveType = PrimitiveType.Capsule;
        [SerializeField, Min(0.01f)] private float visualScale = 0.8f;
        [SerializeField] private float houseSpawnHorizontalOffset = 2.25f;
        [SerializeField] private float houseSpawnVerticalOffset = -0.45f;
        [SerializeField] private Color femaleColor = new(0.2f, 0.75f, 0.9f, 1f);
        [SerializeField] private Color maleColor = new(0.95f, 0.55f, 0.2f, 1f);
        [SerializeField] private string femaleJob = "Gathering Wood";
        [SerializeField] private string maleJob = "Idle";

        [Header("Guard behaviour")]
        [SerializeField, Min(0f)] private float guardDetectionRange = 10f;
        [SerializeField, Min(0f)] private float guardLeashRange = 15f;
        [SerializeField, Min(0f)] private float guardAttackRange = 2f;
        [SerializeField, Min(0f)] private float guardAttackDamage = 20f;
        [SerializeField, Min(0.01f)] private float guardAttackInterval = 1.5f;
        [SerializeField, Min(0f)] private float guardMoveSpeed = 2.5f;
        [SerializeField, Min(1f)] private float guardBaseMaxHp = 100f;
        [SerializeField, Min(0f)] private float guardHpBonusPerClanLevelAbove1 = 0.2f;
        [SerializeField] private string guardJob = "Guarding Gate";

        public NpcRole Role => role;
        public string Id => id;
        public string DisplayName => displayName;
        public PrimitiveType PrimitiveType => primitiveType;
        public float VisualScale => visualScale;
        public float HouseSpawnHorizontalOffset => houseSpawnHorizontalOffset;
        public float HouseSpawnVerticalOffset => houseSpawnVerticalOffset;
        public Color FemaleColor => femaleColor;
        public Color MaleColor => maleColor;
        public string FemaleJob => femaleJob;
        public string MaleJob => maleJob;
        public float GuardDetectionRange => guardDetectionRange;
        public float GuardLeashRange => guardLeashRange;
        public float GuardAttackRange => guardAttackRange;
        public float GuardAttackDamage => guardAttackDamage;
        public float GuardAttackInterval => guardAttackInterval;
        public float GuardMoveSpeed => guardMoveSpeed;
        public float GuardBaseMaxHp => guardBaseMaxHp;
        public float GuardHpBonusPerClanLevelAbove1 => guardHpBonusPerClanLevelAbove1;
        public string GuardJob => guardJob;

        private void OnValidate()
        {
            id = id?.Trim();
            if (string.IsNullOrWhiteSpace(displayName))
            {
                displayName = string.IsNullOrWhiteSpace(id) ? role.ToString() : id;
            }
            else
            {
                displayName = displayName.Trim();
            }

            if (visualScale <= 0f || float.IsNaN(visualScale) || float.IsInfinity(visualScale))
            {
                visualScale = 0.8f;
            }

            if (float.IsNaN(houseSpawnHorizontalOffset) || float.IsInfinity(houseSpawnHorizontalOffset))
            {
                houseSpawnHorizontalOffset = 2.25f;
            }

            if (float.IsNaN(houseSpawnVerticalOffset) || float.IsInfinity(houseSpawnVerticalOffset))
            {
                houseSpawnVerticalOffset = -0.45f;
            }

            if (string.IsNullOrWhiteSpace(femaleJob))
            {
                femaleJob = "Gathering Wood";
            }

            if (string.IsNullOrWhiteSpace(maleJob))
            {
                maleJob = "Idle";
            }

            if (guardDetectionRange < 0f || float.IsNaN(guardDetectionRange) || float.IsInfinity(guardDetectionRange))
            {
                guardDetectionRange = 0f;
            }

            if (guardLeashRange < 0f || float.IsNaN(guardLeashRange) || float.IsInfinity(guardLeashRange))
            {
                guardLeashRange = 0f;
            }

            if (guardAttackRange < 0f || float.IsNaN(guardAttackRange) || float.IsInfinity(guardAttackRange))
            {
                guardAttackRange = 0f;
            }

            if (guardAttackDamage < 0f || float.IsNaN(guardAttackDamage) || float.IsInfinity(guardAttackDamage))
            {
                guardAttackDamage = 0f;
            }

            if (guardAttackInterval <= 0f ||
                float.IsNaN(guardAttackInterval) ||
                float.IsInfinity(guardAttackInterval))
            {
                guardAttackInterval = 0.01f;
            }

            if (guardMoveSpeed < 0f || float.IsNaN(guardMoveSpeed) || float.IsInfinity(guardMoveSpeed))
            {
                guardMoveSpeed = 0f;
            }

            if (guardBaseMaxHp < 1f || float.IsNaN(guardBaseMaxHp) || float.IsInfinity(guardBaseMaxHp))
            {
                guardBaseMaxHp = 1f;
            }

            if (guardHpBonusPerClanLevelAbove1 < 0f ||
                float.IsNaN(guardHpBonusPerClanLevelAbove1) ||
                float.IsInfinity(guardHpBonusPerClanLevelAbove1))
            {
                guardHpBonusPerClanLevelAbove1 = 0f;
            }

            if (string.IsNullOrWhiteSpace(guardJob))
            {
                guardJob = "Guarding Gate";
            }
        }
    }
}
