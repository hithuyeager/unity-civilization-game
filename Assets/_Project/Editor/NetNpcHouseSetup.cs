using Civilization.Building;
using Civilization.Net;
using Unity.Netcode;
using UnityEditor;
using UnityEngine;

namespace Civilization.Editor
{
    /// <summary>
    /// Creates the networked NPC House assets and wires the networked player prefab.
    /// </summary>
    public static class NetNpcHouseSetup
    {
        private const string MaterialPath = "Assets/_Project/NetNpcHouseMat.mat";
        private const string NetNpcHousePrefabPath = "Assets/_Project/NetNpcHouse.prefab";
        private const string PlayerPrefabPath = "Assets/_Project/NetWorldPlayer.prefab";
        private const string NpcHouseDefinitionPath = "Assets/_Project/Data/Buildings/NpcHouse.asset";
        private const string DefaultNetworkPrefabsPath = "Assets/DefaultNetworkPrefabs.asset";
        private const string UrpLitShaderName = "Universal Render Pipeline/Lit";
        private const string BaseColorProperty = "_BaseColor";
        private const string LegacyColorProperty = "_Color";
        private const string NetNpcHouseName = "NetNpcHouse";
        private const string CubeName = "Cube";

        private static readonly Color NpcHouseColor = new Color(0.35f, 0.62f, 0.55f, 1f);
        private static readonly Vector3 CubeScale = new Vector3(3f, 2.5f, 3f);

        [MenuItem("Tools/Setup Net Npc House")]
        public static void SetupNetNpcHouse()
        {
            Debug.Log("[NetNpcHouseSetup] Starting Net NPC House setup.");

            Material material = EnsureNetNpcHouseMaterial();
            if (material == null)
            {
                return;
            }

            GameObject netNpcHousePrefab = EnsureNetNpcHousePrefab(material);
            if (netNpcHousePrefab == null)
            {
                return;
            }

            if (!EnsureNetworkPrefabRegistered(netNpcHousePrefab))
            {
                return;
            }

            if (!EnsureBuilderAssignment(netNpcHousePrefab))
            {
                return;
            }

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log("[NetNpcHouseSetup] Net NPC House setup complete.");
        }

        private static Material EnsureNetNpcHouseMaterial()
        {
            Debug.Log($"[NetNpcHouseSetup] Step 1/4: Ensuring {MaterialPath}.");

            if (!AssetDatabase.IsValidFolder("Assets/_Project"))
            {
                Debug.LogError("[NetNpcHouseSetup] Step 1/4 failed: folder 'Assets/_Project' was not found.");
                return null;
            }

            Shader urpLitShader = Shader.Find(UrpLitShaderName);
            if (urpLitShader == null)
            {
                Debug.LogError(
                    $"[NetNpcHouseSetup] Step 1/4 failed: shader '{UrpLitShaderName}' was not found.");
                return null;
            }

            Material material = AssetDatabase.LoadAssetAtPath<Material>(MaterialPath);
            bool created = material == null;
            if (created)
            {
                material = new Material(urpLitShader)
                {
                    name = "NetNpcHouseMat"
                };
            }
            else if (material.shader != urpLitShader)
            {
                material.shader = urpLitShader;
            }

            if (material.HasProperty(BaseColorProperty))
            {
                material.SetColor(BaseColorProperty, NpcHouseColor);
            }

            if (material.HasProperty(LegacyColorProperty))
            {
                material.SetColor(LegacyColorProperty, NpcHouseColor);
            }

            if (created)
            {
                AssetDatabase.CreateAsset(material, MaterialPath);
                Debug.Log($"[NetNpcHouseSetup] Step 1/4: Created {MaterialPath}.");
            }
            else
            {
                EditorUtility.SetDirty(material);
                Debug.Log($"[NetNpcHouseSetup] Step 1/4: Updated existing {MaterialPath}.");
            }

            AssetDatabase.SaveAssets();
            return material;
        }

        private static GameObject EnsureNetNpcHousePrefab(Material material)
        {
            Debug.Log($"[NetNpcHouseSetup] Step 2/4: Ensuring {NetNpcHousePrefabPath}.");

            if (!AssetDatabase.IsValidFolder("Assets/_Project"))
            {
                Debug.LogError("[NetNpcHouseSetup] Step 2/4 failed: folder 'Assets/_Project' was not found.");
                return null;
            }

            bool exists = AssetDatabase.LoadAssetAtPath<GameObject>(NetNpcHousePrefabPath) != null;
            GameObject root = exists
                ? PrefabUtility.LoadPrefabContents(NetNpcHousePrefabPath)
                : new GameObject(NetNpcHouseName);
            if (root == null)
            {
                Debug.LogError(
                    $"[NetNpcHouseSetup] Step 2/4 failed: could not load '{NetNpcHousePrefabPath}' for editing.");
                return null;
            }

            try
            {
                root.name = NetNpcHouseName;
                root.transform.localPosition = Vector3.zero;
                root.transform.localRotation = Quaternion.identity;
                root.transform.localScale = Vector3.one;

                if (root.GetComponent<NetworkObject>() == null)
                {
                    root.AddComponent<NetworkObject>();
                }

                if (root.GetComponent<NetworkObject>() == null)
                {
                    Debug.LogError(
                        "[NetNpcHouseSetup] Step 2/4 failed: could not add NetworkObject to the NetNpcHouse root.");
                    return null;
                }

                Transform cube = root.transform.Find(CubeName);
                if (cube == null ||
                    cube.GetComponent<MeshFilter>() == null ||
                    cube.GetComponent<MeshRenderer>() == null)
                {
                    if (cube != null)
                    {
                        UnityEngine.Object.DestroyImmediate(cube.gameObject);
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
                    Debug.LogError("[NetNpcHouseSetup] Step 2/4 failed: the Cube child has no MeshRenderer.");
                    return null;
                }

                cubeRenderer.sharedMaterial = material;

                GameObject savedPrefab = PrefabUtility.SaveAsPrefabAsset(root, NetNpcHousePrefabPath);
                if (savedPrefab == null)
                {
                    Debug.LogError(
                        $"[NetNpcHouseSetup] Step 2/4 failed: could not save '{NetNpcHousePrefabPath}'.");
                    return null;
                }

                Debug.Log(
                    $"[NetNpcHouseSetup] Step 2/4: {(exists ? "Updated" : "Created")} {NetNpcHousePrefabPath} " +
                    "with NetworkObject and Cube child scaled (3, 2.5, 3).");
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
                    UnityEngine.Object.DestroyImmediate(root);
                }
            }
        }

