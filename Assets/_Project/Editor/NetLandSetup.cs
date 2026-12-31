using System;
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
    /// Performs all scene and prefab setup for per-player networked land.
    /// </summary>
    public static class NetLandSetup
    {
        private const int StepCount = 5;
        private const string NetWorldScenePath = "Assets/Scenes/NetWorld.unity";
        private const string PlayerPrefabPath = "Assets/_Project/NetWorldPlayer.prefab";
        private const string DefaultNetworkPrefabsPath = "Assets/DefaultNetworkPrefabs.asset";
        private const string NetLandManagerObjectName = "NetLandManager";
        private const string HexGridHostName = "WorldManager";

        [MenuItem("Tools/Setup Net Land")]
        public static void SetupNetLand()
        {
            Debug.Log("[NetLandSetup] Starting Net Land setup.");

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

                if (!EnsureLandManager(netWorldScene, hexGrid))
                {
                    return;
                }

                if (!EnsurePlayerComponent())
                {
                    return;
                }

                if (!EnsureNetworkConfiguration(netWorldScene))
                {
                    return;
                }

                EditorSceneManager.MarkSceneDirty(netWorldScene);
                if (!EditorSceneManager.SaveScene(netWorldScene, NetWorldScenePath))
                {
                    Debug.LogError($"[NetLandSetup] Failed to save scene '{NetWorldScenePath}'.");
                    return;
                }

                AssetDatabase.SaveAssets();
                Debug.Log("[NetLandSetup] Net Land setup complete.");
            }
            catch (Exception exception)
            {
                Debug.LogError($"[NetLandSetup] Setup failed with an exception: {exception}");
            }
            finally
            {
                if (openedNetWorld && netWorldScene.IsValid() && netWorldScene.isLoaded)
                {
                    EditorSceneManager.CloseScene(netWorldScene, true);
                    Debug.Log("[NetLandSetup] Closed NetWorld after saving setup changes.");
                }
            }
        }

        private static bool EnsureNetWorldScene(out Scene scene, out bool openedScene)
        {
            Debug.Log($"[NetLandSetup] Step 1/{StepCount}: Ensuring scene '{NetWorldScenePath}' is open.");
            openedScene = false;
            scene = SceneManager.GetSceneByPath(NetWorldScenePath);
            if (scene.IsValid() && scene.isLoaded)
            {
                Debug.Log("[NetLandSetup] Step 1/5: NetWorld is already open.");
                return true;
            }

            if (AssetDatabase.LoadAssetAtPath<SceneAsset>(NetWorldScenePath) == null)
            {
                Debug.LogError($"[NetLandSetup] Step 1/5 failed: scene '{NetWorldScenePath}' was not found.");
                return false;
            }

            scene = EditorSceneManager.OpenScene(NetWorldScenePath, OpenSceneMode.Additive);
            if (!scene.IsValid() || !scene.isLoaded)
            {
                Debug.LogError($"[NetLandSetup] Step 1/5 failed: could not open '{NetWorldScenePath}'.");
                return false;
            }

            openedScene = true;
            Debug.Log($"[NetLandSetup] Step 1/5: Opened '{NetWorldScenePath}'.");
            return true;
        }

        private static bool EnsureHexGrid(Scene scene, out HexGridManager hexGrid)
        {
            Debug.Log($"[NetLandSetup] Step 2/{StepCount}: Ensuring HexGridManager in NetWorld.");
            hexGrid = FindInScene<HexGridManager>(scene);
            if (hexGrid != null)
            {
                Debug.Log($"[NetLandSetup] Step 2/5: Found HexGridManager on '{hexGrid.name}'.");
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
                Debug.LogError("[NetLandSetup] Step 2/5 failed: could not add HexGridManager.");
                return false;
            }

            Debug.Log($"[NetLandSetup] Step 2/5: Added HexGridManager to '{HexGridHostName}'.");
            return true;
        }

        private static bool EnsureLandManager(Scene scene, HexGridManager hexGrid)
        {
            Debug.Log($"[NetLandSetup] Step 3/{StepCount}: Ensuring NetLandManager object and references.");
            NetLandManager manager = FindInScene<NetLandManager>(scene);
            if (manager == null)
            {
                GameObject host = FindRoot(scene, NetLandManagerObjectName);
                if (host == null)
                {
                    host = new GameObject(NetLandManagerObjectName);
                    SceneManager.MoveGameObjectToScene(host, scene);
                    Debug.Log($"[NetLandSetup] Step 3/5: Created '{NetLandManagerObjectName}' in NetWorld.");
                }

                if (host.GetComponent<NetworkObject>() == null)
                {
                    host.AddComponent<NetworkObject>();
                    Debug.Log("[NetLandSetup] Step 3/5: Added NetworkObject to NetLandManager.");
                }

                manager = host.GetComponent<NetLandManager>();
                if (manager == null)
                {
                    manager = host.AddComponent<NetLandManager>();
                }

                if (manager == null)
                {
                    Debug.LogError("[NetLandSetup] Step 3/5 failed: could not add NetLandManager.");
                    return false;
                }

                Debug.Log("[NetLandSetup] Step 3/5: Added NetLandManager component.");
            }
            else
            {
                Debug.Log($"[NetLandSetup] Step 3/5: Found NetLandManager on '{manager.name}'.");
                if (manager.GetComponent<NetworkObject>() == null)
                {
                    manager.gameObject.AddComponent<NetworkObject>();
                    Debug.Log("[NetLandSetup] Step 3/5: Added missing NetworkObject to the existing NetLandManager.");
                }
            }

            SerializedObject serializedManager = new SerializedObject(manager);
            SerializedProperty gridProperty = serializedManager.FindProperty("hexGrid");
            SerializedProperty goldProperty = serializedManager.FindProperty("goldCost");
            SerializedProperty woodProperty = serializedManager.FindProperty("woodCost");
            if (gridProperty == null || goldProperty == null || woodProperty == null)
            {
                Debug.LogError(
                    "[NetLandSetup] Step 3/5 failed: NetLandManager does not expose the expected serialized fields.");
                return false;
            }

            if (gridProperty.objectReferenceValue != hexGrid)
            {
                gridProperty.objectReferenceValue = hexGrid;
                serializedManager.ApplyModifiedPropertiesWithoutUndo();
                Debug.Log($"[NetLandSetup] Step 3/5: Assigned HexGridManager '{hexGrid.name}' to NetLandManager.");
            }
            else
            {
                Debug.Log("[NetLandSetup] Step 3/5: HexGridManager reference is already assigned.");
            }

            Debug.Log(
                "[NetLandSetup] Step 3/5: Preserved editable costs " +
                $"({goldProperty.intValue} Gold, {woodProperty.intValue} Wood); setup never overwrites them.");
            return true;
        }

        private static bool EnsurePlayerComponent()
        {
            Debug.Log($"[NetLandSetup] Step 4/{StepCount}: Ensuring NetLandPlayer on '{PlayerPrefabPath}'.");
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PlayerPrefabPath);
            if (prefab == null)
            {
                Debug.LogError($"[NetLandSetup] Step 4/5 failed: player prefab '{PlayerPrefabPath}' was not found.");
                return false;
            }

            GameObject root = PrefabUtility.LoadPrefabContents(PlayerPrefabPath);
            if (root == null)
            {
                Debug.LogError($"[NetLandSetup] Step 4/5 failed: could not load '{PlayerPrefabPath}' for editing.");
                return false;
            }

            try
            {
                if (root.GetComponent<NetworkObject>() == null)
                {
                    Debug.LogError("[NetLandSetup] Step 4/5 failed: the player prefab has no NetworkObject.");
                    return false;
                }

                NetLandPlayer landPlayer = root.GetComponent<NetLandPlayer>();
                if (landPlayer != null)
                {
                    Debug.Log("[NetLandSetup] Step 4/5: NetLandPlayer is already present on the player prefab.");
                    return true;
                }

                landPlayer = root.AddComponent<NetLandPlayer>();
                if (landPlayer == null)
                {
                    Debug.LogError("[NetLandSetup] Step 4/5 failed: could not add NetLandPlayer to the player prefab.");
                    return false;
                }

                GameObject savedPrefab = PrefabUtility.SaveAsPrefabAsset(root, PlayerPrefabPath);
                if (savedPrefab == null)
                {
                    Debug.LogError($"[NetLandSetup] Step 4/5 failed: could not save '{PlayerPrefabPath}'.");
                    return false;
                }

                Debug.Log("[NetLandSetup] Step 4/5: Added NetLandPlayer and saved the player prefab.");
                return true;
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }
        }

        private static bool EnsureNetworkConfiguration(Scene scene)
        {
            Debug.Log($"[NetLandSetup] Step 5/{StepCount}: Ensuring NetworkManager and prefab references.");
            GameObject playerPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(PlayerPrefabPath);
            if (playerPrefab == null)
            {
                Debug.LogError($"[NetLandSetup] Step 5/5 failed: player prefab '{PlayerPrefabPath}' was not found.");
                return false;
            }

            NetworkPrefabsList prefabsList =
                AssetDatabase.LoadAssetAtPath<NetworkPrefabsList>(DefaultNetworkPrefabsPath);
            if (prefabsList == null)
            {
                Debug.LogError(
                    $"[NetLandSetup] Step 5/5 failed: NetworkPrefabsList was not found at '{DefaultNetworkPrefabsPath}'.");
                return false;
            }

            if (prefabsList.Contains(playerPrefab))
            {
                Debug.Log("[NetLandSetup] Step 5/5: Player prefab is already registered in DefaultNetworkPrefabs.");
            }
            else
            {
                prefabsList.Add(new NetworkPrefab
                {
                    Override = NetworkPrefabOverride.None,
                    Prefab = playerPrefab
                });
                EditorUtility.SetDirty(prefabsList);
                Debug.Log("[NetLandSetup] Step 5/5: Registered the player prefab in DefaultNetworkPrefabs.");
            }

            NetworkManager networkManager = FindInScene<NetworkManager>(scene);
            if (networkManager == null)
            {
                Debug.LogError("[NetLandSetup] Step 5/5 failed: NetWorld has no NetworkManager.");
                return false;
            }

            SerializedObject serializedManager = new SerializedObject(networkManager);
            SerializedProperty playerPrefabProperty =
                serializedManager.FindProperty("NetworkConfig.PlayerPrefab");
            SerializedProperty prefabsListsProperty =
                serializedManager.FindProperty("NetworkConfig.Prefabs.NetworkPrefabsLists");
            if (playerPrefabProperty == null || prefabsListsProperty == null)
            {
                Debug.LogError(
                    "[NetLandSetup] Step 5/5 failed: NetworkManager does not expose the expected NetworkConfig fields.");
                return false;
            }

            bool managerChanged = false;
            if (playerPrefabProperty.objectReferenceValue != playerPrefab)
            {
                playerPrefabProperty.objectReferenceValue = playerPrefab;
                managerChanged = true;
                Debug.Log("[NetLandSetup] Step 5/5: Assigned the player prefab to NetworkManager.");
            }

            bool listFound = false;
            for (int i = 0; i < prefabsListsProperty.arraySize; i++)
            {
                if (prefabsListsProperty.GetArrayElementAtIndex(i).objectReferenceValue == prefabsList)
                {
                    listFound = true;
                    break;
                }
            }

            if (!listFound)
            {
                int index = prefabsListsProperty.arraySize;
                prefabsListsProperty.InsertArrayElementAtIndex(index);
                prefabsListsProperty.GetArrayElementAtIndex(index).objectReferenceValue = prefabsList;
                managerChanged = true;
                Debug.Log("[NetLandSetup] Step 5/5: Added DefaultNetworkPrefabs to NetworkManager.");
            }

            if (managerChanged)
            {
                serializedManager.ApplyModifiedPropertiesWithoutUndo();
                EditorUtility.SetDirty(prefabsList);
            }

            Debug.Log("[NetLandSetup] Step 5/5: NetworkManager player and prefab-list references are ready.");
            return true;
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
