using UnityEngine;

namespace Civilization.UI
{
    /// <summary>
    /// Reusable camera-facing world-space health bar that follows its owning object.
    /// </summary>
    public sealed class UnitHealthBar : MonoBehaviour
    {
        [Header("Layout")]
        [SerializeField, Min(0.01f)] private float width = 1.4f;
        [SerializeField, Min(0.01f)] private float height = 0.16f;
        [SerializeField, Min(0f)] private float headPadding = 0.25f;
        [SerializeField] private int sortingOrder;
        [SerializeField, Min(0.001f)] private float thresholdLineWidth = 0.04f;

        [Header("Colors")]
        [SerializeField] private Color backgroundColor = new(0f, 0f, 0f, 0.8f);
        [SerializeField] private Color fillColor = new(0.25f, 0.85f, 0.3f, 1f);
        [SerializeField] private Color thresholdColor = new(1f, 0.85f, 0.1f, 1f);
        [SerializeField] private Color knockedOutBackgroundColor = new(0.32f, 0.04f, 0.04f, 0.95f);
        [SerializeField] private Color knockedOutFillColor = new(0.75f, 0.16f, 0.12f, 1f);

        private static Sprite _sharedWhiteSprite;

        private GameObject _barRoot;
        private Transform _fillTransform;
        private SpriteRenderer _backgroundRenderer;
        private SpriteRenderer _fillRenderer;
        private SpriteRenderer _thresholdRenderer;
        private bool _knockedOut;
        private Renderer[] _cachedRenderers;
        private float _currentHp = 1f;
        private float _maxHp = 1f;
        private bool _showOnlyWhenDamaged;
        private bool _hasCaptureThreshold;
        private float _captureThreshold01;
        private bool _barVisible = true;
        private bool _initialized;

        private static Sprite SharedWhiteSprite
        {
            get
            {
                if (_sharedWhiteSprite != null)
                {
                    return _sharedWhiteSprite;
                }

                Texture2D texture = new(1, 1, TextureFormat.RGBA32, false)
                {
                    name = "UnitHealthBar White Texture",
                    hideFlags = HideFlags.HideAndDontSave
                };
                texture.SetPixel(0, 0, Color.white);
                texture.Apply();

                _sharedWhiteSprite = Sprite.Create(
                    texture,
                    new Rect(0f, 0f, 1f, 1f),
                    new Vector2(0.5f, 0.5f),
                    1f,
                    0,
                    SpriteMeshType.FullRect);
                _sharedWhiteSprite.name = "UnitHealthBar White Sprite";
                _sharedWhiteSprite.hideFlags = HideFlags.HideAndDontSave;
                return _sharedWhiteSprite;
            }
        }

        /// <summary>
        /// Adds or reuses a health bar component on the owner object and builds its visuals.
        /// </summary>
        public static UnitHealthBar Attach(
            GameObject owner,
            bool showOnlyWhenDamaged,
            bool hasCaptureThreshold,
            float captureThreshold01)
        {
            if (owner == null)
            {
                return null;
            }

            UnitHealthBar healthBar = owner.GetComponent<UnitHealthBar>();
            if (healthBar == null)
            {
                healthBar = owner.AddComponent<UnitHealthBar>();
            }

            healthBar.Initialize(showOnlyWhenDamaged, hasCaptureThreshold, captureThreshold01);
            return healthBar;
        }

        /// <summary>
        /// Destroys this bar and its separate visual root.
        /// </summary>
        public void Dispose()
        {
            _initialized = false;
            DestroyBarRoot();
            if (Application.isPlaying)
            {
                Destroy(this);
            }
            else
            {
                DestroyImmediate(this);
            }
        }

        public void SetHealth(float currentHp, float maxHp)
        {
            _maxHp = Mathf.Max(0f, maxHp);
            _currentHp = Mathf.Clamp(currentHp, 0f, _maxHp);
            if (!_initialized)
            {
                return;
            }

            UpdateFillVisual();
            ApplyVisibility();
        }

        public void SetVisible(bool visible)
        {
            _barVisible = visible;
            ApplyVisibility();
        }

        /// <summary>
        /// Changes the bar colours to make a knocked-out defender distinguishable.
        /// </summary>
        public void SetKnockedOut(bool knockedOut)
        {
            if (_knockedOut == knockedOut)
            {
                return;
            }

            _knockedOut = knockedOut;
            UpdateColors();
        }

        public void SetCaptureThreshold01(float threshold01)
        {
            _captureThreshold01 = Mathf.Clamp01(threshold01);
            if (_initialized)
            {
                UpdateThresholdVisual();
            }
        }

        private void Initialize(bool showOnlyWhenDamaged, bool hasCaptureThreshold, float captureThreshold01)
        {
            _showOnlyWhenDamaged = showOnlyWhenDamaged;
            _hasCaptureThreshold = hasCaptureThreshold;
            _captureThreshold01 = Mathf.Clamp01(captureThreshold01);
            _barVisible = true;
            _knockedOut = false;

            CacheRenderers();
            EnsureVisuals();
            _initialized = true;
            UpdateFillVisual();
            UpdateColors();
            UpdateThresholdVisual();
            ApplyVisibility();
        }

        private void OnEnable()
        {
            if (_initialized)
            {
                ApplyVisibility();
            }
        }

        private void OnDisable()
        {
            if (_barRoot != null)
            {
                _barRoot.SetActive(false);
            }
        }

        private void OnDestroy()
        {
            _initialized = false;
            DestroyBarRoot();
        }

