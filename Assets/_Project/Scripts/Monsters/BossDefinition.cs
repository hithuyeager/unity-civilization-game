using UnityEngine;

namespace Civilization.Monsters
{
    public static class BossIds
    {
        public const string Dragon = "dragon";
    }

    [CreateAssetMenu(fileName = "BossDefinition", menuName = "Civilization/Boss Definition")]
    public sealed class BossDefinition : ScriptableObject
    {
        [SerializeField] private string id;
        [SerializeField] private string displayName;
        [SerializeField, Min(0.01f)] private float maxHp = 200f;
        [SerializeField, Min(0f)] private float attackDamage = 15f;
        [SerializeField, Range(0f, 1f)] private float captureThreshold = 0.35f;
        [SerializeField, Min(0f)] private float respawnDelaySeconds = 600f;

        public string Id => id;
        public string DisplayName => displayName;
        public float MaxHp => maxHp;
        public float AttackDamage => attackDamage;
        public float CaptureThreshold => captureThreshold;
        public float RespawnDelaySeconds => respawnDelaySeconds;

        private void OnValidate()
        {
            id = id?.Trim();
            displayName = string.IsNullOrWhiteSpace(displayName) ? id : displayName.Trim();
            if (maxHp <= 0f || float.IsNaN(maxHp) || float.IsInfinity(maxHp))
            {
                maxHp = 200f;
            }

            if (attackDamage < 0f || float.IsNaN(attackDamage) || float.IsInfinity(attackDamage))
            {
                attackDamage = 0f;
            }

            captureThreshold = Mathf.Clamp01(captureThreshold);
            if (respawnDelaySeconds < 0f || float.IsNaN(respawnDelaySeconds) || float.IsInfinity(respawnDelaySeconds))
            {
                respawnDelaySeconds = 0f;
            }
        }
    }
}
