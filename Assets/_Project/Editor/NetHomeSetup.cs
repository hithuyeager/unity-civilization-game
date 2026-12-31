using Civilization.Building;
using Civilization.Net;
using Unity.Netcode;
using UnityEditor;
using UnityEngine;

namespace Civilization.Editor
{
    /// <summary>
    /// Creates the networked Home assets and wires the networked player prefab.
    /// </summary>
    public static class NetHomeSetup
    {
        private const string MaterialPath = "Assets/_Project/NetHomeMat.mat";
        private const string NetHomePrefabPath = "Assets/_Project/NetHome.prefab";
        private const string PlayerPrefabPath = "Assets/_Project/NetWorldPlayer.prefab";
        private const string HomeDefinitionPath = "Assets/_Project/Data/Buildings/Home.asset";
        private const string DefaultNetworkPrefabsPath = "Assets/DefaultNetworkPrefabs.asset";
        private const string UrpLitShaderName = "Universal Render Pipeline/Lit";
        private const string BaseColorProperty = "_BaseColor";
        private const string LegacyColorProperty = "_Color";
        private const string HomeColorHex = "#C76B33";
        private const string NetHomeName = "NetHome";
        private const string CubeName = "Cube";

        private static readonly Vector3 CubeScale = new Vector3(4f, 3f, 4f);

        [MenuItem("Tools/Setup Net Home")]
        public static void SetupNetHome()
        {
            Debug.Log("[NetHomeSetup] Starting Net Home setup.");

            Material material = EnsureNetHomeMaterial();
            if (material == null)
            {
                return;
            }

            GameObject netHomePrefab = EnsureNetHomePrefab(material);
            if (netHomePrefab == null)
            {
                return;
            }

            if (!EnsurePlayerBuilder(netHomePrefab))
            {
                return;
            }

            if (!EnsureNetworkPrefabRegistered(netHomePrefab))
            {
                return;
            }

            AssetDatabase.SaveAssets();
            Debug.Log("[NetHomeSetup] Net Home setup complete.");
        }

        private static Material EnsureNetHomeMaterial()
        {
            Debug.Log($"[NetHomeSetup] Step 1/4: Ensuring {MaterialPath}.");

            if (!AssetDatabase.IsValidFolder("Assets/_Project"))
            {
                Debug.LogError("[NetHomeSetup] Step 1/4 failed: folder 'Assets/_Project' was not found.");
                return null;
            }

            Shader urpLitShader = Shader.Find(UrpLitShaderName);
            if (urpLitShader == null)
            {
                Debug.LogError($"[NetHomeSetup] Step 1/4 failed: shader '{UrpLitShaderName}' was not found.");
                return null;
            }

            if (!ColorUtility.TryParseHtmlString(HomeColorHex, out Color homeColor))
            {
                Debug.LogError($"[NetHomeSetup] Step 1/4 failed: color '{HomeColorHex}' could not be parsed.");
                return null;
            }

            Material material = AssetDatabase.LoadAssetAtPath<Material>(MaterialPath);
            bool created = material == null;
            if (created)
            {
                material = new Material(urpLitShader)
                {
                    name = "NetHomeMat"
                };
            }
            else if (material.shader != urpLitShader)
            {
                material.shader = urpLitShader;
            }

            if (material.HasProperty(BaseColorProperty))
            {
                material.SetColor(BaseColorProperty, homeColor);
            }

            if (material.HasProperty(LegacyColorProperty))
            {
                material.SetColor(LegacyColorProperty, homeColor);
            }

            if (created)
            {
                AssetDatabase.CreateAsset(material, MaterialPath);
                Debug.Log($"[NetHomeSetup] Step 1/4: Created {MaterialPath} (URP Lit, {HomeColorHex}).");
            }
            else
            {
                EditorUtility.SetDirty(material);
                Debug.Log($"[NetHomeSetup] Step 1/4: Updated existing {MaterialPath} (URP Lit, {HomeColorHex}).");
            }

            AssetDatabase.SaveAssets();
            return material;
        }

        private static GameObject EnsureNetHomePrefab(Material material)
        {
            Debug.Log($"[NetHomeSetup] Step 2/4: Ensuring {NetHomePrefabPath}.");

            if (!AssetDatabase.IsValidFolder("Assets/_Project"))
            {
                Debug.LogError("[NetHomeSetup] Step 2/4 failed: folder 'Assets/_Project' was not found.");
                return null;
            }

            bool exists = AssetDatabase.LoadAssetAtPath<GameObject>(NetHomePrefabPath) != null;
            GameObject root = exists
                ? PrefabUtility.LoadPrefabContents(NetHomePrefabPath)
                : new GameObject(NetHomeName);
            if (root == null)
            {
                Debug.LogError($"[NetHomeSetup] Step 2/4 failed: could not load '{NetHomePrefabPath}' for editing.");
                return null;
            }

            try
            {
                root.name = NetHomeName;
                root.transform.localPosition = Vector3.zero;
                root.transform.localRotation = Quaternion.identity;
                root.transform.localScale = Vector3.one;

                if (root.GetComponent<NetworkObject>() == null)
                {
                    root.AddComponent<NetworkObject>();
                }

                if (root.GetComponent<NetworkObject>() == null)
                {
                    Debug.LogError("[NetHomeSetup] Step 2/4 failed: could not add NetworkObject to the NetHome root.");
                    return null;
                }

                Transform cube = root.transform.Find(CubeName);
                if (cube == null || cube.GetComponent<MeshFilter>() == null || cube.GetComponent<MeshRenderer>() == null)
                {
                    if (cube != null)
                    {
                        Object.DestroyImmediate(cube.gameObject);
                    }

                    GameObject cubeObject = GameObject.CreatePrimitive(PrimitiveType.Cube);
                    cubeObject.name = CubeName;
                    cubeObject.transform.SetParent(root.transform, false);
                    cube = cubeObject.transform;
                }

                cube.localPosition = Vector3.zero;
                cube.localRotation = Quaternion.identity;
                cube.localScale = CubeScale;

                MeshRenderer cubeRenderer = cube.GetComponent<MeshRenderer>();
                if (cubeRenderer == null)
                {
                    Debug.LogError("[NetHomeSetup] Step 2/4 failed: the Cube child has no MeshRenderer.");
                    return null;
                }

                cubeRenderer.sharedMaterial = material;

                GameObject savedPrefab = PrefabUtility.SaveAsPrefabAsset(root, NetHomePrefabPath);
                if (savedPrefab == null)
                {
                    Debug.LogError($"[NetHomeSetup] Step 2/4 failed: could not save '{NetHomePrefabPath}'.");
                    return null;
                }

                Debug.Log(
                    $"[NetHomeSetup] Step 2/4: {(exists ? "Updated" : "Created")} {NetHomePrefabPath} " +
                    "with NetworkObject and Cube child scaled (4, 3, 4).");
                AssetDatabase.SaveAssets();
                return savedPrefab;
            }
            finally
            {
                if (exists)
                {
                    PrefabUtility.UnloadPrefabContents(root);
                }
                else if (root != null)
                {
                    Object.DestroyImmediate(root);
                }
            }
        }

