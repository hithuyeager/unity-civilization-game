using System;
using System.Collections.Generic;
using System.IO;
using System.Security;
using System.Text;
using Civilization.Building;
using Civilization.Monsters;
using Civilization.Player;
using Civilization.World;
using UnityEngine;
#if UNITY_EDITOR
using UnityEditor;
#endif

namespace Civilization.Core
{
    [DefaultExecutionOrder(-1000)]
    public sealed class GameSaveManager : MonoBehaviour
    {
        internal const int CurrentSchemaVersion = 2;
        internal const int MinimumSupportedSchemaVersion = 1;
        private const float AutosaveIntervalSeconds = 60f;
        private const string SaveFileName = "civilization-save.json";

        [Serializable]
        private sealed class SaveDocument
        {
            public int SchemaVersion;
            public SavedGameState State = new();
        }

        [Serializable]
        private sealed class SavedGameState
        {
            public ulong OwnerId;
            public Vector3 Position;
            public float Health = 100f;
            public float MaxHealth = 100f;
            public float Energy = 100f;
            public float MaxEnergy = 100f;
            public List<InventoryStack> Inventory = new();
            public List<HexCoord> OwnedHexes = new();
            public Vector3 HomePosition;
            public bool HasHome;
            public bool HasStable;
            public Vector3 StablePosition;
            public List<MonsterData> OwnedHorses = new();
            public List<string> CapturedBossIds = new();
            public List<BossRespawnEntry> BossRespawns = new();
            public int Currency;
            public int ClanLevel = 1;
            public List<Vector3> NpcHousePositions = new();
            public List<NpcIdentityRecord> NpcIdentities = new();
            public List<NpcHouseGatherPreference> NpcHouseGatherPreferences = new();
            public List<WallDamageEntry> WallDamage = new();
            public bool HasGate;
            public HexCoord GateHex;
            public int GateEdgeIndex;
            public List<string> GateGuardNpcIds = new();
            public string GateBossId = "";
        }

        internal enum SaveReadResult
        {
            Missing,
            Loaded,
            Invalid,
            Unavailable
        }

        private ThirdPersonLandMover _playerMover;
        private DragonFlightController _dragonFlightController;
        private PlayerGatherer _playerGatherer;
        private HexGridManager _gridManager;
        private BuildManager _buildManager;
        private LandPurchaseManager _landPurchaseManager;
        private BossSpawner _bossSpawner;
        private GateAssignmentManager _gateAssignmentManager;
        private GameState _pendingState;
        private int _pendingSchemaVersion;
        private float _autosaveTimer;
        private bool _hasPendingSave;
        private bool _sceneReady;
        private bool _saveBlocked;
        private bool _saveFailureReported;
        private bool _stateNeedsSaveAfterRestore;

        /// <summary>
        /// Raised after a save or new game has finished rebuilding runtime world objects.
        /// </summary>
        public event Action WorldRestored;

        /// <summary>
        /// Gets the persistent save file path.
        /// </summary>
        public string SaveFilePath => GetPersistentSavePath();

        private void Awake()
        {
            _playerMover = GetComponent<ThirdPersonLandMover>();
            _dragonFlightController = GetComponent<DragonFlightController>();
            _playerGatherer = GetComponent<PlayerGatherer>();
            if (_playerMover == null || _playerGatherer == null)
            {
                Debug.LogError("GameSaveManager requires ThirdPersonLandMover and PlayerGatherer components.", this);
                enabled = false;
                return;
            }

            SaveReadResult result = ReadSave(out _pendingState, out _pendingSchemaVersion);
            _hasPendingSave = result == SaveReadResult.Loaded;
        }

        private void Start()
        {
            if (!CacheWorldReferences())
            {
                enabled = false;
                return;
            }

            _sceneReady = true;
            if (!_hasPendingSave)
            {
                ResetNewGameState();
                ResetWorld();
                return;
            }

            if (_pendingSchemaVersion == 1)
            {
                TryBackupSave("v1");
            }

            if (!ValidateWorldState(_pendingState))
            {
                BackupInvalidSave("saved hex coordinates are not present in the current grid");
                ResetNewGameState();
                ResetWorld();
                _pendingState = null;
                _hasPendingSave = false;
                return;
            }

            ApplyState(_pendingState);
            _pendingState = null;
            _hasPendingSave = false;
            RestoreWorld();
        }

        private void Update()
        {
            _autosaveTimer += Time.unscaledDeltaTime;
            if (_autosaveTimer >= AutosaveIntervalSeconds)
            {
                _autosaveTimer = 0f;
                SaveNow();
            }
        }

        private void OnApplicationQuit()
        {
            if (_sceneReady)
            {
                SaveNow();
            }
        }

