using System;
using System.Collections.Generic;
using Unity.Netcode;
using Unity.Netcode.Transports.UTP;
using UnityEngine;

namespace Civilization.Net
{
    public sealed class NetServerRuntime
    {
        private struct BehaviourState
        {
            public Behaviour Behaviour;
            public bool WasEnabled;
        }

        private readonly List<GameObject> disabledObjects = new List<GameObject>();
        private readonly List<BehaviourState> disabledBehaviours = new List<BehaviourState>();
        private int previousTargetFrameRate;
        private int previousVSyncCount;
        private bool frameRateApplied;

        public bool TryStart(
            NetworkManager net,
            ServerCommandLineOptions options,
            Action resetSession,
            out ushort port,
            out string error)
        {
            port = options.Port;
            error = string.Empty;

            if (options.PortInvalid)
            {
                string value = string.IsNullOrEmpty(options.InvalidPortValue)
                    ? "(missing)"
                    : $"'{options.InvalidPortValue}'";
                Debug.LogWarning($"[Net] Invalid -port value {value}; using {options.Port}.");
            }

            if (net == null)
            {
                error = "Server failed to start: NetworkManager is missing.";
                return false;
            }

            UnityTransport transport = net.NetworkConfig.NetworkTransport as UnityTransport;
            if (transport == null)
            {
                error = "Server failed to start: UnityTransport is missing.";
                return false;
            }

            if (net.IsListening)
            {
                error = "Server failed to start: network is already running.";
                return false;
            }

            resetSession?.Invoke();

            try
            {
                transport.SetConnectionData("0.0.0.0", options.Port);
                ApplyServerEnvironment();
                bool started = net.StartServer();
                if (!started || !net.IsListening)
                {
                    CleanupFailedStart(net, resetSession);
                    error = "Server failed to start.";
                    return false;
                }

                ApplyFrameRateCap(Convert.ToInt32(net.NetworkConfig.TickRate));
                return true;
            }
            catch (Exception exception)
            {
                CleanupFailedStart(net, resetSession);
                error = "Server failed to start: " + exception.Message;
                return false;
            }
        }

        public void Restore()
        {
            for (int i = 0; i < disabledBehaviours.Count; i++)
            {
                BehaviourState state = disabledBehaviours[i];
                if (state.Behaviour != null)
                {
                    state.Behaviour.enabled = state.WasEnabled;
                }
            }
            disabledBehaviours.Clear();

            for (int i = disabledObjects.Count - 1; i >= 0; i--)
            {
                GameObject target = disabledObjects[i];
                if (target != null)
                {
                    target.SetActive(true);
                }
            }
            disabledObjects.Clear();

            if (frameRateApplied)
            {
                QualitySettings.vSyncCount = previousVSyncCount;
                Application.targetFrameRate = previousTargetFrameRate;
                frameRateApplied = false;
            }
        }

        private void CleanupFailedStart(NetworkManager net, Action resetSession)
        {
            if (net != null && net.IsListening)
            {
                net.Shutdown();
            }

            Restore();
            resetSession?.Invoke();
        }

        private void ApplyServerEnvironment()
        {
            Restore();

            if (ShouldDisableCameras())
            {
                Camera[] cameras = UnityEngine.Object.FindObjectsByType<Camera>(
                    FindObjectsInactive.Include,
                    FindObjectsSortMode.None);
                for (int i = 0; i < cameras.Length; i++)
                {
                    Camera camera = cameras[i];
                    if (camera != null && camera.gameObject.activeInHierarchy)
                    {
                        DisableObjectOrBehaviour(camera.gameObject, camera);
                    }
                }
            }

            AudioListener[] listeners = UnityEngine.Object.FindObjectsByType<AudioListener>(
                FindObjectsInactive.Include,
                FindObjectsSortMode.None);
            for (int i = 0; i < listeners.Length; i++)
            {
                AudioListener listener = listeners[i];
                if (listener != null && listener.gameObject.activeInHierarchy)
                {
                    DisableBehaviour(listener);
                }
            }

            Canvas[] canvases = UnityEngine.Object.FindObjectsByType<Canvas>(
                FindObjectsInactive.Include,
                FindObjectsSortMode.None);
            for (int i = 0; i < canvases.Length; i++)
            {
                Canvas canvas = canvases[i];
                if (canvas != null && canvas.gameObject.activeInHierarchy)
                {
                    DisableObjectOrBehaviour(canvas.gameObject, canvas);
                }
            }

            MonoBehaviour[] behaviours = UnityEngine.Object.FindObjectsByType<MonoBehaviour>(
                FindObjectsInactive.Include,
                FindObjectsSortMode.None);
            for (int i = 0; i < behaviours.Length; i++)
            {
                MonoBehaviour behaviour = behaviours[i];
                if (behaviour != null &&
                    behaviour.gameObject.activeInHierarchy &&
                    IsEventSystemType(behaviour.GetType()))
                {
                    DisableObjectOrBehaviour(behaviour.gameObject, behaviour);
                }
            }
        }

        private static bool ShouldDisableCameras()
        {
#if UNITY_SERVER
            return true;
#else
            return Application.isBatchMode ||
                   SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null;
#endif
        }

        private static bool IsEventSystemType(Type type)
        {
            for (Type current = type; current != null; current = current.BaseType)
            {
                if (current.FullName == "UnityEngine.EventSystems.EventSystem")
                {
                    return true;
                }
            }

            return false;
        }

        private void DisableObjectOrBehaviour(GameObject target, Behaviour fallbackBehaviour)
        {
            if (target == null)
            {
                return;
            }

            if (target.GetComponent<NetworkManager>() != null ||
                target.GetComponentInChildren<NetButtons>(true) != null)
            {
                DisableBehaviour(fallbackBehaviour);
                return;
            }

            disabledObjects.Add(target);
            target.SetActive(false);
        }

        private void DisableBehaviour(Behaviour behaviour)
        {
            if (behaviour == null || !behaviour.enabled)
            {
                return;
            }

            disabledBehaviours.Add(new BehaviourState
            {
                Behaviour = behaviour,
                WasEnabled = true
            });
            behaviour.enabled = false;
        }

        private void ApplyFrameRateCap(int tickRate)
        {
            previousTargetFrameRate = Application.targetFrameRate;
            previousVSyncCount = QualitySettings.vSyncCount;
            frameRateApplied = true;
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = Mathf.Max(1, tickRate);
        }
    }
}
