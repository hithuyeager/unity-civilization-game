#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using Civilization.Monsters;
using Unity.Netcode;
using Unity.Netcode.Components;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Civilization.Net.Editor
{
    /// <summary>
    /// Creates the NetBoss prefab, registers it and assigns it on every NetCombatSpawner.
    /// Safe to run repeatedly.
    /// </summary>
    public static class SetupNetBossesMenu
    {
        private const string PrefabFolder = "Assets/_Project/Scripts/Net/Prefabs";
        private const string PrefabPath = PrefabFolder + "/NetBoss.prefab";
        private const string DefaultNetworkPrefabsPath = "Assets/DefaultNetworkPrefabs.asset";
        private const string NetWorldScenePath = "Assets/Scenes/NetWorld.unity";
        private const string PrefabFieldName = "netBossPrefab";
        private const string DefinitionsFieldName = "bossDefinitions";
        private const string VisualCubeName = "VisualCube";
        private const string VisualSphereName = "VisualSphere";
        private const string DragonMaterialPath = "Assets/_Project/Data/Bosses/Dragon.mat";
        private const float BossVisualScale = 5f;

        [MenuItem("Tools/Setup Net Bosses")]
        public static void Setup()
        {
            EnsureFolder(PrefabFolder);
            GameObject prefab = EnsureNetBossPrefab();
            if (prefab == null)
            {
                Debug.LogError("Setup Net Bosses failed: could not create or load the NetBoss prefab.");
                return;
            }

            if (!EnsureNetworkPrefabRegistered(prefab))
            {
                return;
            }

            BossDefinition[] definitions = LoadAssignableBossDefinitions();
            AssignToPrefabAssets(prefab, definitions);
            AssignToOpenScenes(prefab, definitions);
            AssignToNetWorldIfClosed(prefab, definitions);

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log(
                $"Setup Net Bosses complete: {prefab.name} registered and assigned with " +
                $"{definitions.Length} boss definition(s).",
                prefab);
        }

        private static GameObject EnsureNetBossPrefab()
        {
            GameObject existing = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
            if (existing == null)
            {
                GameObject temp = new GameObject("NetBoss");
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

            root.name = "NetBoss";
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

            if (root.GetComponent<NetWildMonster>() == null)
            {
                root.AddComponent<NetWildMonster>();
            }

            Transform cubeChild = EnsureVisualChild(root.transform, VisualCubeName, PrimitiveType.Cube);
            EnsureVisualChild(root.transform, VisualSphereName, PrimitiveType.Sphere);

            Material dragonMaterial = AssetDatabase.LoadAssetAtPath<Material>(DragonMaterialPath);
            MeshRenderer cubeRenderer = cubeChild != null ? cubeChild.GetComponent<MeshRenderer>() : null;
            if (cubeRenderer != null && dragonMaterial != null && cubeRenderer.sharedMaterial != dragonMaterial)
            {
                cubeRenderer.sharedMaterial = dragonMaterial;
            }
        }

        private static Transform EnsureVisualChild(Transform parent, string childName, PrimitiveType primitiveType)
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
            child.localScale = primitiveType == PrimitiveType.Cube
                ? Vector3.one * BossVisualScale
                : Vector3.one;
            return child;
        }

        private static bool EnsureNetworkPrefabRegistered(GameObject prefab)
        {
            NetworkPrefabsList prefabsList =
                AssetDatabase.LoadAssetAtPath<NetworkPrefabsList>(DefaultNetworkPrefabsPath);
            if (prefabsList == null)
            {
                Debug.LogError(
                    $"Setup Net Bosses failed: NetworkPrefabsList was not found at '{DefaultNetworkPrefabsPath}'.");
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

        private static BossDefinition[] LoadAssignableBossDefinitions()
        {
            var definitions = new List<BossDefinition>();
            string[] guids = AssetDatabase.FindAssets("t:BossDefinition", new[] { "Assets/_Project" });
            for (int i = 0; i < guids.Length; i++)
            {
                string path = AssetDatabase.GUIDToAssetPath(guids[i]);
                BossDefinition definition = AssetDatabase.LoadAssetAtPath<BossDefinition>(path);
                if (definition == null)
                {
                    continue;
                }

                string bossId = definition.Id?.Trim();
                if (string.IsNullOrWhiteSpace(bossId) ||
                    definitions.Contains(definition))
                {
                    continue;
                }

                definitions.Add(definition);
            }

            return definitions.ToArray();
        }

        private static void AssignToPrefabAssets(GameObject prefab, BossDefinition[] definitions)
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
                        changed |= AssignSpawner(spawners[j], prefab, definitions);
                    }

                    if (changed)
                    {
                        EditorUtility.SetDirty(scope.prefabContentsRoot);
                    }
                }
            }
        }

        private static void AssignToOpenScenes(GameObject prefab, BossDefinition[] definitions)
        {
            int sceneCount = SceneManager.sceneCount;
            for (int i = 0; i < sceneCount; i++)
            {
                Scene scene = SceneManager.GetSceneAt(i);
                if (!scene.IsValid() || !scene.isLoaded)
                {
                    continue;
                }

                bool changed = AssignInScene(scene, prefab, definitions);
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

        private static void AssignToNetWorldIfClosed(GameObject prefab, BossDefinition[] definitions)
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

            bool changed = AssignInScene(scene, prefab, definitions);
            if (changed)
            {
                EditorSceneManager.MarkSceneDirty(scene);
                EditorSceneManager.SaveScene(scene, NetWorldScenePath);
            }

            EditorSceneManager.CloseScene(scene, true);
        }

        private static bool AssignInScene(Scene scene, GameObject prefab, BossDefinition[] definitions)
        {
            bool changed = false;
            GameObject[] roots = scene.GetRootGameObjects();
            for (int i = 0; i < roots.Length; i++)
            {
                NetCombatSpawner[] spawners =
                    roots[i].GetComponentsInChildren<NetCombatSpawner>(true);
                for (int j = 0; j < spawners.Length; j++)
                {
                    changed |= AssignSpawner(spawners[j], prefab, definitions);
                }
            }

            return changed;
        }

        private static bool AssignSpawner(
            NetCombatSpawner spawner,
            GameObject prefab,
            BossDefinition[] definitions)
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
                    "NetCombatSpawner is missing its serialized netBossPrefab field.",
                    spawner);
                return false;
            }

            bool modified = false;
            if (prefabProperty.objectReferenceValue != prefab)
            {
                prefabProperty.objectReferenceValue = prefab;
                modified = true;
            }

            SerializedProperty definitionsProperty = serialized.FindProperty(DefinitionsFieldName);
            if (definitionsProperty == null)
            {
                Debug.LogError(
                    "NetCombatSpawner is missing its serialized bossDefinitions field.",
                    spawner);
                return false;
            }

            for (int i = 0; i < definitions.Length; i++)
            {
                BossDefinition definition = definitions[i];
                bool present = false;
                for (int j = 0; j < definitionsProperty.arraySize; j++)
                {
                    if (definitionsProperty.GetArrayElementAtIndex(j).objectReferenceValue == definition)
                    {
                        present = true;
                        break;
                    }
                }

                if (present)
                {
                    continue;
                }

                int index = definitionsProperty.arraySize;
                definitionsProperty.InsertArrayElementAtIndex(index);
                definitionsProperty.GetArrayElementAtIndex(index).objectReferenceValue = definition;
                modified = true;
            }

            if (!modified)
            {
                return false;
            }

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