        private void LateUpdate()
        {
            if (!_initialized || _barRoot == null)
            {
                return;
            }

            ApplyVisibility();
            if (!_barRoot.activeSelf)
            {
                return;
            }

            Vector3 headPosition = GetHeadPosition();
            _barRoot.transform.position = headPosition;

            Camera targetCamera = Camera.main;
            if (targetCamera != null)
            {
                Vector3 facing = headPosition - targetCamera.transform.position;
                if (facing.sqrMagnitude > 0.000001f)
                {
                    _barRoot.transform.rotation = Quaternion.LookRotation(facing, Vector3.up);
                }
            }
        }

        private void CacheRenderers()
        {
            Renderer[] renderers = GetComponentsInChildren<Renderer>(true);
            _cachedRenderers = renderers != null ? renderers : new Renderer[0];
        }

        private void EnsureVisuals()
        {
            if (_barRoot != null)
            {
                return;
            }

            _barRoot = new GameObject("UnitHealthBar");
            _barRoot.transform.localScale = Vector3.one;

            GameObject backgroundObject = CreateLayer(
                "Background",
                backgroundColor,
                sortingOrder,
                new Vector3(width, height, 1f),
                Vector3.zero);
            _backgroundRenderer = backgroundObject.GetComponent<SpriteRenderer>();

            GameObject fillObject = CreateLayer(
                "Fill",
                fillColor,
                sortingOrder + 1,
                new Vector3(width, height * 0.72f, 1f),
                Vector3.zero);
            _fillTransform = fillObject.transform;
            _fillRenderer = fillObject.GetComponent<SpriteRenderer>();

            GameObject thresholdObject = CreateLayer(
                "Capture Threshold",
                thresholdColor,
                sortingOrder + 2,
                new Vector3(thresholdLineWidth, height * 1.15f, 1f),
                Vector3.zero);
            _thresholdRenderer = thresholdObject.GetComponent<SpriteRenderer>();
        }

        private GameObject CreateLayer(
            string layerName,
            Color color,
            int order,
            Vector3 scale,
            Vector3 localPosition)
        {
            GameObject layer = new(layerName);
            layer.transform.SetParent(_barRoot.transform, false);
            layer.transform.localPosition = localPosition;
            layer.transform.localRotation = Quaternion.identity;
            layer.transform.localScale = scale;

            SpriteRenderer renderer = layer.AddComponent<SpriteRenderer>();
            renderer.sprite = SharedWhiteSprite;
            renderer.color = color;
            renderer.sortingOrder = order;
            return layer;
        }

        private void UpdateFillVisual()
        {
            if (_fillTransform == null)
            {
                return;
            }

            float ratio = _maxHp > 0f ? Mathf.Clamp01(_currentHp / _maxHp) : 0f;
            float fillWidth = width * ratio;
            _fillTransform.localScale = new Vector3(fillWidth, height * 0.72f, 1f);
            _fillTransform.localPosition = new Vector3(
                -width * 0.5f + fillWidth * 0.5f,
                0f,
                0f);
        }

        private void UpdateColors()
        {
            if (_backgroundRenderer != null)
            {
                _backgroundRenderer.color = _knockedOut ? knockedOutBackgroundColor : backgroundColor;
            }

            if (_fillRenderer != null)
            {
                _fillRenderer.color = _knockedOut ? knockedOutFillColor : fillColor;
            }
        }

        private void UpdateThresholdVisual()
        {
            if (_thresholdRenderer == null)
            {
                return;
            }

            bool showThreshold = _hasCaptureThreshold && _captureThreshold01 > 0f;
            _thresholdRenderer.gameObject.SetActive(showThreshold);
            if (!showThreshold)
            {
                return;
            }

            _thresholdRenderer.transform.localPosition = new Vector3(
                -width * 0.5f + width * _captureThreshold01,
                0f,
                0f);
        }

        private void ApplyVisibility()
        {
            if (_barRoot == null)
            {
                return;
            }

            bool shouldShow = _initialized && _barVisible && gameObject.activeInHierarchy;
            if (shouldShow && _showOnlyWhenDamaged)
            {
                shouldShow = _maxHp > 0f && _currentHp < _maxHp;
            }

            if (_barRoot.activeSelf != shouldShow)
            {
                _barRoot.SetActive(shouldShow);
            }
        }

        private Vector3 GetHeadPosition()
        {
            if (_cachedRenderers == null || _cachedRenderers.Length == 0)
            {
                return transform.position + Vector3.up * headPadding;
            }

            bool hasBounds = false;
            Bounds bounds = default;
            for (int i = 0; i < _cachedRenderers.Length; i++)
            {
                Renderer renderer = _cachedRenderers[i];
                if (renderer == null || !renderer.enabled || !renderer.gameObject.activeInHierarchy)
                {
                    continue;
                }

                if (!hasBounds)
                {
                    bounds = renderer.bounds;
                    hasBounds = true;
                }
                else
                {
                    bounds.Encapsulate(renderer.bounds);
                }
            }

            if (!hasBounds)
            {
                return transform.position + Vector3.up * headPadding;
            }

            return new Vector3(bounds.center.x, bounds.max.y + headPadding, bounds.center.z);
        }

        private void DestroyBarRoot()
        {
            if (_barRoot == null)
            {
                return;
            }

            _barRoot.SetActive(false);
            if (Application.isPlaying)
            {
                Destroy(_barRoot);
            }
            else
            {
                DestroyImmediate(_barRoot);
            }

            _barRoot = null;
            _fillTransform = null;
            _backgroundRenderer = null;
            _fillRenderer = null;
            _thresholdRenderer = null;
        }
    }
}
