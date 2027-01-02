#if UNITY_EDITOR
using System.IO;
using Unity.Netcode;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Civilization.Net.Editor
{
    /// <summary>
    /// Creates the NetStable prefab, registers it, and assigns it on every NetBuilder at runtime.
    /// </summary>
    public static class SetupNetStableMenu
    {
        private const string PrefabFolder = "Assets/_Project/Scripts/Net/Prefabs";
        private const string PrefabPath = PrefabFolder + "/NetStable.prefab";
        private const string MaterialPath = PrefabFolder + "/NetStableBarn.mat";
        private const string BarnName = "Stable Barn";
        private const string PrefabFieldName = "netStablePrefab";
        private static readonly Vector3 StableVisualSize = new Vector3(4f, 2.5f, 3f);
        private static readonly Color StableColor = new Color(0.55f, 0.34f, 0.18f);

        [MenuItem("Tools/Setup Net Stable")]
        public static void Setup()
        {
            EnsureFolder(PrefabFolder);
            GameObject prefab = EnsureNetStablePrefab();
            if (prefab == null)
            {
                Debug.LogError("Setup Net Stable failed: could not create or load the NetStable prefab.");
                return;
            }

            AssignToPrefabAssets(prefab);
            AssignToOpenScenes(prefab);

            NetworkManager[] managers = Object.FindObjectsByType<NetworkManager>(
                FindObjectsInactive.Include,
                FindObjectsSortMode.None);
            if (managers.Length == 0)
            {
                Debug.LogWarning(
                    "Setup Net Stable created the NetStable prefab, but no NetworkManager was found in the open scenes. " +
                    "Open the network scene and run Tools/Setup Net Stable again.",
                    prefab);
            }

            for (int i = 0; i < managers.Length; i++)
            {
                ConfigureManager(managers[i], prefab);
            }

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log($"Setup Net Stable complete on {managers.Length} NetworkManager(s).", prefab);
        }

        private static GameObject EnsureNetStablePrefab()
        {
            Material barnMaterial = EnsureBarnMaterial();
            GameObject existing = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
            if (existing == null)
            {
                GameObject temp = new GameObject("NetStable");
                temp.AddComponent<NetworkObject>();
                GameObject barn = GameObject.CreatePrimitive(PrimitiveType.Cube);
                barn.name = BarnName;
                barn.transform.SetParent(temp.transform, false);
                barn.transform.localPosition = Vector3.zero;
                barn.transform.localScale = StableVisualSize;
                ApplyMaterial(barn, barnMaterial);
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

                Transform barnTransform = root.transform.Find(BarnName);
                GameObject barn;
                if (barnTransform == null)
                {
                    barn = GameObject.CreatePrimitive(PrimitiveType.Cube);
                    barn.name = BarnName;
                    barn.transform.SetParent(root.transform, false);
                }
                else
                {
                    barn = barnTransform.gameObject;
                }

                barn.transform.localPosition = Vector3.zero;
                barn.transform.localScale = StableVisualSize;
                ApplyMaterial(barn, barnMaterial);
            }

            return AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
        }

        private static Material EnsureBarnMaterial()
        {
            Material material = AssetDatabase.LoadAssetAtPath<Material>(MaterialPath);
            if (material != null)
            {
                ApplyMaterialColor(material);
                EditorUtility.SetDirty(material);
                return material;
            }

            Shader shader = Shader.Find("Universal Render Pipeline/Lit");
            if (shader == null)
            {
                shader = Shader.Find("Standard");
            }

            if (shader == null)
            {
                return null;
            }

            material = new Material(shader);
            ApplyMaterialColor(material);
            AssetDatabase.CreateAsset(material, MaterialPath);
            return material;
        }

        private static void ApplyMaterialColor(Material material)
        {
            if (material == null)
            {
                return;
            }

            material.color = StableColor;
            if (material.HasProperty("_BaseColor"))
            {
                material.SetColor("_BaseColor", StableColor);
            }

            if (material.HasProperty("_Color"))
            {
                material.SetColor("_Color", StableColor);
            }
        }

        private static void ApplyMaterial(GameObject barn, Material material)
        {
            if (barn == null || material == null)
            {
                return;
            }

            Renderer renderer = barn.GetComponent<Renderer>();
            if (renderer != null)
            {
                renderer.sharedMaterial = material;
            }
        }

        private static void AssignToPrefabAssets(GameObject prefab)
        {
            string[] guids = AssetDatabase.FindAssets("t:Prefab", new[] { "Assets/_Project" });
            for (int i = 0; i < guids.Length; i++)
            {
                string path = AssetDatabase.GUIDToAssetPath(guids[i]);
                GameObject asset = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                if (asset == null || asset.GetComponentInChildren<NetBuilder>(true) == null)
                {
                    continue;
                }

                bool changed = false;
                using (PrefabUtility.EditPrefabContentsScope scope =
                       new PrefabUtility.EditPrefabContentsScope(path))
                {
                    NetBuilder[] builders =
                        scope.prefabContentsRoot.GetComponentsInChildren<NetBuilder>(true);
                    for (int j = 0; j < builders.Length; j++)
                    {
                        changed |= AssignField(builders[j], prefab);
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
            NetBuilder[] builders = Object.FindObjectsByType<NetBuilder>(
                FindObjectsInactive.Include,
                FindObjectsSortMode.None);
            for (int i = 0; i < builders.Length; i++)
            {
                NetBuilder builder = builders[i];
                if (builder == null || !AssignField(builder, prefab))
                {
                    continue;
                }

                EditorUtility.SetDirty(builder);
                if (builder.gameObject.scene.IsValid())
                {
                    EditorSceneManager.MarkSceneDirty(builder.gameObject.scene);
                }
            }
        }

        private static bool AssignField(NetBuilder builder, GameObject prefab)
        {
            if (builder == null)
            {
                return false;
            }

            SerializedObject serialized = new SerializedObject(builder);
            SerializedProperty property = serialized.FindProperty(PrefabFieldName);
            if (property == null)
            {
                Debug.LogError("NetBuilder is missing its serialized netStablePrefab field.", builder);
                return false;
            }

            if (property.objectReferenceValue == prefab)
            {
                return false;
            }

            property.objectReferenceValue = prefab;
            serialized.ApplyModifiedProperties();
            return true;
        }

        private static void ConfigureManager(NetworkManager manager, GameObject prefab)
        {
            if (manager == null)
            {
                return;
            }

            if (manager.NetworkConfig == null)
            {
                Debug.LogError("NetworkManager has no NetworkConfig; cannot register the NetStable prefab.", manager);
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
