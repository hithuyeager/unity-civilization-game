#if UNITY_EDITOR
using System;
using System.IO;
using Unity.Netcode;
using Unity.Netcode.Components;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Civilization.Net.Editor
{
    /// <summary>
    /// Creates the NetVampire prefab, registers it and assigns it on every NetCombatSpawner.
    /// Safe to run repeatedly.
    /// </summary>
    public static class SetupNetVampiresMenu
    {
        private const string PrefabFolder = "Assets/_Project/Scripts/Net/Prefabs";
        private const string PrefabPath = PrefabFolder + "/NetVampire.prefab";
        private const string DefaultNetworkPrefabsPath = "Assets/DefaultNetworkPrefabs.asset";
        private const string NetWorldScenePath = "Assets/Scenes/NetWorld.unity";
        private const string PrefabFieldName = "netVampirePrefab";
        private const string VisualName = "Visual";

        [MenuItem("Tools/Setup Net Vampires")]
        public static void Setup()
        {
            EnsureFolder(PrefabFolder);
            GameObject prefab = EnsureNetVampirePrefab();
            if (prefab == null)
            {
                Debug.LogError("Setup Net Vampires failed: could not create or load the NetVampire prefab.");
                return;
            }

            if (!EnsureNetworkPrefabRegistered(prefab))
            {
                return;
            }

            AssignToPrefabAssets(prefab);
            AssignToOpenScenes(prefab);
            AssignToNetWorldIfClosed(prefab);

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log($"Setup Net Vampires complete: {prefab.name} registered and assigned.", prefab);
        }

        private static GameObject EnsureNetVampirePrefab()
        {
            GameObject existing = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
            if (existing == null)
            {
                GameObject temp = new GameObject("NetVampire");
                ConfigurePrefabRoot(temp);
                GameObject created = PrefabUtility.SaveAsPrefabAsset(temp, PrefabPath);
                UnityEngine.Object.DestroyImmediate(temp);
                return created;
            }

            using (PrefabUtility.EditPrefabContentsScope scope =
                   new PrefabUtility.EditPrefabContentsScope(PrefabPath))
            {
                ConfigurePrefabRoot(scope.prefabContentsRoot);
            }

            return AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
        }

        private static void ConfigurePrefabRoot(GameObject root)
        {
            if (root == null)
            {
                return;
            }

            root.name = "NetVampire";
            root.transform.localPosition = Vector3.zero;
            root.transform.localRotation = Quaternion.identity;
            root.transform.localScale = Vector3.one;

            if (root.GetComponent<NetworkObject>() == null)
            {
                root.AddComponent<NetworkObject>();
            }

            if (root.GetComponent<NetworkTransform>() == null)
            {
                root.AddComponent<NetworkTransform>();
            }

            if (root.GetComponent<NetVampireRaider>() == null)
            {
                root.AddComponent<NetVampireRaider>();
            }

            EnsureVisualChild(root.transform);
        }

        private static void EnsureVisualChild(Transform parent)
        {
            Transform child = parent.Find(VisualName);
            if (child == null ||
                child.GetComponent<MeshFilter>() == null ||
                child.GetComponent<MeshRenderer>() == null)
            {
                if (child != null)
                {
                    UnityEngine.Object.DestroyImmediate(child.gameObject);
                }

                GameObject childObject = GameObject.CreatePrimitive(PrimitiveType.Capsule);
                childObject.name = VisualName;
                childObject.transform.SetParent(parent, false);
                child = childObject.transform;
            }

            child.localPosition = Vector3.zero;
            child.localRotation = Quaternion.identity;
            child.localScale = NetVampireRaider.VampireScale;
        }

        private static bool EnsureNetworkPrefabRegistered(GameObject prefab)
        {
            NetworkPrefabsList prefabsList =
                AssetDatabase.LoadAssetAtPath<NetworkPrefabsList>(DefaultNetworkPrefabsPath);
            if (prefabsList == null)
            {
                Debug.LogError(
                    $"Setup Net Vampires failed: NetworkPrefabsList was not found at '{DefaultNetworkPrefabsPath}'.");
                return false;
            }

            if (prefabsList.Contains(prefab))
            {
                return true;
            }

            prefabsList.Add(new NetworkPrefab
            {
                Override = NetworkPrefabOverride.None,
                Prefab = prefab
            });
            EditorUtility.SetDirty(prefabsList);
            AssetDatabase.SaveAssets();
            return true;
        }

        private static void AssignToPrefabAssets(GameObject prefab)
        {
            string[] guids = AssetDatabase.FindAssets("t:Prefab", new[] { "Assets/_Project" });
            for (int i = 0; i < guids.Length; i++)
            {
                string path = AssetDatabase.GUIDToAssetPath(guids[i]);
                GameObject asset = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                if (asset == null || asset.GetComponentInChildren<NetCombatSpawner>(true) == null)
                {
                    continue;
                }

                using (PrefabUtility.EditPrefabContentsScope scope =
                       new PrefabUtility.EditPrefabContentsScope(path))
                {
                    NetCombatSpawner[] spawners =
                        scope.prefabContentsRoot.GetComponentsInChildren<NetCombatSpawner>(true);
                    bool changed = false;
                    for (int j = 0; j < spawners.Length; j++)
                    {
                        changed |= AssignSpawner(spawners[j], prefab);
                    }

                    if (changed)
                    {
                        EditorUtility.SetDirty(scope.prefabContentsRoot);
                    }
                }
            }
        }

        private static void AssignToOpenScenes(GameObject prefab)
        {
            int sceneCount = SceneManager.sceneCount;
            for (int i = 0; i < sceneCount; i++)
            {
                Scene scene = SceneManager.GetSceneAt(i);
                if (!scene.IsValid() || !scene.isLoaded)
                {
                    continue;
                }

                bool changed = AssignInScene(scene, prefab);
                if (!changed)
                {
                    continue;
                }

                EditorSceneManager.MarkSceneDirty(scene);
                if (string.Equals(scene.path, NetWorldScenePath, StringComparison.OrdinalIgnoreCase))
                {
                    EditorSceneManager.SaveScene(scene, NetWorldScenePath);
                }
            }
        }

        private static void AssignToNetWorldIfClosed(GameObject prefab)
        {
            Scene loaded = SceneManager.GetSceneByPath(NetWorldScenePath);
            if (loaded.IsValid() && loaded.isLoaded)
            {
                return;
            }

            if (AssetDatabase.LoadAssetAtPath<SceneAsset>(NetWorldScenePath) == null)
            {
                return;
            }

            Scene scene = EditorSceneManager.OpenScene(NetWorldScenePath, OpenSceneMode.Additive);
            if (!scene.IsValid() || !scene.isLoaded)
            {
                return;
            }

            bool changed = AssignInScene(scene, prefab);
            if (changed)
            {
                EditorSceneManager.MarkSceneDirty(scene);
                EditorSceneManager.SaveScene(scene, NetWorldScenePath);
            }

            EditorSceneManager.CloseScene(scene, true);
        }

        private static bool AssignInScene(Scene scene, GameObject prefab)
        {
            bool changed = false;
            GameObject[] roots = scene.GetRootGameObjects();
            for (int i = 0; i < roots.Length; i++)
            {
                NetCombatSpawner[] spawners =
                    roots[i].GetComponentsInChildren<NetCombatSpawner>(true);
                for (int j = 0; j < spawners.Length; j++)
                {
                    changed |= AssignSpawner(spawners[j], prefab);
                }
            }

            return changed;
        }

        private static bool AssignSpawner(NetCombatSpawner spawner, GameObject prefab)
        {
            if (spawner == null)
            {
                return false;
            }

            SerializedObject serialized = new SerializedObject(spawner);
            SerializedProperty prefabProperty = serialized.FindProperty(PrefabFieldName);
            if (prefabProperty == null)
            {
                Debug.LogError(
                    "NetCombatSpawner is missing its serialized netVampirePrefab field.",
                    spawner);
                return false;
            }

            if (prefabProperty.objectReferenceValue == prefab)
            {
                return false;
            }

            prefabProperty.objectReferenceValue = prefab;
            serialized.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(spawner);
            return true;
        }

        private static void EnsureFolder(string folder)
        {
            if (AssetDatabase.IsValidFolder(folder))
            {
                return;
            }

            string parent = Path.GetDirectoryName(folder)?.Replace('\\', '/');
            string name = Path.GetFileName(folder);
            if (string.IsNullOrEmpty(parent) || string.IsNullOrEmpty(name))
            {
                return;
            }

            EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, name);
        }
    }
}
#endif
