using System;
using Civilization.Building;
using Civilization.Net;
using Civilization.World;
using Unity.Netcode;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Civilization.Editor
{
    /// <summary>
    /// Performs all scene and prefab setup for per-player networked walls and gates.
    /// </summary>
    public static class NetWallsSetup
    {
        private const string NetWorldScenePath = "Assets/Scenes/NetWorld.unity";
        private const string WallDefinitionPath = "Assets/_Project/Data/Buildings/Wall.asset";
        private const string PlayerPrefabPath = "Assets/_Project/NetWorldPlayer.prefab";
        private const string NetLandManagerObjectName = "NetLandManager";
        private const string HexGridHostName = "WorldManager";

        [MenuItem("Tools/Setup Net Walls")]
        public static void SetupNetWalls()
        {
            Debug.Log("[NetWallsSetup] Starting Net Walls setup.");

            Scene netWorldScene = default;
            bool openedNetWorld = false;

            try
            {
                if (!EnsureNetWorldScene(out netWorldScene, out openedNetWorld))
                {
                    return;
                }

                if (!EnsureHexGrid(netWorldScene, out HexGridManager hexGrid))
                {
                    return;
                }

                NetLandManager manager = EnsureLandManager(netWorldScene, hexGrid);
                if (manager == null)
                {
                    return;
                }

                BuildingDefinition wallDefinition =
                    AssetDatabase.LoadAssetAtPath<BuildingDefinition>(WallDefinitionPath);
                if (wallDefinition == null)
                {
                    Debug.LogError(
                        $"[NetWallsSetup] Wall definition was not found at '{WallDefinitionPath}'.");
                    return;
                }

                if (!EnsureWallsComponent(manager, hexGrid, wallDefinition))
                {
                    return;
                }

                if (!EnsurePlayerComponent())
                {
                    return;
                }

                EditorSceneManager.MarkSceneDirty(netWorldScene);
                if (!EditorSceneManager.SaveScene(netWorldScene, NetWorldScenePath))
                {
                    Debug.LogError($"[NetWallsSetup] Failed to save scene '{NetWorldScenePath}'.");
                    return;
                }

                AssetDatabase.SaveAssets();
                Debug.Log("[NetWallsSetup] Net Walls setup complete.");
            }
            catch (Exception exception)
            {
                Debug.LogError($"[NetWallsSetup] Setup failed with an exception: {exception}");
            }
            finally
            {
                if (openedNetWorld && netWorldScene.IsValid() && netWorldScene.isLoaded)
                {
                    EditorSceneManager.CloseScene(netWorldScene, true);
                    Debug.Log("[NetWallsSetup] Closed NetWorld after saving setup changes.");
                }
            }
        }

        private static bool EnsureNetWorldScene(out Scene scene, out bool openedScene)
        {
            openedScene = false;
            scene = SceneManager.GetSceneByPath(NetWorldScenePath);
            if (scene.IsValid() && scene.isLoaded)
            {
                Debug.Log("[NetWallsSetup] NetWorld is already open.");
                return true;
            }

            if (AssetDatabase.LoadAssetAtPath<SceneAsset>(NetWorldScenePath) == null)
            {
                Debug.LogError($"[NetWallsSetup] Scene '{NetWorldScenePath}' was not found.");
                return false;
            }

            scene = EditorSceneManager.OpenScene(NetWorldScenePath, OpenSceneMode.Additive);
            if (!scene.IsValid() || !scene.isLoaded)
            {
                Debug.LogError($"[NetWallsSetup] Could not open '{NetWorldScenePath}'.");
                return false;
            }

            openedScene = true;
            Debug.Log($"[NetWallsSetup] Opened '{NetWorldScenePath}'.");
            return true;
        }

        private static bool EnsureHexGrid(Scene scene, out HexGridManager hexGrid)
        {
            hexGrid = FindInScene<HexGridManager>(scene);
            if (hexGrid != null)
            {
                return true;
            }

            GameObject host = FindRoot(scene, HexGridHostName);
            if (host == null)
            {
                host = new GameObject(HexGridHostName);
                SceneManager.MoveGameObjectToScene(host, scene);
            }

            hexGrid = host.AddComponent<HexGridManager>();
            if (hexGrid == null)
            {
                Debug.LogError("[NetWallsSetup] Could not add HexGridManager.");
                return false;
            }

            Debug.Log("[NetWallsSetup] Added HexGridManager to WorldManager.");
            return true;
        }

        private static NetLandManager EnsureLandManager(Scene scene, HexGridManager hexGrid)
        {
            NetLandManager manager = FindInScene<NetLandManager>(scene);
            if (manager == null)
            {
                GameObject host = FindRoot(scene, NetLandManagerObjectName);
                if (host == null)
                {
                    host = new GameObject(NetLandManagerObjectName);
                    SceneManager.MoveGameObjectToScene(host, scene);
                }

                if (host.GetComponent<NetworkObject>() == null)
                {
                    host.AddComponent<NetworkObject>();
                }

                manager = host.AddComponent<NetLandManager>();
                if (manager == null)
                {
                    Debug.LogError("[NetWallsSetup] Could not add NetLandManager.");
                    return null;
                }

                Debug.Log("[NetWallsSetup] Created NetLandManager in NetWorld.");
            }
            else if (manager.GetComponent<NetworkObject>() == null)
            {
                manager.gameObject.AddComponent<NetworkObject>();
                Debug.Log("[NetWallsSetup] Added missing NetworkObject to NetLandManager.");
            }

            SerializedObject serializedManager = new SerializedObject(manager);
            SerializedProperty gridProperty = serializedManager.FindProperty("hexGrid");
            if (gridProperty == null)
            {
                Debug.LogError("[NetWallsSetup] NetLandManager does not expose serialized field 'hexGrid'.");
                return null;
            }

            if (gridProperty.objectReferenceValue != hexGrid)
            {
                gridProperty.objectReferenceValue = hexGrid;
                serializedManager.ApplyModifiedPropertiesWithoutUndo();
                Debug.Log("[NetWallsSetup] Assigned HexGridManager to NetLandManager.");
            }

            return manager;
        }

        private static bool EnsureWallsComponent(
            NetLandManager manager,
            HexGridManager hexGrid,
            BuildingDefinition wallDefinition)
        {
            NetLandWalls walls = manager.GetComponent<NetLandWalls>();
            if (walls == null)
            {
                walls = manager.gameObject.AddComponent<NetLandWalls>();
                if (walls == null)
                {
                    Debug.LogError("[NetWallsSetup] Could not add NetLandWalls to NetLandManager.");
                    return false;
                }

                Debug.Log("[NetWallsSetup] Added NetLandWalls to NetLandManager.");
            }
            else
            {
                Debug.Log("[NetWallsSetup] NetLandWalls is already present on NetLandManager.");
            }

            SerializedObject serializedWalls = new SerializedObject(walls);
            SerializedProperty landManagerProperty = serializedWalls.FindProperty("landManager");
            SerializedProperty hexGridProperty = serializedWalls.FindProperty("hexGrid");
            SerializedProperty wallDefinitionProperty = serializedWalls.FindProperty("wallDefinition");
            if (landManagerProperty == null ||
                hexGridProperty == null ||
                wallDefinitionProperty == null)
            {
                Debug.LogError(
                    "[NetWallsSetup] NetLandWalls does not expose the expected serialized fields.");
                return false;
            }

            landManagerProperty.objectReferenceValue = manager;
            hexGridProperty.objectReferenceValue = hexGrid;
            wallDefinitionProperty.objectReferenceValue = wallDefinition;
            serializedWalls.ApplyModifiedPropertiesWithoutUndo();
            Debug.Log(
                $"[NetWallsSetup] Wired NetLandWalls to NetLandManager, HexGridManager and '{WallDefinitionPath}'.");
            return true;
        }

        private static bool EnsurePlayerComponent()
        {
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PlayerPrefabPath);
            if (prefab == null)
            {
                Debug.LogError($"[NetWallsSetup] Player prefab '{PlayerPrefabPath}' was not found.");
                return false;
            }

            GameObject root = PrefabUtility.LoadPrefabContents(PlayerPrefabPath);
            if (root == null)
            {
                Debug.LogError(
                    $"[NetWallsSetup] Could not load '{PlayerPrefabPath}' for editing.");
                return false;
            }

            try
            {
                if (root.GetComponent<NetworkObject>() == null)
                {
                    Debug.LogError("[NetWallsSetup] The player prefab has no NetworkObject.");
                    return false;
                }

                if (root.GetComponent<NetLandPlayer>() != null)
                {
                    Debug.Log("[NetWallsSetup] NetLandPlayer is already present on the player prefab.");
                    return true;
                }

                if (root.AddComponent<NetLandPlayer>() == null)
                {
                    Debug.LogError("[NetWallsSetup] Could not add NetLandPlayer to the player prefab.");
                    return false;
                }

                GameObject savedPrefab = PrefabUtility.SaveAsPrefabAsset(root, PlayerPrefabPath);
                if (savedPrefab == null)
                {
                    Debug.LogError($"[NetWallsSetup] Could not save '{PlayerPrefabPath}'.");
                    return false;
                }

                Debug.Log("[NetWallsSetup] Added NetLandPlayer and saved the player prefab.");
                return true;
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }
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

        private static GameObject FindRoot(Scene scene, string objectName)
        {
            foreach (GameObject root in scene.GetRootGameObjects())
            {
                if (root.name == objectName)
                {
                    return root;
                }
            }

            return null;
        }
    }
}
