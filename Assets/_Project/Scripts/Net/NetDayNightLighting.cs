using UnityEngine;

namespace Civilization.Net
{
    /// <summary>
    /// Applies the replicated day/night state to the local directional light and ambient
    /// color. It never advances a clock and works for late joiners because it waits for
    /// NetDayNightManager to expose the server's initial state before applying lighting.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class NetDayNightLighting : MonoBehaviour
    {
        private const int TargetDay = 0;
        private const int TargetWarning = 1;
        private const int TargetNight = 2;

        [Header("Reference")]
        [SerializeField] private NetDayNightManager dayNightManager;
        [SerializeField] private Light directionalLight;

        [Header("Transition")]
        [SerializeField, Min(0.01f)] private float transitionSeconds = 2f;
        [SerializeField] private Color dayLightColor = new(1f, 0.97f, 0.9f);
        [SerializeField, Min(0f)] private float dayLightIntensity = 1.25f;
        [SerializeField] private Color warningLightColor = new(1f, 0.72f, 0.48f);
        [SerializeField, Min(0f)] private float warningLightIntensity = 0.9f;
        [SerializeField] private Color nightLightColor = new(0.2f, 0.28f, 0.55f);
        [SerializeField, Min(0f)] private float nightLightIntensity = 0.28f;
        [SerializeField] private Color dayAmbientColor = new(0.55f, 0.58f, 0.62f);
        [SerializeField] private Color warningAmbientColor = new(0.42f, 0.35f, 0.34f);
        [SerializeField] private Color nightAmbientColor = new(0.1f, 0.13f, 0.24f);

        private Color _originalLightColor;
        private float _originalLightIntensity;
        private Color _originalAmbientLight;
        private bool _hasOriginalLight;
        private bool _hasOriginalAmbient;
        private bool _hasAppliedState;
        private int _appliedTarget = -1;

        private void Awake()
        {
            if (dayNightManager == null)
            {
                dayNightManager = FindAnyObjectByType<NetDayNightManager>();
            }

            if (directionalLight == null)
            {
                directionalLight = RenderSettings.sun;
            }

            if (directionalLight == null)
            {
                Light[] lights = FindObjectsByType<Light>(FindObjectsInactive.Exclude);
                for (int i = 0; i < lights.Length; i++)
                {
                    if (lights[i] != null && lights[i].type == LightType.Directional)
                    {
                        directionalLight = lights[i];
                        break;
                    }
                }
            }

            if (directionalLight != null)
            {
                _originalLightColor = directionalLight.color;
                _originalLightIntensity = directionalLight.intensity;
                _hasOriginalLight = true;
            }

            _originalAmbientLight = RenderSettings.ambientLight;
            _hasOriginalAmbient = true;
        }

        private void OnDestroy()
        {
            if (_hasOriginalLight && directionalLight != null)
            {
                directionalLight.color = _originalLightColor;
                directionalLight.intensity = _originalLightIntensity;
            }

            if (_hasOriginalAmbient)
            {
                RenderSettings.ambientLight = _originalAmbientLight;
            }
        }

        private void Update()
        {
            if (dayNightManager == null || !dayNightManager.IsReady)
            {
                return;
            }

            int target = GetTarget();
            Color targetLightColor = GetTargetLightColor(target);
            float targetIntensity = GetTargetLightIntensity(target);
            Color targetAmbient = GetTargetAmbientColor(target);

            if (!_hasAppliedState || target != _appliedTarget)
            {
                ApplyImmediate(targetLightColor, targetIntensity, targetAmbient);
                _appliedTarget = target;
                _hasAppliedState = true;
                return;
            }

            float step = transitionSeconds > 0f
                ? Mathf.Clamp01(Time.deltaTime / transitionSeconds)
                : 1f;
            if (directionalLight != null)
            {
                directionalLight.color = Color.Lerp(directionalLight.color, targetLightColor, step);
                directionalLight.intensity = Mathf.Lerp(directionalLight.intensity, targetIntensity, step);
            }

            RenderSettings.ambientLight = Color.Lerp(RenderSettings.ambientLight, targetAmbient, step);
        }

        private int GetTarget()
        {
            if (dayNightManager.IsNight)
            {
                return TargetNight;
            }

            return dayNightManager.IsWarning ? TargetWarning : TargetDay;
        }

        private Color GetTargetLightColor(int target)
        {
            switch (target)
            {
                case TargetNight:
                    return nightLightColor;
                case TargetWarning:
                    return warningLightColor;
                default:
                    return dayLightColor;
            }
        }

        private float GetTargetLightIntensity(int target)
        {
            switch (target)
            {
                case TargetNight:
                    return nightLightIntensity;
                case TargetWarning:
                    return warningLightIntensity;
                default:
                    return dayLightIntensity;
            }
        }

        private Color GetTargetAmbientColor(int target)
        {
            switch (target)
            {
                case TargetNight:
                    return nightAmbientColor;
                case TargetWarning:
                    return warningAmbientColor;
                default:
                    return dayAmbientColor;
            }
        }

        private void ApplyImmediate(Color lightColor, float lightIntensity, Color ambientColor)
        {
            if (directionalLight != null)
            {
                directionalLight.color = lightColor;
                directionalLight.intensity = lightIntensity;
            }

            RenderSettings.ambientLight = ambientColor;
        }
    }
}