        /// <summary>
        /// Saves the current game state to persistent storage.
        /// </summary>
        public bool SaveNow()
        {
            if (_saveBlocked)
            {
                if (!_saveFailureReported)
                {
                    Debug.LogError("Saving is disabled because an invalid save could not be backed up.", this);
                    _saveFailureReported = true;
                }

                return false;
            }

            if (_playerMover == null || _playerMover.State == null)
            {
                Debug.LogError("Cannot save without the player's GameState.", this);
                return false;
            }

            GameState state = _playerMover.State;
            state.EnsureInitialized();
            state.Position = _playerMover.transform.position;

            string json;
            try
            {
                json = SerializeStateToJson(state);
            }
            catch (ArgumentException exception)
            {
                Debug.LogError($"Could not serialize the game save: {exception.Message}", this);
                return false;
            }
            catch (UnityException exception)
            {
                Debug.LogError($"Could not serialize the game save: {exception.Message}", this);
                return false;
            }

            return WriteAtomically(json);
        }

        /// <summary>
        /// Loads a save and rebuilds the persisted world state. Missing or invalid saves reset to a new game.
        /// </summary>
        public bool LoadGame()
        {
            if (!_sceneReady)
            {
                Debug.LogError("Cannot load until the game scene has initialized.", this);
                return false;
            }

            SaveReadResult result = ReadSave(out GameState loadedState, out int schemaVersion);
            if (result == SaveReadResult.Loaded && schemaVersion == 1)
            {
                TryBackupSave("v1");
            }

            if (result == SaveReadResult.Loaded && ValidateWorldState(loadedState))
            {
                ApplyState(loadedState);
                RestoreWorld();
                return true;
            }

            if (result == SaveReadResult.Loaded)
            {
                BackupInvalidSave("saved hex coordinates are not present in the current grid");
            }

            ResetNewGameState();
            ResetWorld();
            return false;
        }

        private bool CacheWorldReferences()
        {
            _gridManager = FindAnyObjectByType<HexGridManager>();
            _buildManager = _playerMover.GetComponent<BuildManager>();
            _landPurchaseManager = FindAnyObjectByType<LandPurchaseManager>();
            _bossSpawner = FindAnyObjectByType<BossSpawner>();
            _gateAssignmentManager = _playerMover.GetComponent<GateAssignmentManager>();

            if (_gridManager == null)
            {
                Debug.LogError("GameSaveManager requires a HexGridManager in the scene.", this);
            }

            if (_buildManager == null)
            {
                Debug.LogError("GameSaveManager requires a BuildManager on the player.", this);
            }

            if (_landPurchaseManager == null)
            {
                Debug.LogError("GameSaveManager requires a LandPurchaseManager in the scene.", this);
            }

            if (_bossSpawner == null)
            {
                Debug.LogError("GameSaveManager requires a BossSpawner in the scene.", this);
            }

            if (_gateAssignmentManager == null)
            {
                Debug.LogError("GameSaveManager requires a GateAssignmentManager on the player.", this);
            }

            return _gridManager != null &&
                   _buildManager != null &&
                   _landPurchaseManager != null &&
                   _bossSpawner != null &&
                   _gateAssignmentManager != null;
        }

        private SaveReadResult ReadSave(out GameState loadedState, out int schemaVersion)
        {
            loadedState = null;
            schemaVersion = 0;
            _stateNeedsSaveAfterRestore = false;
            IReadOnlyList<ItemDefinition> itemDefinitions =
                _playerGatherer != null ? _playerGatherer.ItemDefinitions : null;
            SaveReadResult result = ReadSaveFile(
                GetPersistentSavePath(),
                itemDefinitions,
                out loadedState,
                out schemaVersion,
                out bool assignmentsNeedSave,
                out string failureReason,
                out bool definitionsUnavailable);

            if (definitionsUnavailable)
            {
                Debug.LogError("GameSaveManager cannot validate inventory without configured ItemDefinitions.", this);
                _saveBlocked = true;
            }

            if (result == SaveReadResult.Unavailable)
            {
                _saveBlocked = true;
                return result;
            }

            if (result == SaveReadResult.Invalid)
            {
                BackupInvalidSave(failureReason ?? "save data is invalid");
                return result;
            }

            if (result == SaveReadResult.Loaded)
            {
                _stateNeedsSaveAfterRestore = assignmentsNeedSave;
            }

            return result;
        }

        /// <summary>
        /// Serializes a game state into the persistent save document JSON format.
        /// </summary>
        internal static string SerializeStateToJson(GameState state, int schemaVersion = CurrentSchemaVersion)
        {
            if (state == null)
            {
                throw new ArgumentNullException(nameof(state));
            }

            state.EnsureInitialized();
            return JsonUtility.ToJson(new SaveDocument
            {
                SchemaVersion = schemaVersion,
                State = CreateSavedState(state)
            }, true);
        }