        private static bool EnsurePlayerBuilder(GameObject netHomePrefab)
        {
            Debug.Log($"[NetHomeSetup] Step 3/4: Ensuring NetBuilder on {PlayerPrefabPath}.");

            BuildingDefinition homeDefinition = AssetDatabase.LoadAssetAtPath<BuildingDefinition>(HomeDefinitionPath);
            if (homeDefinition == null)
            {
                Debug.LogError($"[NetHomeSetup] Step 3/4 failed: Home definition was not found at '{HomeDefinitionPath}'.");
                return false;
            }

            GameObject playerPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(PlayerPrefabPath);
            if (playerPrefab == null)
            {
                Debug.LogError($"[NetHomeSetup] Step 3/4 failed: player prefab was not found at '{PlayerPrefabPath}'.");
                return false;
            }

            GameObject root = PrefabUtility.LoadPrefabContents(PlayerPrefabPath);
            if (root == null)
            {
                Debug.LogError($"[NetHomeSetup] Step 3/4 failed: could not load '{PlayerPrefabPath}' for editing.");
                return false;
            }

            try
            {
                NetBuilder builder = root.GetComponent<NetBuilder>();
                if (builder == null)
                {
                    builder = root.AddComponent<NetBuilder>();
                    if (builder == null)
                    {
                        Debug.LogError("[NetHomeSetup] Step 3/4 failed: could not add NetBuilder to the player prefab.");
                        return false;
                    }

                    Debug.Log("[NetHomeSetup] Step 3/4: Added NetBuilder to the player prefab.");
                }
                else
                {
                    Debug.Log("[NetHomeSetup] Step 3/4: NetBuilder is already present on the player prefab.");
                }

                SerializedObject serializedBuilder = new SerializedObject(builder);
                SerializedProperty homeDefinitionProperty = serializedBuilder.FindProperty("homeDefinition");
                SerializedProperty netHomePrefabProperty = serializedBuilder.FindProperty("netHomePrefab");
                if (homeDefinitionProperty == null || netHomePrefabProperty == null)
                {
                    Debug.LogError("[NetHomeSetup] Step 3/4 failed: NetBuilder does not expose the expected serialized fields.");
                    return false;
                }

                homeDefinitionProperty.objectReferenceValue = homeDefinition;
                netHomePrefabProperty.objectReferenceValue = netHomePrefab;
                serializedBuilder.ApplyModifiedPropertiesWithoutUndo();

                GameObject savedPrefab = PrefabUtility.SaveAsPrefabAsset(root, PlayerPrefabPath);
                if (savedPrefab == null)
                {
                    Debug.LogError($"[NetHomeSetup] Step 3/4 failed: could not save '{PlayerPrefabPath}'.");
                    return false;
                }

                Debug.Log(
                    $"[NetHomeSetup] Step 3/4: Assigned Home definition '{HomeDefinitionPath}' and " +
                    $"NetHome prefab '{NetHomePrefabPath}' to NetBuilder.");
                AssetDatabase.SaveAssets();
                return true;
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }
        }

        private static bool EnsureNetworkPrefabRegistered(GameObject netHomePrefab)
        {
            Debug.Log($"[NetHomeSetup] Step 4/4: Ensuring NetHome is in {DefaultNetworkPrefabsPath}.");

            NetworkPrefabsList prefabsList = AssetDatabase.LoadAssetAtPath<NetworkPrefabsList>(DefaultNetworkPrefabsPath);
            if (prefabsList == null)
            {
                Debug.LogError(
                    $"[NetHomeSetup] Step 4/4 failed: NetworkPrefabsList was not found at '{DefaultNetworkPrefabsPath}'.");
                return false;
            }

            if (prefabsList.Contains(netHomePrefab))
            {
                Debug.Log($"[NetHomeSetup] Step 4/4: NetHome is already registered in {DefaultNetworkPrefabsPath}.");
                return true;
            }

            prefabsList.Add(new NetworkPrefab
            {
                Override = NetworkPrefabOverride.None,
                Prefab = netHomePrefab
            });
            EditorUtility.SetDirty(prefabsList);
            AssetDatabase.SaveAssets();
            Debug.Log($"[NetHomeSetup] Step 4/4: Registered NetHome in {DefaultNetworkPrefabsPath}.");
            return true;
        }
    }
}
