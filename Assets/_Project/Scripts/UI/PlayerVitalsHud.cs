using Civilization.Core;
using Civilization.Monsters;
using Civilization.Player;
using Civilization.World;
using System.Collections.Generic;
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
        private DogRaidDirector _raidDirector;
        private LandPurchaseManager _landPurchaseManager;
        private GUIStyle _readoutStyle;
        private float _health;
        private float _maxHealth;
        private float _energy;
        private float _maxEnergy;
        private bool _helpVisible;
        private float _refusedMessageRemaining;
        private string _refusedMessage = "";
        private float _victoryMessageRemaining;

        private static PlayerVitalsHud _instance;

        private void Awake()
        {
            _instance = this;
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
            _raidDirector = FindAnyObjectByType<DogRaidDirector>();
            _landPurchaseManager = FindAnyObjectByType<LandPurchaseManager>();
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
            if (_instance == this)
            {
                _instance = null;
            }
            if (_state != null)
            {
                _state.HealthChanged -= UpdateHealth;
                _state.EnergyChanged -= UpdateEnergy;
            }
        }

        private void Update()
        {
            Keyboard keyboard = Keyboard.current;
            if (keyboard == null)
            {
                return;
            }

            if (keyboard.hKey.wasPressedThisFrame)
            {
                _helpVisible = !_helpVisible;
            }

            if (_refusedMessageRemaining > 0f)
            {
                _refusedMessageRemaining -= Time.unscaledDeltaTime;
                if (_refusedMessageRemaining <= 0f)
                {
                    _refusedMessage = "";
                }
            }

            if (_victoryMessageRemaining > 0f)
            {
                _victoryMessageRemaining -= Time.unscaledDeltaTime;
            }

#if UNITY_EDITOR
            if (_state == null)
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
#endif
        }

        /// <summary>
        /// Shows a short HUD feedback message for a refused action.
        /// </summary>
        public static void ShowRefusedAction(string message)
        {
            if (_instance == null)
            {
                return;
            }

            _instance._refusedMessage = message;
            _instance._refusedMessageRemaining = 3f;
        }

        /// <summary>
        /// Shows the short victory message after the dragon is defeated.
        /// </summary>
        public static void ShowVictory()
        {
            if (_instance == null)
            {
                return;
            }

            _instance._victoryMessageRemaining = 5f;
        }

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
            DrawRaidAndWallStatus();
            DrawInventory();

            if (_state != null)
            {
                int houseCount = buildManager != null ? buildManager.NpcHouseCount : 0;
                GUI.Label(
                    new Rect(20f, 128f, 260f, 22f),
                    $"Clan Level: {_state.ClanLevel}   Houses: {houseCount}/{_state.ClanLevel}",
                    _readoutStyle);

                GUI.Label(
                    new Rect(20f, 152f, 520f, 22f),
                    $"Objective: {GetObjective()}",
                    _readoutStyle);
            }

            float homeStatusY = 178f;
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
            GUI.Label(new Rect(20f, 202f, 760f, 22f), "F1: damage Health   F2: drain Energy   F3: refill both   F4: spawn test Dog   F5: start Dog raid now", _readoutStyle);