        /// <summary>
        /// Parses and validates a save document from JSON without touching disk or scene state.
        /// </summary>
        internal static SaveReadResult ParseSaveJson(
            string json,
            IReadOnlyList<ItemDefinition> itemDefinitions,
            out GameState loadedState,
            out int schemaVersion,
            out bool assignmentsNeedSave,
            out string failureReason,
            out bool definitionsUnavailable)
        {
            loadedState = null;
            schemaVersion = 0;
            assignmentsNeedSave = false;
            failureReason = null;
            definitionsUnavailable = false;

            var document = new SaveDocument();
            try
            {
                JsonUtility.FromJsonOverwrite(json ?? string.Empty, document);
            }
            catch (ArgumentException exception)
            {
                failureReason = $"JSON could not be parsed: {exception.Message}";
                return SaveReadResult.Invalid;
            }
            catch (UnityException exception)
            {
                failureReason = $"JSON could not be parsed: {exception.Message}";
                return SaveReadResult.Invalid;
            }

            if (!ContainsJsonProperty(json, "State") ||
                IsJsonPropertyNull(json, "State") ||
                document.State == null)
            {
                failureReason = "JSON did not contain a game state";
                return SaveReadResult.Invalid;
            }

            if (document.SchemaVersion < MinimumSupportedSchemaVersion ||
                document.SchemaVersion > CurrentSchemaVersion)
            {
                failureReason = $"unsupported schema version {document.SchemaVersion}";
                return SaveReadResult.Invalid;
            }

            schemaVersion = document.SchemaVersion;

            if (!TryCreateGameState(document.State, out loadedState))
            {
                loadedState = null;
                failureReason = "save data is missing required or valid GameState fields";
                return SaveReadResult.Invalid;
            }

            if (itemDefinitions == null)
            {
                loadedState = null;
                definitionsUnavailable = true;
                failureReason = "cannot validate inventory without configured ItemDefinitions";
                return SaveReadResult.Invalid;
            }

            if (!ValidateGameState(loadedState, itemDefinitions))
            {
                loadedState = null;
                failureReason = "save data is missing required or valid GameState fields";
                return SaveReadResult.Invalid;
            }

            assignmentsNeedSave = SavedAssignmentsNeedSave(document.State, loadedState);
            return SaveReadResult.Loaded;
        }

        /// <summary>
        /// Reads, parses, and validates a save document file without touching scene state.
        /// </summary>
        internal static SaveReadResult ReadSaveFile(
            string path,
            IReadOnlyList<ItemDefinition> itemDefinitions,
            out GameState loadedState,
            out int schemaVersion,
            out bool assignmentsNeedSave,
            out string failureReason,
            out bool definitionsUnavailable)
        {
            loadedState = null;
            schemaVersion = 0;
            assignmentsNeedSave = false;
            failureReason = null;
            definitionsUnavailable = false;
            string json;

            try
            {
                using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
                using (var reader = new StreamReader(stream, Encoding.UTF8, true))
                {
                    json = reader.ReadToEnd();
                }
            }
            catch (FileNotFoundException)
            {
                return SaveReadResult.Missing;
            }
            catch (DirectoryNotFoundException)
            {
                return SaveReadResult.Missing;
            }
            catch (IOException exception)
            {
                failureReason = exception.Message;
                Debug.LogError($"Could not read the game save: {exception.Message}");
                return SaveReadResult.Unavailable;
            }
            catch (UnauthorizedAccessException exception)
            {
                failureReason = exception.Message;
                Debug.LogError($"Could not read the game save: {exception.Message}");
                return SaveReadResult.Unavailable;
            }
            catch (SecurityException exception)
            {
                failureReason = exception.Message;
                Debug.LogError($"Could not read the game save: {exception.Message}");
                return SaveReadResult.Unavailable;
            }

            return ParseSaveJson(
                json,
                itemDefinitions,
                out loadedState,
                out schemaVersion,
                out assignmentsNeedSave,
                out failureReason,
                out definitionsUnavailable);
        }

        private static bool ContainsJsonProperty(string json, string propertyName)
        {
            return !string.IsNullOrEmpty(json) &&
                   json.IndexOf($"\"{propertyName}\"", StringComparison.Ordinal) >= 0;
        }

        private static bool IsJsonPropertyNull(string json, string propertyName)
        {
            if (string.IsNullOrEmpty(json))
            {
                return false;
            }

            string token = $"\"{propertyName}\"";
            int searchFrom = 0;
            while (searchFrom < json.Length)
            {
                int propertyIndex = json.IndexOf(token, searchFrom, StringComparison.Ordinal);
                if (propertyIndex < 0)
                {
                    return false;
                }

                int cursor = propertyIndex + token.Length;
                while (cursor < json.Length && char.IsWhiteSpace(json[cursor]))
                {
                    cursor++;
                }

                if (cursor < json.Length && json[cursor] == ':')
                {
                    cursor++;
                    while (cursor < json.Length && char.IsWhiteSpace(json[cursor]))
                    {
                        cursor++;
                    }

                    return string.CompareOrdinal(json, cursor, "null", 0, 4) == 0;
                }

                searchFrom = propertyIndex + token.Length;
            }

            return false;
        }

