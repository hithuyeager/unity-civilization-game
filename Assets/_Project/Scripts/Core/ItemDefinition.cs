using UnityEngine;

namespace Civilization.Core
{
    public enum ItemCategory
    {
        Resource,
        Currency,
        Consumable
    }

    public enum ItemUseEffect
    {
        None,
        RestoreHealth,
        RestoreEnergy
    }

    [CreateAssetMenu(fileName = "ItemDefinition", menuName = "Civilization/Item Definition")]
    public sealed class ItemDefinition : ScriptableObject
    {
        [SerializeField] private string id;
        [SerializeField] private string displayName;
        [SerializeField] private ItemCategory category;
        [SerializeField, Min(1)] private int stackLimit = 9999;
        [SerializeField] private ItemUseEffect useEffect;
        [SerializeField, Min(0f)] private float restoreAmount;

        public string Id => id;
        public string DisplayName => displayName;
        public ItemCategory Category => category;
        public int StackLimit => stackLimit;
        public ItemUseEffect UseEffect => useEffect;
        public float RestoreAmount => restoreAmount;

        private void OnValidate()
        {
            id = id?.Trim();
            if (stackLimit < 1)
            {
                stackLimit = 1;
            }

            if (restoreAmount < 0f || float.IsNaN(restoreAmount) || float.IsInfinity(restoreAmount))
            {
                restoreAmount = 0f;
            }
        }
    }
}
