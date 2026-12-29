using UnityEngine;

namespace Civilization.Core
{
    public enum ItemCategory
    {
        Resource,
        Currency
    }

    [CreateAssetMenu(fileName = "ItemDefinition", menuName = "Civilization/Item Definition")]
    public sealed class ItemDefinition : ScriptableObject
    {
        [SerializeField] private string id;
        [SerializeField] private string displayName;
        [SerializeField] private ItemCategory category;
        [SerializeField, Min(1)] private int stackLimit = 9999;

        public string Id => id;
        public string DisplayName => displayName;
        public ItemCategory Category => category;
        public int StackLimit => stackLimit;

        private void OnValidate()
        {
            id = id?.Trim();
            if (stackLimit < 1)
            {
                stackLimit = 1;
            }
        }
    }
}
