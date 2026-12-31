using System;
using System.Collections.Generic;
using Civilization.DayNight;
using Civilization.Net;
using Unity.Netcode;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Civilization.Editor
{
    /// <summary>
    /// Configures NetWorld to use exactly one server-authoritative day/night clock.
    /// Legacy local day/night components in NetWorld are disabled, never deleted, so the
    /// scene keeps their last authored values. MainScene is never opened or modified.
    /// Re-running this menu preserves edits on the network components.
    /// </summary>
    public static class NetDayNightSetup
    {
        private const string NetWorldScenePath = "Assets/Scenes/NetWorld.unity";
        private const string ClockObjectName = "Day Night Cycle";
        private const string NetClockObjectName = "NetDayNightManager";

        private static readonly string[] LightingCopyFields =
        {
            "directionalLight",
            "transitionSeconds",
            "dayLightColor",
            "dayLightIntensity",
            "warningLightColor",
            "warningLightIntensity",
            "nightLightColor",
            "nightLightIntensity",
            "dayAmbientColor",
            "warningAmbientColor",
            "nightAmbientColor"
        };

        [MenuItem("Tools/Setup Net DayNight")]
        public static void SetupNetDayNight()
        {
            Debug.Log("[NetDayNightSetup] Starting Net DayNight setup.");

            Scene netWorldScene = default;
            bool openedNetWorld = false;

            try
            {
                if (!EnsureNetWorldScene(out netWorldScene, out openedNetWorld))
                {
                    return;
                }

                if (!ApplyToScene(netWorldScene, out bool changed))
                {
                    return;
                }

                if (!changed)
                {
                    Debug.Log(
                        "[NetDayNightSetup] NetWorld is already configured. " +
                        "Existing day/night durations and lighting settings were preserved.");
                    return;
                }

                EditorSceneManager.MarkSceneDirty(netWorldScene);
                if (!EditorSceneManager.SaveScene(netWorldScene, NetWorldScenePath))
                {
                    Debug.LogError($"[NetDayNightSetup] Failed to save scene '{NetWorldScenePath}'.");
                    return;
                }

                AssetDatabase.SaveAssets();
                Debug.Log("[NetDayNightSetup] Net DayNight setup complete. MainScene was not modified.");
            }
            catch (Exception exception)
            {
                Debug.LogError($"[NetDayNightSetup] Setup failed with an exception: {exception}");
            }
            finally
            {
                if (openedNetWorld && netWorldScene.IsValid() && netWorldScene.isLoaded)
                {
                    EditorSceneManager.CloseScene(netWorldScene, true);
                    Debug.Log("[NetDayNightSetup] Closed NetWorld after setup.");
                }
            }
        }

        /// <summary>
        /// Applies the shared day/night setup to an already loaded scene. Re-running this
        /// method keeps existing NetDayNightManager durations and NetDayNightLighting values.
        /// </summary>
        public static bool ApplyToScene(Scene scene, out bool changed)
        {
            changed = false;
            if (!scene.IsValid() || !scene.isLoaded)
            {
                Debug.LogError("[NetDayNightSetup] Cannot apply setup to a scene that is not loaded.");
                return false;
            }

            List<DayNightManager> localManagers = FindAllInScene<DayNightManager>(scene);
            DayNightManager sourceLocalManager = localManagers.Count > 0 ? localManagers[0] : null;
            for (int i = 0; i < localManagers.Count; i++)
            {
                DayNightManager localManager = localManagers[i];
                if (localManager == null)
                {
                    continue;
                }

                if (localManager.enabled)
                {
                    localManager.enabled = false;
                    changed = true;
                    Debug.Log(
                        $"[NetDayNightSetup] Disabled local DayNightManager on '{localManager.name}' " +
                        "so it cannot run in NetWorld.");
                }
            }

            List<DayNightLighting> localLightings = FindAllInScene<DayNightLighting>(scene);
            DayNightLighting sourceLocalLighting = localLightings.Count > 0 ? localLightings[0] : null;
            for (int i = 0; i < localLightings.Count; i++)
            {
                DayNightLighting localLighting = localLightings[i];
                if (localLighting == null)
                {
                    continue;
                }

                if (localLighting.enabled)
                {
                    localLighting.enabled = false;
                    changed = true;
                    Debug.Log(
                        $"[NetDayNightSetup] Disabled local DayNightLighting on '{localLighting.name}' " +
                        "so it cannot apply local lighting in NetWorld.");
                }
            }

            if (!EnsureNetClock(
                    scene,
                    sourceLocalManager,
                    out NetDayNightManager netManager,
                    ref changed))
            {
                return false;
            }

            return EnsureNetLighting(scene, netManager, sourceLocalLighting, ref changed);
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
                Debug.LogError($"[NetDayNightSetup] Scene '{NetWorldScenePath}' was not found.");
                return false;
            }

            scene = EditorSceneManager.OpenScene(NetWorldScenePath, OpenSceneMode.Additive);
            if (!scene.IsValid() || !scene.isLoaded || scene.path != NetWorldScenePath)
            {
                Debug.LogError($"[NetDayNightSetup] Could not open '{NetWorldScenePath}'.");
                return false;
            }

            openedScene = true;
            return true;
        }

        private static bool EnsureNetClock(
            Scene scene,
            DayNightManager sourceLocalManager,
            out NetDayNightManager netManager,
            ref bool changed)
        {
            List<NetDayNightManager> existing = FindAllInScene<NetDayNightManager>(scene);
            if (existing.Count > 0)
            {
                netManager = existing[0];
                for (int i = 1; i < existing.Count; i++)
                {
                    if (existing[i] != null)
                    {
                        Debug.LogWarning(
                            $"[NetDayNightSetup] Removed duplicate NetDayNightManager on '{existing[i].name}' " +
                            "so NetWorld has exactly one clock.");
                        UnityEngine.Object.DestroyImmediate(existing[i]);
                        changed = true;
                    }
                }

                if (netManager.gameObject != null && !netManager.gameObject.activeSelf)
                {
                    netManager.gameObject.SetActive(true);
                    changed = true;
                    Debug.Log("[NetDayNightSetup] Activated the NetDayNightManager object.");
                }

                if (!netManager.enabled)
                {
                    netManager.enabled = true;
                    changed = true;
                    Debug.Log("[NetDayNightSetup] Enabled NetDayNightManager.");
                }

                LogPreservedDurations(netManager);
                return EnsureNetworkObject(netManager, ref changed);
            }

            GameObject host = FindClockHost(scene, sourceLocalManager);
            if (host == null)
            {
                host = new GameObject(NetClockObjectName);
                SceneManager.MoveGameObjectToScene(host, scene);
                Debug.Log($"[NetDayNightSetup] Created '{NetClockObjectName}' in NetWorld.");
            }

            if (!host.activeSelf)
            {
                host.SetActive(true);
            }

            if (host.GetComponent<NetworkObject>() == null)
            {
                host.AddComponent<NetworkObject>();
                changed = true;
            }

            netManager = host.AddComponent<NetDayNightManager>();
            if (netManager == null)
            {
                Debug.LogError("[NetDayNightSetup] Could not add NetDayNightManager to NetWorld.");
                return false;
            }

            changed = true;
            CopyDurations(sourceLocalManager, netManager);
            Debug.Log(
                $"[NetDayNightSetup] Added NetDayNightManager to '{host.name}'. " +
                "Edit its day/night durations in the Inspector for quick testing.");
            return true;
        }

        private static bool EnsureNetworkObject(NetDayNightManager netManager, ref bool changed)
        {
            if (netManager.GetComponent<NetworkObject>() != null)
            {
                return true;
            }

            netManager.gameObject.AddComponent<NetworkObject>();
            changed = true;
            Debug.Log("[NetDayNightSetup] Added missing NetworkObject to NetDayNightManager.");
            return true;
        }

        private static bool EnsureNetLighting(
            Scene scene,
            NetDayNightManager netManager,
            DayNightLighting sourceLocalLighting,
            ref bool changed)
        {
            List<NetDayNightLighting> existing = FindAllInScene<NetDayNightLighting>(scene);
            NetDayNightLighting lighting = existing.Count > 0 ? existing[0] : null;
            for (int i = 1; i < existing.Count; i++)
            {
                if (existing[i] != null)
                {
                    Debug.LogWarning(
                        $"[NetDayNightSetup] Removed duplicate NetDayNightLighting on '{existing[i].name}'.");
                    UnityEngine.Object.DestroyImmediate(existing[i]);
                    changed = true;
                }
            }

            if (lighting == null)
            {
                lighting = netManager.gameObject.AddComponent<NetDayNightLighting>();
                if (lighting == null)
                {
                    Debug.LogError("[NetDayNightSetup] Could not add NetDayNightLighting to NetDayNightManager.");
                    return false;
                }

                CopyLightingSettings(sourceLocalLighting, lighting, netManager);
                changed = true;
                Debug.Log("[NetDayNightSetup] Added NetDayNightLighting for the shared clock.");
                return true;
            }

            SerializedObject serializedLighting = new SerializedObject(lighting);
            SerializedProperty managerProperty = serializedLighting.FindProperty("dayNightManager");
            if (managerProperty == null)
            {
                Debug.LogError("[NetDayNightSetup] NetDayNightLighting does not expose 'dayNightManager'.");
                return false;
            }

            bool lightingChanged = false;
            if (managerProperty.objectReferenceValue != netManager)
            {
                managerProperty.objectReferenceValue = netManager;
                lightingChanged = true;
            }

            if (lightingChanged)
            {
                serializedLighting.ApplyModifiedPropertiesWithoutUndo();
                changed = true;
                Debug.Log("[NetDayNightSetup] Wired NetDayNightLighting to the shared clock.");
            }

            if (lighting.gameObject != null && !lighting.gameObject.activeSelf)
            {
                lighting.gameObject.SetActive(true);
                changed = true;
                Debug.Log("[NetDayNightSetup] Activated the NetDayNightLighting object.");
            }

            if (!lighting.enabled)
            {
                lighting.enabled = true;
                changed = true;
                Debug.Log("[NetDayNightSetup] Enabled NetDayNightLighting.");
            }

            return true;
        }

        private static GameObject FindClockHost(Scene scene, DayNightManager sourceLocalManager)
        {
            if (sourceLocalManager != null && sourceLocalManager.transform.parent == null)
            {
                return sourceLocalManager.gameObject;
            }

            return FindRoot(scene, ClockObjectName) ?? FindRoot(scene, NetClockObjectName);
        }

        private static void CopyDurations(DayNightManager source, NetDayNightManager target)
        {
            if (source == null)
            {
                return;
            }

            SerializedObject sourceObject = new SerializedObject(source);
            SerializedObject targetObject = new SerializedObject(target);
            bool copied = CopyProperty(sourceObject, targetObject, "dayDurationSeconds");
            copied |= CopyProperty(sourceObject, targetObject, "nightDurationSeconds");
            copied |= CopyProperty(sourceObject, targetObject, "warningDurationSeconds");
            if (copied)
            {
                targetObject.ApplyModifiedPropertiesWithoutUndo();
                Debug.Log("[NetDayNightSetup] Copied the old NetWorld durations as the initial clock values.");
            }
        }

        private static void CopyLightingSettings(
            DayNightLighting source,
            NetDayNightLighting target,
            NetDayNightManager netManager)
        {
            SerializedObject targetObject = new SerializedObject(target);
            if (source != null)
            {
                SerializedObject sourceObject = new SerializedObject(source);
                for (int i = 0; i < LightingCopyFields.Length; i++)
                {
                    CopyProperty(sourceObject, targetObject, LightingCopyFields[i]);
                }
            }

            SerializedProperty managerProperty = targetObject.FindProperty("dayNightManager");
            if (managerProperty != null)
            {
                managerProperty.objectReferenceValue = netManager;
            }

            targetObject.ApplyModifiedPropertiesWithoutUndo();
        }

        private static bool CopyProperty(
            SerializedObject source,
            SerializedObject target,
            string propertyName)
        {
            SerializedProperty sourceProperty = source.FindProperty(propertyName);
            SerializedProperty targetProperty = target.FindProperty(propertyName);
            if (sourceProperty == null || targetProperty == null)
            {
                return false;
            }

            if (sourceProperty.propertyType != targetProperty.propertyType)
            {
                return false;
            }

            switch (sourceProperty.propertyType)
            {
                case SerializedPropertyType.Float:
                    targetProperty.floatValue = sourceProperty.floatValue;
                    return true;
                case SerializedPropertyType.Color:
                    targetProperty.colorValue = sourceProperty.colorValue;
                    return true;
                case SerializedPropertyType.ObjectReference:
                    targetProperty.objectReferenceValue = sourceProperty.objectReferenceValue;
                    return true;
                default:
                    return false;
            }
        }

        private static void LogPreservedDurations(NetDayNightManager netManager)
        {
            SerializedObject serializedManager = new SerializedObject(netManager);
            SerializedProperty day = serializedManager.FindProperty("dayDurationSeconds");
            SerializedProperty night = serializedManager.FindProperty("nightDurationSeconds");
            SerializedProperty warning = serializedManager.FindProperty("warningDurationSeconds");
            if (day == null || night == null || warning == null)
            {
                return;
            }

            Debug.Log(
                "[NetDayNightSetup] Preserved editable durations " +
                $"(day={day.floatValue:0.##}s, night={night.floatValue:0.##}s, " +
                $"warning={warning.floatValue:0.##}s); setup never overwrites them.");
        }

        private static List<T> FindAllInScene<T>(Scene scene) where T : Component
        {
            var results = new List<T>();
            foreach (GameObject root in scene.GetRootGameObjects())
            {
                results.AddRange(root.GetComponentsInChildren<T>(true));
            }

            return results;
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