#endif

            if (_helpVisible)
            {
                Rect helpRect = new Rect(Screen.width - 330f, 20f, 310f, 306f);
                GUI.Box(helpRect, "Controls (H to close)");
                GUI.Label(new Rect(helpRect.x + 12f, helpRect.y + 32f, 286f, 250f),
                    "B - Place Home\n" +
                    "L - Buy hex at player position\n" +
                    "U - Upgrade clan\n" +
                    "N - Place NPC house\n" +
                    "E - Gather a nearby node\n" +
                    "1 - Use Berries\n" +
                    "2 - Use Healing Herb\n" +
                    "J - Melee combo (3 hits)\n" +
                    "Q - Dodge (20 Energy)\n" +
                    "C - Capture weakened monster\n" +
                    "R - Repair nearby wall or gate\n" +
                    "T - Teleport Home\n" +
                    "F - Restore near Home",
                    _readoutStyle);
            }

            if (_refusedMessageRemaining > 0f && !string.IsNullOrEmpty(_refusedMessage))
            {
                GUI.Label(
                    new Rect(Screen.width * 0.5f - 170f, Screen.height - 70f, 340f, 28f),
                    _refusedMessage,
                    _readoutStyle);
            }

            if (_victoryMessageRemaining > 0f)
            {
                GUI.Label(
                    new Rect(Screen.width * 0.5f - 170f, 20f, 340f, 34f),
                    "VICTORY",
                    _readoutStyle);
            }
        }

        private void DrawRaidAndWallStatus()
        {
            float y = 80f;
            if (_raidDirector != null)
            {
                if (_raidDirector.TryGetWarningRemaining(out float warningRemaining))
                {
                    int totalSeconds = Mathf.CeilToInt(warningRemaining);
                    GUI.Label(
                        new Rect(20f, y, 620f, 22f),
                        $"Dog raid incoming: {totalSeconds / 60}:{totalSeconds % 60:00}",
                        _readoutStyle);
                    y += 24f;
                }
                else if (_raidDirector.IsRaidActive)
                {
                    GUI.Label(
                        new Rect(20f, y, 620f, 22f),
                        $"Dog raid active: {_raidDirector.RemainingRaidDogs} Dogs",
                        _readoutStyle);
                    y += 24f;
                }
            }

            if (_landPurchaseManager != null &&
                _state != null &&
                _landPurchaseManager.TryGetNearestDamagedSegment(
                    playerMover.transform.position,
                    15f,
                    out WallSegmentStatus status))
            {
                string label = status.IsGate ? "Gate" : "Wall";
                if (status.Hp <= 0f)
                {
                    label += " destroyed";
                }

                string text = $"{label} HP: {status.Hp:0} / {status.MaxHp:0}";
                if (status.Distance <= _landPurchaseManager.RepairRange)
                {
                    text += _landPurchaseManager.RepairWoodCost > 0
                        ? $"   R - Repair ({_landPurchaseManager.RepairWoodCost} Wood)"
                        : "   R - Repair";
                }

                GUI.Label(new Rect(20f, y, 760f, 22f), text, _readoutStyle);
            }
        }

        private void DrawInventory()
        {
            if (_playerGatherer == null ||
                _playerGatherer.Inventory == null ||
                _playerGatherer.ItemDefinitions == null)
            {
                return;
            }

            float startY = 226f;
            float columnWidth = 150f;
            int index = 0;
            var shownIds = new System.Collections.Generic.HashSet<string>();
            IReadOnlyList<ItemDefinition> definitions = _playerGatherer.ItemDefinitions;
            for (int i = 0; i < definitions.Count; i++)
            {
                ItemDefinition definition = definitions[i];
                if (definition == null ||
                    string.IsNullOrEmpty(definition.Id) ||
                    !shownIds.Add(definition.Id))
                {
                    continue;
                }

                string suffix = definition.Id == ItemIds.Berries
                    ? " (1)"
                    : definition.Id == ItemIds.HealingHerb
                        ? " (2)"
                        : "";
                int column = index % 2;
                int row = index / 2;
                GUI.Label(
                    new Rect(20f + column * columnWidth, startY + row * 22f, columnWidth - 4f, 22f),
                    $"{definition.DisplayName}{suffix}: {_playerGatherer.Inventory.GetAmount(definition.Id)}",
                    _readoutStyle);
                index++;
            }
        }

        private string GetObjective()
        {
            if (_playerGatherer == null || _playerGatherer.Inventory == null)
            {
                return "Gather Wood";
            }

            if (!_state.HasHome)
            {
                if (_playerGatherer.Inventory.GetAmount(ItemIds.Wood) < 10)
                {
                    return "Gather Wood";
                }

                return "Place Home";
            }

            if (_state.OwnedHexes.Count < 2)
            {
                return "Buy a second hex";
            }

            if (_state.ClanLevel < 2)
            {
                return "Upgrade clan";
            }

            int houseCount = buildManager != null
                ? Mathf.Max(buildManager.NpcHouseCount, _state.NpcHousePositions.Count)
                : _state.NpcHousePositions.Count;
            if (houseCount == 0)
            {
                return "Place an NPC house";
            }

            if (!_state.DragonDefeated)
            {
                return "Defeat the dragon";
            }

            return "Free play";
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
