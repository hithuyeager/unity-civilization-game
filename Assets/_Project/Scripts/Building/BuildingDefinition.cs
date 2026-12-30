using UnityEngine;

namespace Civilization.Building
{
    /// <summary>
    /// ScriptableObject configuration for a placeable building type.
    /// </summary>
    [CreateAssetMenu(fileName = "BuildingDefinition", menuName = "Civilization/Building Definition")]
    public sealed class BuildingDefinition : ScriptableObject
    {
        [SerializeField] private BuildingType type;
        [SerializeField] private string displayName;
        [SerializeField, Min(0)] private int woodCost;
        [SerializeField] private PrimitiveType primitiveType = PrimitiveType.Cube;
        [SerializeField] private Vector3 visualSize = Vector3.one;
        [SerializeField] private Color visualColor = Color.white;
        [SerializeField] private float verticalOffset;
        [SerializeField, Min(0f)] private float interactionRange;

        public BuildingType Type => type;
        public string DisplayName => displayName;
        public int WoodCost => woodCost;
        public PrimitiveType PrimitiveType => primitiveType;
        public Vector3 VisualSize => visualSize;
        public Color VisualColor => visualColor;
        public float VerticalOffset => verticalOffset;
        public float InteractionRange => interactionRange;

        private void OnValidate()
        {
            if (string.IsNullOrWhiteSpace(displayName))
            {
                displayName = type.ToString();
            }
            else
            {
                displayName = displayName.Trim();
            }

            if (woodCost < 0)
            {
                woodCost = 0;
            }

            if (visualSize.x <= 0f || float.IsNaN(visualSize.x) || float.IsInfinity(visualSize.x) ||
                visualSize.y <= 0f || float.IsNaN(visualSize.y) || float.IsInfinity(visualSize.y) ||
                visualSize.z <= 0f || float.IsNaN(visualSize.z) || float.IsInfinity(visualSize.z))
            {
                visualSize = Vector3.one;
            }

            if (float.IsNaN(verticalOffset) || float.IsInfinity(verticalOffset))
            {
                verticalOffset = 0f;
            }

            if (interactionRange < 0f || float.IsNaN(interactionRange) || float.IsInfinity(interactionRange))
            {
                interactionRange = 0f;
            }
        }
    }
}
