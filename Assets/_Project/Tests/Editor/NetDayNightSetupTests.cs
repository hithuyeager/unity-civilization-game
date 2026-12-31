using System.Collections.Generic;
using Civilization.DayNight;
using Civilization.Editor;
using Civilization.Net;
using NUnit.Framework;
using Unity.Netcode;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Civilization.Tests
{
    public sealed class NetDayNightSetupTests
    {
        private const float Tolerance = 0.0001f;

        [Test]
        public void SetupIsIdempotentAndPreservesEditedDurationsAndLighting()
        {
            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
            try
            {
                GameObject clockHost = new GameObject("Day Night Cycle");
                SceneManager.MoveGameObjectToScene(clockHost, scene);

                DayNightManager localManager = clockHost.AddComponent<DayNightManager>();
                SetFloat(localManager, "dayDurationSeconds", 12f);
                SetFloat(localManager, "nightDurationSeconds", 5f);
                SetFloat(localManager, "warningDurationSeconds", 1.5f);

                DayNightLighting localLighting = clockHost.AddComponent<DayNightLighting>();
                SetFloat(localLighting, "nightLightIntensity", 0.42f);

                GameObject sunObject = new GameObject("Sun");
                SceneManager.MoveGameObjectToScene(sunObject, scene);
                Light sun = sunObject.AddComponent<Light>();
                sun.type = LightType.Directional;
                SetObject(localLighting, "directionalLight", sun);

                Assert.IsTrue(NetDayNightSetup.ApplyToScene(scene, out bool firstChanged));
                Assert.IsTrue(firstChanged);
                Assert.IsFalse(localManager.enabled);
                Assert.IsFalse(localLighting.enabled);

                List<NetDayNightManager> managers = FindAllInScene<NetDayNightManager>(scene);
                List<NetDayNightLighting> lightings = FindAllInScene<NetDayNightLighting>(scene);
                Assert.AreEqual(1, managers.Count);
                Assert.AreEqual(1, lightings.Count);
                Assert.IsNotNull(managers[0].GetComponent<NetworkObject>());

                NetDayNightManager netManager = managers[0];
                NetDayNightLighting netLighting = lightings[0];
                Assert.AreEqual(12f, GetFloat(netManager, "dayDurationSeconds"), Tolerance);
                Assert.AreEqual(5f, GetFloat(netManager, "nightDurationSeconds"), Tolerance);
                Assert.AreEqual(1.5f, GetFloat(netManager, "warningDurationSeconds"), Tolerance);
                Assert.AreSame(netManager, GetObject<NetDayNightManager>(netLighting, "dayNightManager"));
                Assert.AreSame(sun, GetObject<Light>(netLighting, "directionalLight"));
                Assert.AreEqual(0.42f, GetFloat(netLighting, "nightLightIntensity"), Tolerance);

                SetFloat(netManager, "dayDurationSeconds", 6f);
                SetFloat(netManager, "nightDurationSeconds", 2.5f);
                SetFloat(netManager, "warningDurationSeconds", 1.25f);
                SetFloat(netLighting, "nightLightIntensity", 0.33f);

                Assert.IsTrue(NetDayNightSetup.ApplyToScene(scene, out bool secondChanged));
                Assert.IsFalse(secondChanged);
                Assert.AreEqual(1, FindAllInScene<NetDayNightManager>(scene).Count);
                Assert.AreEqual(1, FindAllInScene<NetDayNightLighting>(scene).Count);
                Assert.AreSame(netManager, FindAllInScene<NetDayNightManager>(scene)[0]);
                Assert.AreSame(netLighting, FindAllInScene<NetDayNightLighting>(scene)[0]);
                Assert.AreEqual(6f, GetFloat(netManager, "dayDurationSeconds"), Tolerance);
                Assert.AreEqual(2.5f, GetFloat(netManager, "nightDurationSeconds"), Tolerance);
                Assert.AreEqual(1.25f, GetFloat(netManager, "warningDurationSeconds"), Tolerance);
                Assert.AreEqual(0.33f, GetFloat(netLighting, "nightLightIntensity"), Tolerance);
            }
            finally
            {
                if (scene.IsValid() && scene.isLoaded)
                {
                    EditorSceneManager.CloseScene(scene, true);
                }
            }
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

        private static void SetFloat(Object target, string propertyName, float value)
        {
            var serializedObject = new SerializedObject(target);
            SerializedProperty property = serializedObject.FindProperty(propertyName);
            Assert.IsNotNull(property, $"Missing property '{propertyName}' on {target.name}.");
            property.floatValue = value;
            serializedObject.ApplyModifiedPropertiesWithoutUndo();
        }

        private static float GetFloat(Object target, string propertyName)
        {
            var serializedObject = new SerializedObject(target);
            SerializedProperty property = serializedObject.FindProperty(propertyName);
            Assert.IsNotNull(property, $"Missing property '{propertyName}' on {target.name}.");
            return property.floatValue;
        }

        private static void SetObject(Object target, string propertyName, Object value)
        {
            var serializedObject = new SerializedObject(target);
            SerializedProperty property = serializedObject.FindProperty(propertyName);
            Assert.IsNotNull(property, $"Missing property '{propertyName}' on {target.name}.");
            property.objectReferenceValue = value;
            serializedObject.ApplyModifiedPropertiesWithoutUndo();
        }

        private static T GetObject<T>(Object target, string propertyName) where T : Object
        {
            var serializedObject = new SerializedObject(target);
            SerializedProperty property = serializedObject.FindProperty(propertyName);
            Assert.IsNotNull(property, $"Missing property '{propertyName}' on {target.name}.");
            return property.objectReferenceValue as T;
        }
    }
}
