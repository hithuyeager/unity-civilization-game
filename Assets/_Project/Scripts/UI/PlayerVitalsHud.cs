using Civilization.Clan;
using Civilization.Core;
using Civilization.DayNight;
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
        private const float NpcHousePromptRange = 3.5f;
        private static readonly Color HealthColor = new(0.78f, 0.18f, 0.16f);
        private static readonly Color EnergyColor = new(0.18f, 0.52f, 0.82f);
        private static readonly Color BarBackground = new(0.12f, 0.12f, 0.12f, 0.9f);
        private static readonly Color NightWarningColor = new(1f, 0.72f, 0.25f);
        private static readonly Color NightColor = new(0.62f, 0.72f, 1f);

        [SerializeField] private ThirdPersonLandMover playerMover;
        [SerializeField] private Civilization.Building.BuildManager buildManager;
        [SerializeField] private BossSpawner bossSpawner;

        private GameState _state;
        private PlayerGatherer _playerGatherer;
        private LandPurchaseManager _landPurchaseManager;
        private GateAssignmentManager _gateAssignmentManager;
        private DragonFlightController _dragonController;
        private GameSaveManager _saveManager;
        private DayNightManager _dayNightManager;
        private GUIStyle _readoutStyle;
        private float _health;
        private float _maxHealth;
        private float _energy;
        private float _maxEnergy;
        private bool _helpVisible;
        private bool _inventoryVisible;
        private float _refusedMessageRemaining;
        private string _refusedMessage = "";
        private float _victoryMessageRemaining;
        private string _victoryMessage = "";
        private float _bossDefeatedMessageRemaining;
        private string _bossDefeatedMessage = "";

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
            _landPurchaseManager = FindAnyObjectByType<LandPurchaseManager>();
            _gateAssignmentManager = playerMover.GetComponent<GateAssignmentManager>();
            _dragonController = playerMover.DragonController;
            if (_dragonController == null)
            {
                _dragonController = playerMover.GetComponent<DragonFlightController>();
            }
            _saveManager = playerMover.GetComponent<GameSaveManager>();
            if (_saveManager == null)
            {
                _saveManager = FindAnyObjectByType<GameSaveManager>();
            }
            if (buildManager == null)
            {
                buildManager = playerMover.GetComponent<Civilization.Building.BuildManager>();
            }
            if (bossSpawner == null)
            {
                bossSpawner = FindAnyObjectByType<BossSpawner>();
            }
            _dayNightManager = FindAnyObjectByType<DayNightManager>();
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

            if (keyboard.iKey.wasPressedThisFrame)
            {
                _inventoryVisible = !_inventoryVisible;
            }

            if (keyboard.kKey.wasPressedThisFrame &&
                TryGetNearestNpcHouse(out Vector3 nearbyHousePosition))
            {
                _state.CycleHouseGatherItemId(nearbyHousePosition);
                _saveManager?.SaveNow();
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

            if (_bossDefeatedMessageRemaining > 0f)
            {
                _bossDefeatedMessageRemaining -= Time.unscaledDeltaTime;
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
        /// Shows the short victory message after a boss is captured.
        /// </summary>
        public static void ShowVictory(string bossName)
        {
            if (_instance == null)
            {
                return;
            }

            _instance._victoryMessage = $"VICTORY: {bossName} captured!";
            _instance._victoryMessageRemaining = 5f;
        }

        /// <summary>
        /// Shows the short message after a boss is killed and scheduled to return.
        /// </summary>
        public static void ShowBossDefeated(string bossName)
        {
            if (_instance == null)
            {
                return;
            }

            _instance._bossDefeatedMessage = $"{bossName} defeated, it will return";
            _instance._bossDefeatedMessageRemaining = 4f;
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
            DrawDragonStatus();
            DrawWallStatus();
            DrawInventory();
            DrawInventoryPanel();
            DrawGatePrompt();
            DrawDayNightStatus();
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            DrawStartNightButton();
#endif

            if (_state != null)
            {
                int houseCount = buildManager != null ? buildManager.NpcHouseCount : 0;
                GUI.Label(
                    new Rect(20f, 128f, 260f, 22f),
                    $"Clan Level: {_state.ClanLevel}   Houses: {houseCount}/{_state.ClanLevel}",
                    _readoutStyle);

                int horseCount = _state.OwnedHorses != null ? _state.OwnedHorses.Count : 0;
                int horseLimit = buildManager != null ? buildManager.HorseLimit : 1;
                string stableStatus = _state.HasStable ? "Stable" : "No stable (G)";
                GUI.Label(
                    new Rect(320f, 128f, 360f, 22f),
                    $"Horses: {horseCount}/{horseLimit}   {stableStatus}",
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
                homeStatusY += 24f;
            }

            if (playerMover.IsMounted)
            {
                GUI.Label(
                    new Rect(20f, homeStatusY, 420f, 22f),
                    "V to dismount",
                    _readoutStyle);
                homeStatusY += 24f;
            }
            else if (playerMover.CanMountHorse)
            {
                GUI.Label(
                    new Rect(20f, homeStatusY, 420f, 22f),
                    "V to ride",
                    _readoutStyle);
                homeStatusY += 24f;
            }

            if (TryGetNearestNpcHouse(out Vector3 nearbyHousePosition))
            {
                string resourceName = NpcHouseGatherResources.GetDisplayName(
                    _state.GetHouseGatherItemId(nearbyHousePosition));
                GUI.Label(
                    new Rect(20f, homeStatusY, 420f, 22f),
                    $"Gatherer: {resourceName} (K to change)",
                    _readoutStyle);
            }
#if UNITY_EDITOR
            GUI.Label(new Rect(20f, 202f, 760f, 22f), "F1: damage Health   F2: drain Energy   F3: refill both   F4: spawn test Dog", _readoutStyle);
#endif

            if (_helpVisible)
            {
                Rect helpRect = new Rect(Screen.width - 330f, 20f, 310f, 454f);
                GUI.Box(helpRect, "Controls (H to close)");
                GUI.Label(new Rect(helpRect.x + 12f, helpRect.y + 32f, 286f, 400f),
                    "B - Place Home\n" +
                    "L - Buy hex at player position\n" +
                    "U - Upgrade clan\n" +
                    "N - Place NPC house\n" +
                    "G - Place Stable (owned land)\n" +
                    "V - Ride/dismount horse (near Stable)\n" +
                    "E - Gather a nearby node\n" +
                    "1 - Use Berries\n" +
                    "2 - Use Healing Herb\n" +
                    "J - Melee combo (3 hits)\n" +
                    "Q - Dodge (20 Energy)\n" +
                    "C - Capture weakened targets\n" +
                    "R - Repair nearby wall or gate\n" +
                    "T - Teleport Home\n" +
                    "F - Restore near Home\n" +
                    "P - Gate assignments (near gate)\n" +
                    "K - Change nearby house gatherer\n" +
                    "X - Call/dismiss Dragon\n" +
                    "Z - Mount/dismount Dragon\n" +
                    "Space - Take off / ascend on Dragon\n" +
                    "LeftCtrl - Descend on Dragon\n" +
                    "J - Dragon fire while mounted\n" +
                    "I - Inventory",
                    _readoutStyle);
            }

            if (_refusedMessageRemaining > 0f && !string.IsNullOrEmpty(_refusedMessage))
            {
                GUI.Label(
                    new Rect(Screen.width * 0.5f - 170f, Screen.height - 70f, 340f, 28f),
                    _refusedMessage,
                    _readoutStyle);
            }

            if (_victoryMessageRemaining > 0f && !string.IsNullOrEmpty(_victoryMessage))
            {
                GUI.Label(
                    new Rect(Screen.width * 0.5f - 220f, 20f, 440f, 34f),
                    _victoryMessage,
                    _readoutStyle);
            }

            if (_bossDefeatedMessageRemaining > 0f && !string.IsNullOrEmpty(_bossDefeatedMessage))
            {
                GUI.Label(
                    new Rect(Screen.width * 0.5f - 220f, 58f, 440f, 34f),
                    _bossDefeatedMessage,
                    _readoutStyle);
            }

            DrawGateAssignmentPanel();
        }

        private void DrawDayNightStatus()
        {
            if (_dayNightManager == null || _readoutStyle == null)
            {
                return;
            }

            string message;
            Color color;
            if (_dayNightManager.IsNight)
            {
                message = $"Night - Vampires raid until sunrise ({_dayNightManager.TimeUntilDaySeconds:0}s)";
                color = NightColor;
            }
            else if (_dayNightManager.IsWarning)
            {
                message = $"Night falls in {_dayNightManager.WarningRemainingSeconds:0}s - prepare defenses";
                color = NightWarningColor;
            }
            else
            {
                return;
            }

            Color previousColor = GUI.contentColor;
            GUI.contentColor = color;
            GUI.Label(
                new Rect(Screen.width * 0.5f - 250f, 96f, 500f, 24f),
                message,
                _readoutStyle);
            GUI.contentColor = previousColor;
        }

#if UNITY_EDITOR || DEVELOPMENT_BUILD
        private void DrawStartNightButton()
        {
            if (_dayNightManager == null || !_dayNightManager.IsDay || _dayNightManager.IsNight)
            {
                return;
            }

            Rect buttonRect = new Rect(Screen.width - 150f, Screen.height - 44f, 130f, 28f);
            if (GUI.Button(buttonRect, "Start Night"))
            {
                _dayNightManager.StartNight();
            }
        }
#endif

        /// <summary>
        /// The Dragon Flight HUD is only shown while the player is mounted on the Dragon.
        /// </summary>
        public static bool ShouldShowDragonFlightHud(DragonFlightController controller)
        {
            return controller != null && controller.IsMounted;
        }

        private void DrawDragonStatus()
        {
            if (_state == null || !ShouldShowDragonFlightHud(_dragonController))
            {
                return;
            }

            bool captured = _state.IsBossCaptured(BossIds.Dragon);
            bool active = _dragonController.IsActive;
            if (!captured && !active)
            {
                return;
            }

            float energy = Mathf.Clamp01(_dragonController.Energy);
            Color barColor = _dragonController.IsLowEnergy
                ? new Color(0.92f, 0.48f, 0.12f)
                : new Color(0.58f, 0.28f, 0.78f);
            DrawBar(new Rect(320f, 20f, 260f, 24f), "Dragon Flight", energy, 1f, barColor);

            string status;
            if (_dragonController.IsLockedOut)
            {
                status = $"Resting: {_dragonController.LockoutRemaining:0.0}s - climb after recovery";
            }
            else if (_dragonController.IsGliding)
            {
                status = "Forced glide - landing required, fire disabled";
            }
            else if (_dragonController.IsAirborne)
            {
                status = _dragonController.IsLowEnergy
                    ? "LOW ENERGY - land soon (forced glide at 0%)"
                    : $"Flying at {energy * 100f:0}% - Space ascend, LeftCtrl descend";
            }
            else
            {
                switch (_dragonController.Phase)
                {
                    case DragonFlightPhase.Stored:
                        status = "Captured - X to call Dragon";
                        break;
                    case DragonFlightPhase.Called:
                        status = "Called - Z to mount, X to dismiss";
                        break;
                    default:
                        status = "Landed - Z dismount, Space take off";
                        break;
                }

                if (_dragonController.IsLowEnergy)
                {
                    status = $"LOW ENERGY ({energy * 100f:0}%) - grounded recharge";
                }
            }

            GUI.Label(new Rect(320f, 48f, 520f, 22f), status, _readoutStyle);

            if (active)
            {
                string cooldown = _dragonController.CooldownRemaining > 0f
                    ? $"Fire cooldown: {_dragonController.CooldownRemaining:0.0}s"
                    : "J - Fire burst (15% flight energy)";
                GUI.Label(new Rect(320f, 70f, 520f, 22f), cooldown, _readoutStyle);
            }
        }

        private void DrawWallStatus()
        {
            float y = 80f;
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

        private void DrawInventoryPanel()
        {
            if (!_inventoryVisible)
            {
                return;
            }

            var itemLines = new List<string>();
            if (_playerGatherer != null &&
                _playerGatherer.Inventory != null &&
                _playerGatherer.ItemDefinitions != null)
            {
                var shownIds = new HashSet<string>();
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

                    int amount = _playerGatherer.Inventory.GetAmount(definition.Id);
                    string suffix = definition.Id == ItemIds.Berries
                        ? " (1)"
                        : definition.Id == ItemIds.HealingHerb
                            ? " (2)"
                            : "";
                    itemLines.Add($"{definition.DisplayName}{suffix}: {amount}");
                }
            }

            if (itemLines.Count == 0)
            {
                itemLines.Add("None");
            }

            var bossLines = new List<string>();
            if (_state != null && _state.CapturedBossIds != null && bossSpawner != null)
            {
                var shownBossIds = new HashSet<string>();
                for (int i = 0; i < _state.CapturedBossIds.Count; i++)
                {
                    string bossId = _state.CapturedBossIds[i];
                    if (string.IsNullOrWhiteSpace(bossId) ||
                        !shownBossIds.Add(bossId) ||
                        !bossSpawner.TryGetDefinition(bossId, out BossDefinition definition))
                    {
                        continue;
                    }

                    string displayName = string.IsNullOrWhiteSpace(definition.DisplayName)
                        ? definition.Id
                        : definition.DisplayName;
                    bossLines.Add($"- {displayName}");
                }
            }

            if (bossLines.Count == 0)
            {
                bossLines.Add("None");
            }

            const float width = 360f;
            float height = 108f + (itemLines.Count + bossLines.Count) * 22f;
            Rect panel = new Rect(Screen.width * 0.5f - width * 0.5f, 96f, width, height);
            GUI.Box(panel, "Inventory (I to close)");

            float labelX = panel.x + 16f;
            float labelY = panel.y + 30f;
            float labelWidth = width - 32f;
            GUI.Label(new Rect(labelX, labelY, labelWidth, 22f), "Items", _readoutStyle);
            labelY += 22f;
            for (int i = 0; i < itemLines.Count; i++)
            {
                GUI.Label(new Rect(labelX, labelY, labelWidth, 22f), itemLines[i], _readoutStyle);
                labelY += 22f;
            }

            labelY += 10f;
            GUI.Label(new Rect(labelX, labelY, labelWidth, 22f), "Bosses", _readoutStyle);
            labelY += 22f;
            for (int i = 0; i < bossLines.Count; i++)
            {
                GUI.Label(new Rect(labelX, labelY, labelWidth, 22f), bossLines[i], _readoutStyle);
                labelY += 22f;
            }
        }

        private void DrawGatePrompt()
        {
            if (_gateAssignmentManager == null || !_gateAssignmentManager.IsNearGate)
            {
                return;
            }

            string prompt = _gateAssignmentManager.IsPanelOpen
                ? "P - Close gate assignments"
                : "P - Gate assignments";
            GUI.Label(
                new Rect(Screen.width * 0.5f - 180f, Screen.height - 108f, 360f, 24f),
                prompt,
                _readoutStyle);
        }

        private void DrawGateAssignmentPanel()
        {
            if (_gateAssignmentManager == null || !_gateAssignmentManager.IsPanelOpen)
            {
                return;
            }

            IReadOnlyList<NpcData> males = _gateAssignmentManager.Npcs;
            var bosses = new List<BossDefinition>();
            var shownBossIds = new HashSet<string>();
            if (_state != null && _state.CapturedBossIds != null && bossSpawner != null)
            {
                for (int i = 0; i < _state.CapturedBossIds.Count; i++)
                {
                    string bossId = _state.CapturedBossIds[i];
                    if (string.IsNullOrWhiteSpace(bossId) ||
                        !shownBossIds.Add(bossId) ||
                        !bossSpawner.TryGetDefinition(bossId, out BossDefinition definition))
                    {
                        continue;
                    }

                    bosses.Add(definition);
                }
            }

            int maleRows = 0;
            for (int i = 0; i < males.Count; i++)
            {
                if (males[i] != null && !males[i].IsFemale && !string.IsNullOrWhiteSpace(males[i].StableId))
                {
                    maleRows++;
                }
            }

            int bossRows = bosses.Count;
            const float width = 420f;
            float height = 100f + (Mathf.Max(1, maleRows) + Mathf.Max(1, bossRows)) * 28f;
            Rect panel = new Rect(Screen.width * 0.5f - width * 0.5f, 96f, width, height);
            GUI.Box(panel, "Gate Assignments (P to close)");

            float labelX = panel.x + 16f;
            float buttonX = panel.x + width - 122f;
            float rowY = panel.y + 30f;
            float rowWidth = width - 32f;

            GUI.Label(
                new Rect(labelX, rowY, rowWidth, 24f),
                $"Guards: {_gateAssignmentManager.GuardCount}/2",
                _readoutStyle);
            rowY += 26f;

            if (maleRows == 0)
            {
                GUI.Label(new Rect(labelX, rowY, rowWidth, 24f), "No male NPCs", _readoutStyle);
                rowY += 28f;
            }
            else
            {
                for (int i = 0; i < males.Count; i++)
                {
                    NpcData male = males[i];
                    if (male == null || male.IsFemale || string.IsNullOrWhiteSpace(male.StableId))
                    {
                        continue;
                    }

                    string stableId = male.StableId;
                    bool assigned = _gateAssignmentManager.IsGuardAssigned(stableId);
                    GUI.Label(new Rect(labelX, rowY, buttonX - labelX - 8f, 24f), male.Name, _readoutStyle);
                    if (assigned)
                    {
                        if (GUI.Button(new Rect(buttonX, rowY, 106f, 24f), "Remove"))
                        {
                            _gateAssignmentManager.RemoveGuard(stableId);
                        }
                    }
                    else if (_gateAssignmentManager.GuardCount < 2)
                    {
                        if (GUI.Button(new Rect(buttonX, rowY, 106f, 24f), "Assign"))
                        {
                            _gateAssignmentManager.AssignGuard(stableId);
                        }
                    }
                    else
                    {
                        GUI.enabled = false;
                        GUI.Button(new Rect(buttonX, rowY, 106f, 24f), "Full");
                        GUI.enabled = true;
                    }

                    rowY += 28f;
                }
            }

            rowY += 8f;
            string assignedBossId = _gateAssignmentManager.AssignedBossId;
            string assignedBossName = "none";
            if (!string.IsNullOrEmpty(assignedBossId))
            {
                assignedBossName = assignedBossId;
                if (bossSpawner != null &&
                    bossSpawner.TryGetDefinition(assignedBossId, out BossDefinition assignedBoss))
                {
                    assignedBossName = string.IsNullOrWhiteSpace(assignedBoss.DisplayName)
                        ? assignedBoss.Id
                        : assignedBoss.DisplayName;
                }
            }
            GUI.Label(
                new Rect(labelX, rowY, rowWidth, 24f),
                $"Boss: {assignedBossName}",
                _readoutStyle);
            rowY += 26f;

            if (bosses.Count == 0)
            {
                GUI.Label(new Rect(labelX, rowY, rowWidth, 24f), "No captured bosses", _readoutStyle);
            }
            else
            {
                for (int i = 0; i < bosses.Count; i++)
                {
                    BossDefinition boss = bosses[i];
                    string bossId = boss.Id;
                    string displayName = string.IsNullOrWhiteSpace(boss.DisplayName) ? bossId : boss.DisplayName;
                    bool assigned = _gateAssignmentManager.AssignedBossId == bossId;
                    GUI.Label(new Rect(labelX, rowY, buttonX - labelX - 8f, 24f), displayName, _readoutStyle);
                    if (assigned)
                    {
                        if (GUI.Button(new Rect(buttonX, rowY, 106f, 24f), "Remove"))
                        {
                            _gateAssignmentManager.RemoveBoss();
                        }
                    }
                    else if (string.IsNullOrEmpty(_gateAssignmentManager.AssignedBossId))
                    {
                        if (GUI.Button(new Rect(buttonX, rowY, 106f, 24f), "Assign"))
                        {
                            _gateAssignmentManager.AssignBoss(bossId);
                        }
                    }
                    else
                    {
                        GUI.enabled = false;
                        GUI.Button(new Rect(buttonX, rowY, 106f, 24f), "Full");
                        GUI.enabled = true;
                    }

                    rowY += 28f;
                }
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

            if (!_state.IsBossCaptured(BossIds.Dragon))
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

        private bool TryGetNearestNpcHouse(out Vector3 housePosition)
        {
            housePosition = default;
            if (_state == null || _state.NpcHousePositions == null || playerMover == null)
            {
                return false;
            }

            Vector3 playerPosition = playerMover.transform.position;
            float maxDistanceSqr = NpcHousePromptRange * NpcHousePromptRange;
            float bestDistanceSqr = float.PositiveInfinity;
            bool found = false;
            for (int i = 0; i < _state.NpcHousePositions.Count; i++)
            {
                Vector3 candidate = _state.NpcHousePositions[i];
                float deltaX = candidate.x - playerPosition.x;
                float deltaZ = candidate.z - playerPosition.z;
                float distanceSqr = deltaX * deltaX + deltaZ * deltaZ;
                if (distanceSqr <= maxDistanceSqr && distanceSqr < bestDistanceSqr)
                {
                    bestDistanceSqr = distanceSqr;
                    housePosition = candidate;
                    found = true;
                }
            }

            return found;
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