        private static bool SavedAssignmentsNeedSave(SavedGameState saved, GameState state)
        {
            if ((saved.GateBossId ?? "") != state.GateBossId)
            {
                return true;
            }

            int savedGuardCount = saved.GateGuardNpcIds != null ? saved.GateGuardNpcIds.Count : 0;
            if (savedGuardCount != state.GateGuardNpcIds.Count)
            {
                return true;
            }

            for (int i = 0; i < savedGuardCount; i++)
            {
                if ((saved.GateGuardNpcIds[i] ?? "") != state.GateGuardNpcIds[i])
                {
                    return true;
                }
            }

            int savedIdentityCount = saved.NpcIdentities != null ? saved.NpcIdentities.Count : 0;
            if (savedIdentityCount != state.NpcIdentities.Count)
            {
                return true;
            }

            for (int i = 0; i < savedIdentityCount; i++)
            {
                NpcIdentityRecord savedIdentity = saved.NpcIdentities[i];
                NpcIdentityRecord loadedIdentity = state.NpcIdentities[i];
                if (savedIdentity == null ||
                    (savedIdentity.StableId ?? "") != loadedIdentity.StableId ||
                    savedIdentity.HousePosition != loadedIdentity.HousePosition)
                {
                    return true;
                }
            }

            int savedPreferenceCount = saved.NpcHouseGatherPreferences != null
                ? saved.NpcHouseGatherPreferences.Count
                : 0;
            if (savedPreferenceCount != state.NpcHouseGatherPreferences.Count)
            {
                return true;
            }

            for (int i = 0; i < savedPreferenceCount; i++)
            {
                NpcHouseGatherPreference savedPreference = saved.NpcHouseGatherPreferences[i];
                NpcHouseGatherPreference loadedPreference = state.NpcHouseGatherPreferences[i];
                if (savedPreference == null ||
                    savedPreference.HousePosition != loadedPreference.HousePosition ||
                    (savedPreference.ItemId ?? "") != loadedPreference.ItemId)
                {
                    return true;
                }
            }

            return false;
        }

        private static SavedGameState CreateSavedState(GameState state)
        {
            return new SavedGameState
            {
                OwnerId = state.OwnerId,
                Position = state.Position,
                Health = state.Health,
                MaxHealth = state.MaxHealth,
                Energy = state.Energy,
                MaxEnergy = state.MaxEnergy,
                Inventory = state.Inventory,
                OwnedHexes = state.OwnedHexes,
                HomePosition = state.HomePosition,
                HasHome = state.HasHome,
                HasStable = state.HasStable,
                StablePosition = state.StablePosition,
                OwnedHorses = CloneOwnedHorses(state.OwnedHorses),
                CapturedBossIds = state.CapturedBossIds != null
                    ? new List<string>(state.CapturedBossIds)
                    : new List<string>(),
                BossRespawns = CloneBossRespawns(state.BossRespawns),
                Currency = state.Currency,
                ClanLevel = Mathf.Clamp(state.ClanLevel, 1, 3),
                NpcHousePositions = state.NpcHousePositions != null
                    ? new List<Vector3>(state.NpcHousePositions)
                    : new List<Vector3>(),
                NpcIdentities = CloneNpcIdentities(state.NpcIdentities),
                NpcHouseGatherPreferences = CloneNpcHouseGatherPreferences(state.NpcHouseGatherPreferences),
                WallDamage = state.WallDamage != null
                    ? new List<WallDamageEntry>(state.WallDamage)
                    : new List<WallDamageEntry>(),
                HasGate = state.HasGate,
                GateHex = state.GateHex,
                GateEdgeIndex = state.GateEdgeIndex,
                GateGuardNpcIds = state.GateGuardNpcIds != null
                    ? new List<string>(state.GateGuardNpcIds)
                    : new List<string>(),
                GateBossId = state.GateBossId ?? ""
            };
        }

