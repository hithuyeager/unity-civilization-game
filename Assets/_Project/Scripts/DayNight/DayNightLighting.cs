using UnityEngine;

namespace Civilization.DayNight
{
    /// <summary>
    /// Presents the day/night cycle on the scene's directional light and ambient color.
    /// </summary>
    public sealed class DayNightLighting : MonoBehaviour
    {
        [Header("Reference")]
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

        private DayNightManager _dayNightManager;
        private Color _originalLightColor;
        private float _originalLightIntensity;
        private Color _originalAmbientLight;
        private bool _hasOriginalLight;
        private bool _hasOriginalAmbient;

        private void Awake()
        {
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
            _dayNightManager = FindAnyObjectByType<DayNightManager>();
            if (_dayNightManager != null)
            {
                _dayNightManager.CycleReset += HandleCycleReset;
                _dayNightManager.WarningStarted += HandleCycleBoundary;
                _dayNightManager.NightStarted += HandleCycleBoundary;
                _dayNightManager.DayStarted += HandleCycleBoundary;
            }

            ApplyImmediate(GetTargetLightColor(), GetTargetLightIntensity(), GetTargetAmbientColor());
        }

        private void OnDestroy()
        {
            if (_dayNightManager != null)
            {
                _dayNightManager.CycleReset -= HandleCycleReset;
                _dayNightManager.WarningStarted -= HandleCycleBoundary;
                _dayNightManager.NightStarted -= HandleCycleBoundary;
                _dayNightManager.DayStarted -= HandleCycleBoundary;
                _dayNightManager = null;
            }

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
            if (_dayNightManager == null)
            {
                return;
            }

            float step = transitionSeconds > 0f
                ? Mathf.Clamp01(Time.deltaTime / transitionSeconds)
                : 1f;
            Color targetLightColor = GetTargetLightColor();
            float targetIntensity = GetTargetLightIntensity();
            Color targetAmbient = GetTargetAmbientColor();
            if (directionalLight != null)
            {
                directionalLight.color = Color.Lerp(directionalLight.color, targetLightColor, step);
                directionalLight.intensity = Mathf.Lerp(directionalLight.intensity, targetIntensity, step);
            }

            RenderSettings.ambientLight = Color.Lerp(RenderSettings.ambientLight, targetAmbient, step);
        }

        private void HandleCycleReset()
        {
            ApplyImmediate(dayLightColor, dayLightIntensity, dayAmbientColor);
        }

        private void HandleCycleBoundary()
        {
            ApplyImmediate(GetTargetLightColor(), GetTargetLightIntensity(), GetTargetAmbientColor());
        }

        private Color GetTargetLightColor()
        {
            if (_dayNightManager == null || _dayNightManager.IsDay)
            {
                return _dayNightManager != null && _dayNightManager.IsWarning
                    ? warningLightColor
                    : dayLightColor;
            }

            return nightLightColor;
        }

        private float GetTargetLightIntensity()
        {
            if (_dayNightManager == null || _dayNightManager.IsDay)
            {
                return _dayNightManager != null && _dayNightManager.IsWarning
                    ? warningLightIntensity
                    : dayLightIntensity;
            }

            return nightLightIntensity;
        }

        private Color GetTargetAmbientColor()
        {
            if (_dayNightManager == null || _dayNightManager.IsDay)
            {
                return _dayNightManager != null && _dayNightManager.IsWarning
                    ? warningAmbientColor
                    : dayAmbientColor;
            }

            return nightAmbientColor;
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
