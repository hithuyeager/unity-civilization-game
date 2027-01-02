#if UNITY_EDITOR
using System.IO;
using Unity.Netcode;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Civilization.Net.Editor
{
    /// <summary>
    /// Creates the NetNpc prefab and wires it into every open-scene NetworkManager.
    /// </summary>
    public static class SetupNetNpcsMenu
    {
        private const string PrefabFolder = "Assets/_Project/Scripts/Net/Prefabs";
        private const string PrefabPath = PrefabFolder + "/NetNpc.prefab";

        [MenuItem("Tools/Setup Net Npcs")]
        public static void Setup()
        {
            EnsureFolder(PrefabFolder);
            GameObject prefab = EnsureNetNpcPrefab();
            if (prefab == null)
            {
                Debug.LogError("Setup Net Npcs failed: could not create or load the NetNpc prefab.", prefab);
                return;
            }

            NetworkManager[] managers = Object.FindObjectsByType<NetworkManager>(
                FindObjectsInactive.Include,
                FindObjectsSortMode.None);

            if (managers.Length == 0)
            {
                Debug.LogWarning(
                    "Setup Net Npcs created the NetNpc prefab, but no NetworkManager was found in the open scenes. " +
                    "Open the network scene and run Tools/Setup Net Npcs again.",
                    prefab);
            }

            for (int i = 0; i < managers.Length; i++)
            {
                ConfigureManager(managers[i], prefab);
            }

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log($"Setup Net Npcs complete on {managers.Length} NetworkManager(s).", prefab);
        }

        private static void ConfigureManager(NetworkManager manager, GameObject prefab)
        {
            if (manager == null)
            {
                return;
            }

            NetNpcSpawner spawner = manager.GetComponent<NetNpcSpawner>();
            if (spawner == null)
            {
                spawner = manager.gameObject.AddComponent<NetNpcSpawner>();
                Undo.RegisterCreatedObjectUndo(spawner, "Add NetNpcSpawner");
            }

            SerializedObject spawnerObject = new SerializedObject(spawner);
            SerializedProperty prefabProperty = spawnerObject.FindProperty("netNpcPrefab");
            if (prefabProperty == null)
            {
                Debug.LogError("NetNpcSpawner is missing its serialized netNpcPrefab field.", spawner);
            }
            else
            {
                prefabProperty.objectReferenceValue = prefab;
                spawnerObject.ApplyModifiedProperties();
                EditorUtility.SetDirty(spawner);
            }

            if (manager.NetworkConfig == null)
            {
                Debug.LogError("NetworkManager has no NetworkConfig; cannot register the NetNpc prefab.", manager);
                return;
            }

            if (!manager.NetworkConfig.Prefabs.Contains(prefab))
            {
                manager.NetworkConfig.Prefabs.Add(new NetworkPrefab { Prefab = prefab });
            }

            EditorUtility.SetDirty(manager);
            if (manager.gameObject.scene.IsValid())
            {
                EditorSceneManager.MarkSceneDirty(manager.gameObject.scene);
            }
        }

        private static GameObject EnsureNetNpcPrefab()
        {
            GameObject existing = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
            if (existing == null)
            {
                GameObject temp = GameObject.CreatePrimitive(PrimitiveType.Capsule);
                temp.name = "NetNpc";
                temp.AddComponent<NetworkObject>();
                temp.AddComponent<NetNpc>();

                GameObject created = PrefabUtility.SaveAsPrefabAsset(temp, PrefabPath);
                Object.DestroyImmediate(temp);
                return created;
            }

            using (PrefabUtility.EditPrefabContentsScope scope =
                   new PrefabUtility.EditPrefabContentsScope(PrefabPath))
            {
                GameObject root = scope.prefabContentsRoot;
                if (root.GetComponent<NetworkObject>() == null)
                {
                    root.AddComponent<NetworkObject>();
                }

                if (root.GetComponent<NetNpc>() == null)
                {
                    root.AddComponent<NetNpc>();
                }
            }

            return AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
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