        private static bool TryCreateGameState(SavedGameState savedState, out GameState state)
        {
            state = null;
            if (savedState == null ||
                !IsValidMaximum(savedState.MaxHealth) ||
                !IsValidMaximum(savedState.MaxEnergy) ||
                !IsFinite(savedState.Health) ||
                !IsFinite(savedState.Energy))
            {
                return false;
            }

            state = new GameState
            {
                OwnerId = savedState.OwnerId,
                Position = savedState.Position,
                Inventory = savedState.Inventory,
                OwnedHexes = savedState.OwnedHexes,
                HomePosition = savedState.HomePosition,
                HasHome = savedState.HasHome,
                HasStable = savedState.HasStable,
                StablePosition = savedState.StablePosition,
                OwnedHorses = CloneOwnedHorses(savedState.OwnedHorses),
                CapturedBossIds = savedState.CapturedBossIds != null
                    ? new List<string>(savedState.CapturedBossIds)
                    : new List<string>(),
                BossRespawns = CloneBossRespawns(savedState.BossRespawns),
                Currency = savedState.Currency,
                ClanLevel = savedState.ClanLevel >= 1 ? Mathf.Clamp(savedState.ClanLevel, 1, 3) : 1,
                NpcHousePositions = savedState.NpcHousePositions != null
                    ? new List<Vector3>(savedState.NpcHousePositions)
                    : new List<Vector3>(),
                NpcIdentities = CloneNpcIdentities(savedState.NpcIdentities),
                NpcHouseGatherPreferences = CloneNpcHouseGatherPreferences(savedState.NpcHouseGatherPreferences),
                WallDamage = savedState.WallDamage != null
                    ? new List<WallDamageEntry>(savedState.WallDamage)
                    : new List<WallDamageEntry>(),
                HasGate = savedState.HasGate,
                GateHex = savedState.GateHex,
                GateEdgeIndex = savedState.GateEdgeIndex,
                GateGuardNpcIds = savedState.GateGuardNpcIds != null
                    ? new List<string>(savedState.GateGuardNpcIds)
                    : new List<string>(),
                GateBossId = savedState.GateBossId ?? ""
            };
            state.EnsureInitialized();
            state.SetMaxHealth(savedState.MaxHealth);
            state.SetMaxEnergy(savedState.MaxEnergy);
            state.SetHealth(savedState.Health);
            state.SetEnergy(savedState.Energy);
            return true;
        }

        private bool ValidateGameState(GameState state)
        {
            if (_playerGatherer == null || _playerGatherer.ItemDefinitions == null)
            {
                Debug.LogError("GameSaveManager cannot validate inventory without configured ItemDefinitions.", this);
                _saveBlocked = true;
                return false;
            }

            return ValidateGameState(state, _playerGatherer.ItemDefinitions);
        }

        internal static bool ValidateGameState(
            GameState state,
            IReadOnlyList<ItemDefinition> itemDefinitions)
        {
            if (state == null ||
                state.Inventory == null ||
                state.OwnedHexes == null ||
                state.NpcHousePositions == null ||
                state.NpcIdentities == null ||
                state.OwnedHorses == null ||
                state.CapturedBossIds == null ||
                state.BossRespawns == null ||
                state.WallDamage == null ||
                state.GateGuardNpcIds == null ||
                state.GateBossId == null ||
                !IsFinite(state.Position) ||
                !IsFinite(state.HomePosition))
            {
                return false;
            }

            if (state.ClanLevel < 1 || state.ClanLevel > 3)
            {
                return false;
            }

            for (int i = 0; i < state.WallDamage.Count; i++)
            {
                WallDamageEntry entry = state.WallDamage[i];
                if (entry.EdgeIndex < 0 ||
                    entry.EdgeIndex >= 6 ||
                    !IsFinite(entry.Hp) ||
                    entry.Hp < 0f)
                {
                    return false;
                }
            }

            var uniqueHousePositions = new HashSet<Vector3>();
            foreach (Vector3 housePosition in state.NpcHousePositions)
            {
                if (!IsFinite(housePosition) ||
                    !uniqueHousePositions.Add(housePosition) ||
                    uniqueHousePositions.Count > state.ClanLevel)
                {
                    return false;
                }
            }

            var uniqueNpcIds = new HashSet<string>(StringComparer.Ordinal);
            var uniqueNpcHouses = new HashSet<Vector3>();
            foreach (NpcIdentityRecord identity in state.NpcIdentities)
            {
                if (identity == null ||
                    string.IsNullOrWhiteSpace(identity.StableId) ||
                    !uniqueNpcIds.Add(identity.StableId) ||
                    !IsFinite(identity.HousePosition) ||
                    !uniqueNpcHouses.Add(identity.HousePosition))
                {
                    return false;
                }
            }

            if (state.GateGuardNpcIds.Count > 2)
            {
                return false;
            }

            var uniqueGuardIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (string guardId in state.GateGuardNpcIds)
            {
                if (string.IsNullOrWhiteSpace(guardId) ||
                    !uniqueGuardIds.Add(guardId) ||
                    !uniqueNpcIds.Contains(guardId))
                {
                    return false;
                }
            }

            if (!string.IsNullOrEmpty(state.GateBossId) &&
                !state.IsBossCaptured(state.GateBossId))
            {
                return false;
            }

            // Owned horses are intentionally not capped here; over-limit captures must survive loading.
            var uniqueHorseIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (MonsterData horse in state.OwnedHorses)
            {
                if (horse == null ||
                    horse.Species != MonsterSpecies.Horse ||
                    string.IsNullOrWhiteSpace(horse.Id) ||
                    !uniqueHorseIds.Add(horse.Id) ||
                    !horse.IsCaptured ||
                    !IsFinite(horse.CurrentHp) ||
                    !IsFinite(horse.MaxHp) ||
                    horse.MaxHp <= 0f ||
                    horse.CurrentHp <= 0f ||
                    horse.CurrentHp > horse.MaxHp ||
                    !IsFinite(horse.Position))
                {
                    return false;
                }
            }

            var uniqueCapturedBossIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (string bossId in state.CapturedBossIds)
            {
                if (string.IsNullOrWhiteSpace(bossId) || !uniqueCapturedBossIds.Add(bossId))
                {
                    return false;
                }
            }

            var uniqueRespawningBossIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (BossRespawnEntry entry in state.BossRespawns)
            {
                if (entry == null ||
                    string.IsNullOrWhiteSpace(entry.BossId) ||
                    uniqueCapturedBossIds.Contains(entry.BossId) ||
                    !uniqueRespawningBossIds.Add(entry.BossId) ||
                    !IsFinite(entry.RemainingSeconds) ||
                    entry.RemainingSeconds < 0f)
                {
                    return false;
                }
            }

            if (itemDefinitions == null)
            {
                return false;
            }

            try
            {
                _ = new PlayerInventory(state.Inventory, itemDefinitions);
            }
            catch (ArgumentException)
            {
                return false;
            }

            var uniqueHexes = new HashSet<HexCoord>();
            foreach (HexCoord coord in state.OwnedHexes)
            {
                if (!uniqueHexes.Add(coord))
                {
                    return false;
                }
            }

            return true;
        }

