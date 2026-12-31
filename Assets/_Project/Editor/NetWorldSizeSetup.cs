using System;
using Civilization.World;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Civilization.Editor
{
    /// <summary>
    /// Resizes the networked world to grid radius 35 and scales the NetWorld ground to fit.
    /// MainScene is never opened or modified.
    /// </summary>
    public static class NetWorldSizeSetup
    {
        public const int TargetGridRadius = 35;

        private const string NetWorldScenePath = "Assets/Scenes/NetWorld.unity";
        private const string GroundObjectName = "Plane (1)";
        private const float GroundPaddingHexRadii = 1f;
        private const float PlaneMeshDefaultSize = 10f;

        [MenuItem("Tools/Setup Net World Size")]
        public static void SetupNetWorldSize()
        {
            Debug.Log("[NetWorldSizeSetup] Starting NetWorld size setup.");

            Scene netWorldScene = default;
            bool openedNetWorld = false;
            try
            {
                if (!EnsureNetWorldScene(out netWorldScene, out openedNetWorld))
                {
                    return;
                }

                HexGridManager hexGrid = FindInScene<HexGridManager>(netWorldScene);
                if (hexGrid == null)
                {
                    Debug.LogError("[NetWorldSizeSetup] NetWorld has no HexGridManager.");
                    return;
                }

                SerializedObject serializedGrid = new SerializedObject(hexGrid);
                SerializedProperty gridRadiusProperty = serializedGrid.FindProperty("gridRadius");
                if (gridRadiusProperty == null)
                {
                    Debug.LogError("[NetWorldSizeSetup] HexGridManager does not expose serialized 'gridRadius'.");
                    return;
                }

                Transform ground = FindTransform(netWorldScene, GroundObjectName);
                if (ground == null)
                {
                    Debug.LogError(
                        $"[NetWorldSizeSetup] Ground object '{GroundObjectName}' was not found in NetWorld.");
                    return;
                }

                int previousRadius = gridRadiusProperty.intValue;
                if (previousRadius != TargetGridRadius)
                {
                    gridRadiusProperty.intValue = TargetGridRadius;
                    serializedGrid.ApplyModifiedPropertiesWithoutUndo();
                    Debug.Log(
                        $"[NetWorldSizeSetup] Set HexGridManager.gridRadius from {previousRadius} to {TargetGridRadius}.");
                }
                else
                {
                    Debug.Log($"[NetWorldSizeSetup] HexGridManager.gridRadius is already {TargetGridRadius}.");
                }

                float groundSide = CalculateGroundSide(hexGrid.HexRadius, TargetGridRadius);
                ResizeGround(ground, groundSide);

                EditorSceneManager.MarkSceneDirty(netWorldScene);
                if (!EditorSceneManager.SaveScene(netWorldScene, NetWorldScenePath))
                {
                    Debug.LogError($"[NetWorldSizeSetup] Failed to save scene '{NetWorldScenePath}'.");
                    return;
                }

                AssetDatabase.SaveAssets();
                int hexCount = 3 * TargetGridRadius * (TargetGridRadius + 1) + 1;
                Debug.Log(
                    $"[NetWorldSizeSetup] NetWorld ready: gridRadius={TargetGridRadius}, hexes={hexCount}, " +
                    $"ground '{GroundObjectName}' side={groundSide:0.##}, scale=({ground.localScale.x:0.###}, " +
                    $"{ground.localScale.y:0.###}, {ground.localScale.z:0.###}). MainScene was not modified.");
            }
            catch (Exception exception)
            {
                Debug.LogError($"[NetWorldSizeSetup] Setup failed with an exception: {exception}");
            }
            finally
            {
                if (openedNetWorld && netWorldScene.IsValid() && netWorldScene.isLoaded)
                {
                    EditorSceneManager.CloseScene(netWorldScene, true);
                    Debug.Log("[NetWorldSizeSetup] Closed NetWorld after saving setup changes.");
                }
            }
        }

        /// <summary>
        /// Returns a square ground side that contains every flat-top hex corner plus one hex of padding.
        /// </summary>
        public static float CalculateGroundSide(float hexRadius, int gridRadius)
        {
            float halfWidth = hexRadius * (1.5f * gridRadius + 1f);
            float halfDepth = hexRadius * (Mathf.Sqrt(3f) * gridRadius + 1f);
            return 2f * Mathf.Max(halfWidth, halfDepth) + 2f * GroundPaddingHexRadii * hexRadius;
        }

        private static bool EnsureNetWorldScene(out Scene scene, out bool openedScene)
        {
            openedScene = false;
            scene = SceneManager.GetSceneByPath(NetWorldScenePath);
            if (scene.IsValid() && scene.isLoaded)
            {
                return true;
            }

            if (AssetDatabase.LoadAssetAtPath<SceneAsset>(NetWorldScenePath) == null)
            {
                Debug.LogError($"[NetWorldSizeSetup] Scene '{NetWorldScenePath}' was not found.");
                return false;
            }

            scene = EditorSceneManager.OpenScene(NetWorldScenePath, OpenSceneMode.Additive);
            if (!scene.IsValid() || !scene.isLoaded || scene.path != NetWorldScenePath)
            {
                Debug.LogError($"[NetWorldSizeSetup] Could not open '{NetWorldScenePath}'.");
                return false;
            }

            openedScene = true;
            return true;
        }

        private static void ResizeGround(Transform ground, float sideLength)
        {
            MeshFilter filter = ground.GetComponent<MeshFilter>();
            float meshSizeX = PlaneMeshDefaultSize;
            float meshSizeZ = PlaneMeshDefaultSize;
            if (filter != null && filter.sharedMesh != null)
            {
                Vector3 meshSize = filter.sharedMesh.bounds.size;
                if (meshSize.x > 0f && meshSize.z > 0f)
                {
                    meshSizeX = meshSize.x;
                    meshSizeZ = meshSize.z;
                }
            }

            float parentScaleX = ground.parent != null ? Mathf.Abs(ground.parent.lossyScale.x) : 1f;
            float parentScaleZ = ground.parent != null ? Mathf.Abs(ground.parent.lossyScale.z) : 1f;
            if (parentScaleX <= 0.0001f)
            {
                parentScaleX = 1f;
            }

            if (parentScaleZ <= 0.0001f)
            {
                parentScaleZ = 1f;
            }

            Vector3 scale = ground.localScale;
            scale.x = sideLength / (meshSizeX * parentScaleX);
            scale.z = sideLength / (meshSizeZ * parentScaleZ);
            ground.localScale = scale;
        }

        private static T FindInScene<T>(Scene scene) where T : Component
        {
            foreach (GameObject root in scene.GetRootGameObjects())
            {
                T component = root.GetComponentInChildren<T>(true);
                if (component != null)
                {
                    return component;
                }
            }

            return null;
        }

        private static Transform FindTransform(Scene scene, string objectName)
        {
            foreach (GameObject root in scene.GetRootGameObjects())
            {
                Transform[] transforms = root.GetComponentsInChildren<Transform>(true);
                for (int i = 0; i < transforms.Length; i++)
                {
                    if (transforms[i].name == objectName)
                    {
                        return transforms[i];
                    }
                }
            }

            return null;
        }
    }
}