        private static bool EnsureNetworkPrefabRegistered(GameObject netNpcHousePrefab)
        {
            Debug.Log($"[NetNpcHouseSetup] Step 3/4: Ensuring NetNpcHouse is in {DefaultNetworkPrefabsPath}.");

            NetworkPrefabsList prefabsList = AssetDatabase.LoadAssetAtPath<NetworkPrefabsList>(
                DefaultNetworkPrefabsPath);
            if (prefabsList == null)
            {
                Debug.LogError(
                    $"[NetNpcHouseSetup] Step 3/4 failed: NetworkPrefabsList was not found at '{DefaultNetworkPrefabsPath}'.");
                return false;
            }

            if (prefabsList.Contains(netNpcHousePrefab))
            {
                Debug.Log(
                    $"[NetNpcHouseSetup] Step 3/4: NetNpcHouse is already registered in {DefaultNetworkPrefabsPath}.");
                return true;
            }

            prefabsList.Add(new NetworkPrefab
            {
                Override = NetworkPrefabOverride.None,
                Prefab = netNpcHousePrefab
            });
            EditorUtility.SetDirty(prefabsList);
            AssetDatabase.SaveAssets();
            Debug.Log($"[NetNpcHouseSetup] Step 3/4: Registered NetNpcHouse in {DefaultNetworkPrefabsPath}.");
            return true;
        }

        private static bool EnsureBuilderAssignment(GameObject netNpcHousePrefab)
        {
            Debug.Log($"[NetNpcHouseSetup] Step 4/4: Assigning NetNpcHouse on {PlayerPrefabPath} for NetWorld.");

            BuildingDefinition npcHouseDefinition =
                AssetDatabase.LoadAssetAtPath<BuildingDefinition>(NpcHouseDefinitionPath);
            if (npcHouseDefinition == null)
            {
                Debug.LogError(
                    $"[NetNpcHouseSetup] Step 4/4 failed: NPC House definition was not found at '{NpcHouseDefinitionPath}'.");
                return false;
            }

            GameObject playerPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(PlayerPrefabPath);
            if (playerPrefab == null)
            {
                Debug.LogError(
                    $"[NetNpcHouseSetup] Step 4/4 failed: player prefab was not found at '{PlayerPrefabPath}'.");
                return false;
            }

            GameObject root = PrefabUtility.LoadPrefabContents(PlayerPrefabPath);
            if (root == null)
            {
                Debug.LogError(
                    $"[NetNpcHouseSetup] Step 4/4 failed: could not load '{PlayerPrefabPath}' for editing.");
                return false;
            }

            try
            {
                NetBuilder builder = root.GetComponent<NetBuilder>();
                if (builder == null)
                {
                    Debug.LogError(
                        "[NetNpcHouseSetup] Step 4/4 failed: NetBuilder was not found on the player prefab.");
                    return false;
                }

                SerializedObject serializedBuilder = new SerializedObject(builder);
                SerializedProperty npcHouseDefinitionProperty =
                    serializedBuilder.FindProperty("npcHouseDefinition");
                SerializedProperty netNpcHousePrefabProperty =
                    serializedBuilder.FindProperty("netNpcHousePrefab");
                if (npcHouseDefinitionProperty == null || netNpcHousePrefabProperty == null)
                {
                    Debug.LogError(
                        "[NetNpcHouseSetup] Step 4/4 failed: NetBuilder does not expose the expected serialized fields.");
                    return false;
                }

                if (npcHouseDefinitionProperty.objectReferenceValue == npcHouseDefinition &&
                    netNpcHousePrefabProperty.objectReferenceValue == netNpcHousePrefab)
                {
                    Debug.Log("[NetNpcHouseSetup] Step 4/4: NetBuilder NPC House references are already assigned.");
                    return true;
                }

                npcHouseDefinitionProperty.objectReferenceValue = npcHouseDefinition;
                netNpcHousePrefabProperty.objectReferenceValue = netNpcHousePrefab;
                serializedBuilder.ApplyModifiedPropertiesWithoutUndo();

                GameObject savedPrefab = PrefabUtility.SaveAsPrefabAsset(root, PlayerPrefabPath);
                if (savedPrefab == null)
                {
                    Debug.LogError(
                        $"[NetNpcHouseSetup] Step 4/4 failed: could not save '{PlayerPrefabPath}'.");
                    return false;
                }

                Debug.Log(
                    $"[NetNpcHouseSetup] Step 4/4: Assigned NPC House definition '{NpcHouseDefinitionPath}' and " +
                    $"NetNpcHouse prefab '{NetNpcHousePrefabPath}' to NetBuilder.");
                AssetDatabase.SaveAssets();
                return true;
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }
        }
    }
}