        private bool ValidateWorldState(GameState state)
        {
            if (!ValidateGameState(state))
            {
                return false;
            }

            foreach (HexCoord coord in state.OwnedHexes)
            {
                if (!_gridManager.Tiles.ContainsKey(coord))
                {
                    return false;
                }
            }

            if (state.HasHome)
            {
                HexCoord homeHex = _gridManager.WorldToHex(state.HomePosition);
                if (!_gridManager.Tiles.ContainsKey(homeHex) || !state.OwnedHexes.Contains(homeHex))
                {
                    return false;
                }
            }

            if (state.HasStable)
            {
                HexCoord stableHex = _gridManager.WorldToHex(state.StablePosition);
                if (!_gridManager.Tiles.ContainsKey(stableHex) || !state.OwnedHexes.Contains(stableHex))
                {
                    return false;
                }
            }

            foreach (Vector3 housePosition in state.NpcHousePositions)
            {
                HexCoord houseHex = _gridManager.WorldToHex(housePosition);
                if (!_gridManager.Tiles.ContainsKey(houseHex) ||
                    !state.OwnedHexes.Contains(houseHex))
                {
                    return false;
                }
            }

            return true;
        }

        private bool BackupInvalidSave(string reason)
        {
            string savePath = GetPersistentSavePath();
            string backupPath = savePath + ".corrupt-" +
                                DateTime.UtcNow.ToString("yyyyMMddTHHmmssfffZ") + "-" +
                                Guid.NewGuid().ToString("N") + ".bak";

            try
            {
                File.Copy(savePath, backupPath, false);
            }
            catch (IOException exception)
            {
                Debug.LogError($"Could not preserve the invalid save: {exception.Message}", this);
                _saveBlocked = true;
                return false;
            }
            catch (UnauthorizedAccessException exception)
            {
                Debug.LogError($"Could not preserve the invalid save: {exception.Message}", this);
                _saveBlocked = true;
                return false;
            }
            catch (SecurityException exception)
            {
                Debug.LogError($"Could not preserve the invalid save: {exception.Message}", this);
                _saveBlocked = true;
                return false;
            }

            Debug.LogWarning($"Invalid save backed up to '{backupPath}': {reason}. Starting a new game.", this);
            return true;
        }

        private bool TryBackupSave(string tag)
        {
            string savePath = GetPersistentSavePath();
            string backupPath = savePath + "." + tag + "-" +
                                DateTime.UtcNow.ToString("yyyyMMddTHHmmssfffZ") + "-" +
                                Guid.NewGuid().ToString("N") + ".bak";
            try
            {
                File.Copy(savePath, backupPath, false);
                Debug.Log($"Backed up the {tag} save to '{backupPath}' before loading it with schema {CurrentSchemaVersion}.", this);
                return true;
            }
            catch (IOException exception)
            {
                Debug.LogError($"Could not back up the {tag} save: {exception.Message}", this);
                _saveBlocked = true;
                return false;
            }
            catch (UnauthorizedAccessException exception)
            {
                Debug.LogError($"Could not back up the {tag} save: {exception.Message}", this);
                _saveBlocked = true;
                return false;
            }
            catch (SecurityException exception)
            {
                Debug.LogError($"Could not back up the {tag} save: {exception.Message}", this);
                _saveBlocked = true;
                return false;
            }
        }

        private bool WriteAtomically(string json)
        {
            string savePath = GetPersistentSavePath();
            string temporaryPath = savePath + ".tmp";

            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(savePath));
                File.WriteAllText(temporaryPath, json, new UTF8Encoding(false));
                if (File.Exists(savePath))
                {
                    File.Replace(temporaryPath, savePath, null);
                }
                else
                {
                    File.Move(temporaryPath, savePath);
                }

