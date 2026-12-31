using System;
using Civilization.Monsters;
using Civilization.Net;
using Unity.Netcode;
using Unity.Netcode.Components;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Civilization.Editor
{
    /// <summary>
    /// Wires multiplayer combat: player HP/attack, the networked wild monster prefab,
    /// network prefab registration, and the server-run monster spawner in NetWorld.
    /// MainScene is never opened or modified.
    /// </summary>
    public static class NetCombatSetup
    {
        private const string NetWorldScenePath = "Assets/Scenes/NetWorld.unity";
        private const string PlayerPrefabPath = "Assets/_Project/NetWorldPlayer.prefab";
        private const string NetWildMonsterPrefabPath = "Assets/_Project/NetWildMonster.prefab";
        private const string DefaultNetworkPrefabsPath = "Assets/DefaultNetworkPrefabs.asset";
        private const string BirdDefinitionPath = "Assets/_Project/Data/Monsters/Bird.asset";
        private const string DogDefinitionPath = "Assets/_Project/Data/Monsters/Dog.asset";
        private const string SpawnerObjectName = "NetCombatSpawner";
        private const string VisualCubeName = "VisualCube";
        private const string VisualSphereName = "VisualSphere";

        [MenuItem("Tools/Setup Net Combat")]
        public static void SetupNetCombat()
        {
            Debug.Log("[NetCombatSetup] Starting Net Combat setup.");

            Scene netWorldScene = default;
            bool openedNetWorld = false;
            try
            {
                if (!EnsurePlayerCombat())
                {
                    return;
                }

                MonsterDefinition birdDefinition =
                    AssetDatabase.LoadAssetAtPath<MonsterDefinition>(BirdDefinitionPath);
                MonsterDefinition dogDefinition =
                    AssetDatabase.LoadAssetAtPath<MonsterDefinition>(DogDefinitionPath);
                if (birdDefinition == null || dogDefinition == null)
                {
                    Debug.LogError(
                        "[NetCombatSetup] Monster definitions were not found at " +
                        $"'{BirdDefinitionPath}' and '{DogDefinitionPath}'.");
                    return;
                }

                GameObject monsterPrefab = EnsureWildMonsterPrefab();
                if (monsterPrefab == null)
                {
                    return;
                }

                if (!EnsureNetworkPrefabRegistered(monsterPrefab))
                {
                    return;
                }

                if (!EnsureNetWorldScene(out netWorldScene, out openedNetWorld))
                {
                    return;
                }

                if (!EnsureSpawner(netWorldScene, monsterPrefab, birdDefinition, dogDefinition, out bool changed))
                {
                    return;
                }

                if (changed)
                {
                    EditorSceneManager.MarkSceneDirty(netWorldScene);
                    if (!EditorSceneManager.SaveScene(netWorldScene, NetWorldScenePath))
                    {
                        Debug.LogError($"[NetCombatSetup] Failed to save scene '{NetWorldScenePath}'.");
                        return;
                    }
                }

                AssetDatabase.SaveAssets();
                Debug.Log("[NetCombatSetup] Net Combat setup complete. MainScene was not modified.");
            }
            catch (Exception exception)
            {
                Debug.LogError($"[NetCombatSetup] Setup failed with an exception: {exception}");
            }
            finally
            {
                if (openedNetWorld && netWorldScene.IsValid() && netWorldScene.isLoaded)
                {
                    EditorSceneManager.CloseScene(netWorldScene, true);
                    Debug.Log("[NetCombatSetup] Closed NetWorld after setup.");
                }
            }
        }

        private static bool EnsurePlayerCombat()
        {
            Debug.Log($"[NetCombatSetup] Ensuring NetPlayerCombat on {PlayerPrefabPath}.");

            if (AssetDatabase.LoadAssetAtPath<GameObject>(PlayerPrefabPath) == null)
            {
                Debug.LogError($"[NetCombatSetup] Player prefab was not found at '{PlayerPrefabPath}'.");
                return false;
            }

            GameObject root = PrefabUtility.LoadPrefabContents(PlayerPrefabPath);
            if (root == null)
            {
                Debug.LogError($"[NetCombatSetup] Could not load '{PlayerPrefabPath}' for editing.");
                return false;
            }

            try
            {
                bool changed = false;
                if (root.GetComponent<NetPlayerCombat>() == null)
                {
                    if (root.AddComponent<NetPlayerCombat>() == null)
                    {
                        Debug.LogError("[NetCombatSetup] Could not add NetPlayerCombat to the player prefab.");
                        return false;
                    }

                    changed = true;
                    Debug.Log("[NetCombatSetup] Added NetPlayerCombat to the player prefab.");
                }

                if (changed && PrefabUtility.SaveAsPrefabAsset(root, PlayerPrefabPath) == null)
                {
                    Debug.LogError($"[NetCombatSetup] Could not save '{PlayerPrefabPath}'.");
                    return false;
                }

                return true;
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }
        }

        private static GameObject EnsureWildMonsterPrefab()
        {
            Debug.Log($"[NetCombatSetup] Ensuring {NetWildMonsterPrefabPath}.");

            bool exists = AssetDatabase.LoadAssetAtPath<GameObject>(NetWildMonsterPrefabPath) != null;
            GameObject root = exists
                ? PrefabUtility.LoadPrefabContents(NetWildMonsterPrefabPath)
                : new GameObject("NetWildMonster");
            if (root == null)
            {
                Debug.LogError($"[NetCombatSetup] Could not load '{NetWildMonsterPrefabPath}' for editing.");
                return null;
            }

            try
            {
                root.name = "NetWildMonster";
                root.transform.localPosition = Vector3.zero;
                root.transform.localRotation = Quaternion.identity;
                root.transform.localScale = Vector3.one;

                if (root.GetComponent<NetworkObject>() == null)
                {
                    root.AddComponent<NetworkObject>();
                }

                if (root.GetComponent<NetworkObject>() == null)
                {
                    Debug.LogError("[NetCombatSetup] Could not add NetworkObject to the NetWildMonster root.");
                    return null;
                }

                if (root.GetComponent<NetworkTransform>() == null)
                {
                    NetworkTransform networkTransform = root.AddComponent<NetworkTransform>();
                    if (networkTransform == null)
                    {
                        Debug.LogError("[NetCombatSetup] Could not add NetworkTransform to the NetWildMonster root.");
                        return null;
                    }
                }

                if (root.GetComponent<NetWildMonster>() == null &&
                    root.AddComponent<NetWildMonster>() == null)
                {
                    Debug.LogError("[NetCombatSetup] Could not add NetWildMonster to the prefab root.");
                    return null;
                }

                EnsureVisualChild(root.transform, VisualCubeName, PrimitiveType.Cube);
                EnsureVisualChild(root.transform, VisualSphereName, PrimitiveType.Sphere);

                GameObject saved = PrefabUtility.SaveAsPrefabAsset(root, NetWildMonsterPrefabPath);
                if (saved == null)
                {
                    Debug.LogError($"[NetCombatSetup] Could not save '{NetWildMonsterPrefabPath}'.");
                    return null;
                }

                AssetDatabase.SaveAssets();
                Debug.Log(
                    $"[NetCombatSetup] {(exists ? "Updated" : "Created")} {NetWildMonsterPrefabPath} " +
                    "with NetworkObject, NetworkTransform, NetWildMonster and visual children.");
                return saved;
            }
            finally
            {
                if (exists)
                {
                    PrefabUtility.UnloadPrefabContents(root);
                }
                else if (root != null)
                {
                    UnityEngine.Object.DestroyImmediate(root);
                }
            }
        }

        private static void EnsureVisualChild(Transform parent, string childName, PrimitiveType primitiveType)
        {
            Transform child = parent.Find(childName);
            if (child == null ||
                child.GetComponent<MeshFilter>() == null ||
                child.GetComponent<MeshRenderer>() == null)
            {
                if (child != null)
                {
                    UnityEngine.Object.DestroyImmediate(child.gameObject);
                }

                GameObject childObject = GameObject.CreatePrimitive(primitiveType);
                childObject.name = childName;
                childObject.transform.SetParent(parent, false);
                child = childObject.transform;
            }

            child.localPosition = Vector3.zero;
            child.localRotation = Quaternion.identity;
            child.localScale = Vector3.one;
        }

        private static bool EnsureNetworkPrefabRegistered(GameObject monsterPrefab)
        {
            NetworkPrefabsList prefabsList =
                AssetDatabase.LoadAssetAtPath<NetworkPrefabsList>(DefaultNetworkPrefabsPath);
            if (prefabsList == null)
            {
                Debug.LogError(
                    $"[NetCombatSetup] NetworkPrefabsList was not found at '{DefaultNetworkPrefabsPath}'.");
                return false;
            }

            if (prefabsList.Contains(monsterPrefab))
            {
                Debug.Log($"[NetCombatSetup] NetWildMonster is already registered in {DefaultNetworkPrefabsPath}.");
                return true;
            }

            prefabsList.Add(new NetworkPrefab
            {
                Override = NetworkPrefabOverride.None,
                Prefab = monsterPrefab
            });
            EditorUtility.SetDirty(prefabsList);
            AssetDatabase.SaveAssets();
            Debug.Log($"[NetCombatSetup] Registered NetWildMonster in {DefaultNetworkPrefabsPath}.");
            return true;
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
                Debug.LogError($"[NetCombatSetup] Scene '{NetWorldScenePath}' was not found.");
                return false;
            }

            scene = EditorSceneManager.OpenScene(NetWorldScenePath, OpenSceneMode.Additive);
            if (!scene.IsValid() || !scene.isLoaded)
            {
                Debug.LogError($"[NetCombatSetup] Could not open '{NetWorldScenePath}'.");
                return false;
            }

            openedScene = true;
            return true;
        }

        private static bool EnsureSpawner(
            Scene scene,
            GameObject monsterPrefab,
            MonsterDefinition birdDefinition,
            MonsterDefinition dogDefinition,
            out bool changed)
        {
            changed = false;
            NetCombatSpawner spawner = FindInScene<NetCombatSpawner>(scene);
            if (spawner == null)
            {
                NetLandManager landManager = FindInScene<NetLandManager>(scene);
                GameObject host = landManager != null
                    ? landManager.gameObject
                    : FindRoot(scene, SpawnerObjectName);
                if (host == null)
                {
                    host = new GameObject(SpawnerObjectName);
                    SceneManager.MoveGameObjectToScene(host, scene);
                    host.transform.position = Vector3.zero;
                    host.transform.rotation = Quaternion.identity;
                }

                if (host.GetComponent<NetworkObject>() == null)
                {
                    host.AddComponent<NetworkObject>();
                }

                spawner = host.AddComponent<NetCombatSpawner>();
                if (spawner == null)
                {
                    Debug.LogError("[NetCombatSetup] Could not add NetCombatSpawner to NetWorld.");
                    return false;
                }

                changed = true;
                Debug.Log($"[NetCombatSetup] Added NetCombatSpawner to '{host.name}' in NetWorld.");
            }
            else if (spawner.GetComponent<NetworkObject>() == null)
            {
                spawner.gameObject.AddComponent<NetworkObject>();
                changed = true;
                Debug.Log("[NetCombatSetup] Added missing NetworkObject to NetCombatSpawner.");
            }

            SerializedObject serializedSpawner = new SerializedObject(spawner);
            SerializedProperty prefabProperty = serializedSpawner.FindProperty("netWildMonsterPrefab");
            SerializedProperty definitionsProperty = serializedSpawner.FindProperty("monsterDefinitions");
            if (prefabProperty == null || definitionsProperty == null)
            {
                Debug.LogError(
                    "[NetCombatSetup] NetCombatSpawner does not expose the expected serialized fields.");
                return false;
            }

            bool modified = false;
            if (prefabProperty.objectReferenceValue != monsterPrefab)
            {
                prefabProperty.objectReferenceValue = monsterPrefab;
                modified = true;
            }

            if (definitionsProperty.arraySize != 2 ||
                definitionsProperty.GetArrayElementAtIndex(0).objectReferenceValue != birdDefinition ||
                definitionsProperty.GetArrayElementAtIndex(1).objectReferenceValue != dogDefinition)
            {
                definitionsProperty.arraySize = 2;
                definitionsProperty.GetArrayElementAtIndex(0).objectReferenceValue = birdDefinition;
                definitionsProperty.GetArrayElementAtIndex(1).objectReferenceValue = dogDefinition;
                modified = true;
            }

            if (modified)
            {
                serializedSpawner.ApplyModifiedPropertiesWithoutUndo();
                changed = true;
                Debug.Log(
                    "[NetCombatSetup] Assigned NetWildMonster prefab and Bird/Dog definitions to NetCombatSpawner.");
            }

            return true;
        }

        private static T FindInScene<T>(Scene scene) where T : Component
        {
            foreach (GameObject root in scene.GetRootGameObjects())
            {
                T found = root.GetComponentInChildren<T>(true);
                if (found != null)
                {
                    return found;
                }
            }

            return null;
        }

        private static GameObject FindRoot(Scene scene, string name)
        {
            foreach (GameObject root in scene.GetRootGameObjects())
            {
                if (root.name == name)
                {
                    return root;
                }
            }

            return null;
        }
    }
}
