using Civilization.Core;
using Civilization.Player;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Civilization.UI
{
    /// <summary>
    /// Displays player Health and Energy and provides Editor-only stat test keys.
    /// </summary>
    public sealed class PlayerVitalsHud : MonoBehaviour
    {
        private static readonly Color HealthColor = new(0.78f, 0.18f, 0.16f);
        private static readonly Color EnergyColor = new(0.18f, 0.52f, 0.82f);
        private static readonly Color BarBackground = new(0.12f, 0.12f, 0.12f, 0.9f);

        [SerializeField] private ThirdPersonLandMover playerMover;
        [SerializeField] private Civilization.Building.BuildManager buildManager;

        private GameState _state;
        private PlayerGatherer _playerGatherer;
        private GUIStyle _readoutStyle;
        private float _health;
        private float _maxHealth;
        private float _energy;
        private float _maxEnergy;

        private void Awake()
        {
            if (playerMover == null)
            {
                playerMover = GetComponent<ThirdPersonLandMover>();
            }

            if (playerMover == null)
            {
                Debug.LogError("PlayerVitalsHud requires a ThirdPersonLandMover reference.", this);
                enabled = false;
                return;
            }

            _state = playerMover.State;
            _playerGatherer = playerMover.GetComponent<PlayerGatherer>();
            if (buildManager == null)
            {
                buildManager = playerMover.GetComponent<Civilization.Building.BuildManager>();
            }
            if (_playerGatherer == null)
            {
                Debug.LogError("PlayerVitalsHud requires a PlayerGatherer to display consumable counts.", this);
            }

            _state.HealthChanged += UpdateHealth;
            _state.EnergyChanged += UpdateEnergy;
            UpdateHealth(_state.Health, _state.MaxHealth);
            UpdateEnergy(_state.Energy, _state.MaxEnergy);
        }

        private void OnDestroy()
        {
            if (_state != null)
            {
                _state.HealthChanged -= UpdateHealth;
                _state.EnergyChanged -= UpdateEnergy;
            }
        }

#if UNITY_EDITOR
        private void Update()
        {
            Keyboard keyboard = Keyboard.current;
            if (keyboard == null || _state == null)
            {
                return;
            }

            if (keyboard.f1Key.wasPressedThisFrame)
            {
                _state.SetHealth(_state.Health - 25f);
            }

            if (keyboard.f2Key.wasPressedThisFrame)
            {
                _state.SetEnergy(_state.Energy - 25f);
            }

            if (keyboard.f3Key.wasPressedThisFrame)
            {
                _state.SetHealth(_state.MaxHealth);
                _state.SetEnergy(_state.MaxEnergy);
            }
        }
#endif

        private void OnGUI()
        {
            if (_state == null)
            {
                return;
            }

            if (_readoutStyle == null)
            {
                _readoutStyle = new GUIStyle(GUI.skin.label)
                {
                    alignment = TextAnchor.MiddleLeft,
                    fontSize = 14,
                    normal = { textColor = Color.white }
                };
            }

            DrawBar(new Rect(20f, 20f, 260f, 24f), "Health", _health, _maxHealth, HealthColor);
            DrawBar(new Rect(20f, 50f, 260f, 24f), "Energy", _energy, _maxEnergy, EnergyColor);
            if (_playerGatherer != null && _playerGatherer.Inventory != null)
            {
                GUI.Label(
                    new Rect(20f, 80f, 260f, 22f),
                    $"Berries (1): {_playerGatherer.Inventory.GetAmount(ItemIds.Berries)}",
                    _readoutStyle);
                GUI.Label(
                    new Rect(20f, 104f, 260f, 22f),
                    $"Healing Herb (2): {_playerGatherer.Inventory.GetAmount(ItemIds.HealingHerb)}",
                    _readoutStyle);
            }

            if (_state != null)
            {
                int houseCount = buildManager != null ? buildManager.NpcHouseCount : 0;
                GUI.Label(
                    new Rect(20f, 128f, 260f, 22f),
                    $"Clan Level: {_state.ClanLevel}   Houses: {houseCount}/{_state.ClanLevel}",
                    _readoutStyle);
            }

            float homeStatusY = 154f;
            if (playerMover.IsHomeTeleportCasting)
            {
                GUI.Label(
                    new Rect(20f, homeStatusY, 420f, 22f),
                    $"Teleporting home: {playerMover.HomeTeleportCastRemaining:0.0}s",
                    _readoutStyle);
                homeStatusY += 24f;
            }

            if (playerMover.IsNearHome)
            {
                GUI.Label(
                    new Rect(20f, homeStatusY, 420f, 22f),
                    "Press F near Home to restore Health and Energy",
                    _readoutStyle);
            }
#if UNITY_EDITOR
            GUI.Label(new Rect(20f, 178f, 420f, 22f), "F1: damage Health   F2: drain Energy   F3: refill both", _readoutStyle);
#endif
        }

        private void DrawBar(Rect rect, string label, float value, float maximum, Color fillColor)
        {
            float ratio = maximum > 0f ? Mathf.Clamp01(value / maximum) : 0f;
            Color previousColor = GUI.color;
            GUI.color = BarBackground;
            GUI.DrawTexture(rect, Texture2D.whiteTexture);

            GUI.color = fillColor;
            GUI.DrawTexture(new Rect(rect.x, rect.y, rect.width * ratio, rect.height), Texture2D.whiteTexture);
            GUI.color = previousColor;

            GUI.Label(rect, $"{label}: {value:0} / {maximum:0}", _readoutStyle);
        }

        private void UpdateHealth(float value, float maximum)
        {
            _health = _state != null ? _state.Health : value;
            _maxHealth = _state != null ? _state.MaxHealth : maximum;
        }

        private void UpdateEnergy(float value, float maximum)
        {
            _energy = value;
            _maxEnergy = maximum;
        }
    }
}