                return true;
            }
            catch (IOException exception)
            {
                Debug.LogError($"Could not atomically write the game save: {exception.Message}", this);
                return false;
            }
            catch (UnauthorizedAccessException exception)
            {
                Debug.LogError($"Could not atomically write the game save: {exception.Message}", this);
                return false;
            }
            catch (ArgumentException exception)
            {
                Debug.LogError($"Could not atomically write the game save: {exception.Message}", this);
                return false;
            }
            catch (NotSupportedException exception)
            {
                Debug.LogError($"Could not atomically write the game save: {exception.Message}", this);
                return false;
            }
            catch (SecurityException exception)
            {
                Debug.LogError($"Could not atomically write the game save: {exception.Message}", this);
                return false;
            }
        }

        private void ApplyState(GameState loadedState)
        {
            _playerMover.DismountHorse();
            GameState state = _playerMover.State;
            state.EnsureInitialized();
            state.OwnerId = loadedState.OwnerId;
            state.Position = loadedState.Position;
            state.Inventory.Clear();
            foreach (InventoryStack stack in loadedState.Inventory)
            {
                state.Inventory.Add(new InventoryStack
                {
                    ItemId = stack.ItemId,
                    Amount = stack.Amount
                });
            }

            state.OwnedHexes.Clear();
            state.OwnedHexes.AddRange(loadedState.OwnedHexes);
            state.HomePosition = loadedState.HomePosition;
            state.HasHome = loadedState.HasHome;
            state.HasStable = loadedState.HasStable;
            state.StablePosition = loadedState.StablePosition;
            state.OwnedHorses.Clear();
            state.OwnedHorses.AddRange(CloneOwnedHorses(loadedState.OwnedHorses));
            state.CapturedBossIds.Clear();
            state.CapturedBossIds.AddRange(loadedState.CapturedBossIds);
            state.BossRespawns.Clear();
            state.BossRespawns.AddRange(CloneBossRespawns(loadedState.BossRespawns));
            state.Currency = loadedState.Currency;
            state.ClanLevel = Mathf.Clamp(loadedState.ClanLevel, 1, 3);
            state.NpcHousePositions.Clear();
            state.NpcHousePositions.AddRange(loadedState.NpcHousePositions);
            state.NpcIdentities.Clear();
            state.NpcIdentities.AddRange(CloneNpcIdentities(loadedState.NpcIdentities));
            state.NpcHouseGatherPreferences.Clear();
            state.NpcHouseGatherPreferences.AddRange(
                CloneNpcHouseGatherPreferences(loadedState.NpcHouseGatherPreferences));
            state.WallDamage.Clear();
            state.WallDamage.AddRange(loadedState.WallDamage);
            state.HasGate = loadedState.HasGate;
            state.GateHex = loadedState.GateHex;
            state.GateEdgeIndex = loadedState.GateEdgeIndex;
            state.GateGuardNpcIds.Clear();
            state.GateGuardNpcIds.AddRange(loadedState.GateGuardNpcIds);
            state.GateBossId = loadedState.GateBossId ?? "";
            state.SetMaxHealth(loadedState.MaxHealth);
            state.SetMaxEnergy(loadedState.MaxEnergy);
            state.SetEnergy(loadedState.Energy);
            state.SetHealth(loadedState.Health);
            _playerMover.transform.position = state.Position;
            _dragonFlightController?.ResetForLoad();
        }

        private void ResetNewGameState()
        {
            _playerMover.DismountHorse();
            GameState state = _playerMover.State;
            state.EnsureInitialized();
            state.Inventory.Clear();
            state.OwnedHexes.Clear();
            state.Position = _playerMover.transform.position;
            state.HomePosition = Vector3.zero;
            state.HasHome = false;
            state.HasStable = false;
            state.StablePosition = Vector3.zero;
            state.OwnedHorses.Clear();
            state.CapturedBossIds.Clear();
            state.BossRespawns.Clear();
            state.SetHealth(state.MaxHealth);
            state.SetEnergy(state.MaxEnergy);
            state.Currency = 0;
            state.ClanLevel = 1;
            state.NpcHousePositions.Clear();
            state.NpcIdentities.Clear();
            state.NpcHouseGatherPreferences.Clear();
            state.WallDamage.Clear();
            state.HasGate = false;
            state.GateHex = default;
            state.GateEdgeIndex = 0;
            state.GateGuardNpcIds.Clear();
            state.GateBossId = "";
            _dragonFlightController?.ResetForLoad();
        }

        private void RestoreWorld()
        {
            GameState state = _playerMover.State;
            bool loadedStateNeedsSave = _stateNeedsSaveAfterRestore;
            _stateNeedsSaveAfterRestore = false;
            if (!_landPurchaseManager.RestoreFromState(state))
            {
                Debug.LogError("Could not restore owned land from the save.", this);
                return;
            }

            _buildManager.RestoreHomeFromState(state);
            bool npcIdentitiesChanged = _buildManager.RestoreNpcHousesFromState(state);
            _buildManager.RestoreStableFromState(state);
            _bossSpawner.RestoreBossState(state);
            bool gateAssignmentsChanged = _gateAssignmentManager.RestoreFromState(state);
            if (loadedStateNeedsSave || npcIdentitiesChanged || gateAssignmentsChanged)
            {
                SaveNow();
            }

            WorldRestored?.Invoke();
        }

        private void ResetWorld()
        {
            _stateNeedsSaveAfterRestore = false;
            _gridManager.GenerateGrid();
            GameState state = _playerMover.State;
            state.OwnedHexes.Clear();
            foreach (KeyValuePair<HexCoord, HexTileData> entry in _gridManager.Tiles)
            {
                if (entry.Value.IsOwned)
                {
                    state.OwnedHexes.Add(entry.Key);
                }
            }

            _landPurchaseManager.RestoreFromState(state);
            _buildManager.RestoreHomeFromState(state);
            _buildManager.RestoreNpcHousesFromState(state);
            _buildManager.RestoreStableFromState(state);
            _bossSpawner.RestoreBossState(state);
            _gateAssignmentManager.RestoreFromState(state);
            WorldRestored?.Invoke();
        }

        private static List<BossRespawnEntry> CloneBossRespawns(List<BossRespawnEntry> respawns)
        {
            var copy = new List<BossRespawnEntry>();
            if (respawns == null)
            {
                return copy;
            }

            for (int i = 0; i < respawns.Count; i++)
            {
                BossRespawnEntry entry = respawns[i];
                if (entry == null)
                {
                    copy.Add(null);
                    continue;
                }

                copy.Add(new BossRespawnEntry
                {
                    BossId = entry.BossId,
                    RemainingSeconds = entry.RemainingSeconds
                });
            }

            return copy;
        }

        private static List<NpcIdentityRecord> CloneNpcIdentities(List<NpcIdentityRecord> identities)
        {
            var copy = new List<NpcIdentityRecord>();
            if (identities == null)
            {
                return copy;
            }

            for (int i = 0; i < identities.Count; i++)
            {
                NpcIdentityRecord identity = identities[i];
                if (identity == null)
                {
                    continue;
                }

                copy.Add(new NpcIdentityRecord
                {
                    StableId = identity.StableId,
                    HousePosition = identity.HousePosition
                });
            }

            return copy;
        }

        private static List<NpcHouseGatherPreference> CloneNpcHouseGatherPreferences(
            List<NpcHouseGatherPreference> preferences)
        {
            var copy = new List<NpcHouseGatherPreference>();
            if (preferences == null)
            {
                return copy;
            }

            for (int i = 0; i < preferences.Count; i++)
            {
                NpcHouseGatherPreference preference = preferences[i];
                if (preference == null)
                {
                    continue;
                }

                copy.Add(new NpcHouseGatherPreference
                {
                    HousePosition = preference.HousePosition,
                    ItemId = preference.ItemId
                });
            }

            return copy;
        }

        private static List<MonsterData> CloneOwnedHorses(List<MonsterData> horses)
        {
            var copy = new List<MonsterData>();
            if (horses == null)
            {
                return copy;
            }

            for (int i = 0; i < horses.Count; i++)
            {
                MonsterData horse = horses[i];
                if (horse == null)
                {
                    copy.Add(null);
                    continue;
                }

                copy.Add(new MonsterData
                {
                    Id = horse.Id,
                    Species = horse.Species,
                    CurrentHp = horse.CurrentHp,
                    MaxHp = horse.MaxHp,
                    Position = horse.Position,
                    IsCaptured = horse.IsCaptured
                });
            }

            return copy;
        }

        private static bool IsFinite(Vector3 value)
        {
            return IsFinite(value.x) && IsFinite(value.y) && IsFinite(value.z);
        }

        private static bool IsFinite(float value)
        {
            return !float.IsNaN(value) && !float.IsInfinity(value);
        }

        private static bool IsValidMaximum(float value)
        {
            return IsFinite(value) && value > 0f;
        }

        private static string GetPersistentSavePath()
        {
            return Path.Combine(Application.persistentDataPath, SaveFileName);
        }

#if UNITY_EDITOR
        [MenuItem("Civilization/Save/Delete Save File")]
        private static void DeleteSaveFileFromMenu()
        {
            string savePath = GetPersistentSavePath();
            try
            {
                if (File.Exists(savePath))
                {
                    File.Delete(savePath);
                    Debug.Log("Deleted the Civilization save file.");
                }
                else
                {
                    Debug.Log("No Civilization save file exists.");
                }
            }
            catch (IOException exception)
            {
                Debug.LogError($"Could not delete the Civilization save file: {exception.Message}");
            }
            catch (UnauthorizedAccessException exception)
            {
                Debug.LogError($"Could not delete the Civilization save file: {exception.Message}");
            }
            catch (SecurityException exception)
            {
                Debug.LogError($"Could not delete the Civilization save file: {exception.Message}");
            }
        }
#endif
    }
}
