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
        private const int CurrentSchemaVersion = 1;
        private const float AutosaveIntervalSeconds = 60f;
        private const string SaveFileName = "civilization-save.json";

        [Serializable]
        private sealed class SaveDocument
        {
            public int SchemaVersion;
            public GameState State;
        }

        private enum SaveReadResult
        {
            Missing,
            Loaded,
            Invalid,
            Unavailable
        }

        private ThirdPersonLandMover _playerMover;
        private PlayerGatherer _playerGatherer;
        private HexGridManager _gridManager;
        private BuildManager _buildManager;
        private LandPurchaseManager _landPurchaseManager;
        private DragonSpawner _dragonSpawner;
        private GameState _pendingState;
        private float _autosaveTimer;
        private bool _hasPendingSave;
        private bool _sceneReady;
        private bool _saveBlocked;
        private bool _saveFailureReported;

        /// <summary>
        /// Gets the persistent save file path.
        /// </summary>
        public string SaveFilePath => GetPersistentSavePath();

        private void Awake()
        {
            _playerMover = GetComponent<ThirdPersonLandMover>();
            _playerGatherer = GetComponent<PlayerGatherer>();
            if (_playerMover == null || _playerGatherer == null)
            {
                Debug.LogError("GameSaveManager requires ThirdPersonLandMover and PlayerGatherer components.", this);
                enabled = false;
                return;
            }

            SaveReadResult result = ReadSave(out _pendingState);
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
                json = JsonUtility.ToJson(new SaveDocument
                {
                    SchemaVersion = CurrentSchemaVersion,
                    State = state
                }, true);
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

            SaveReadResult result = ReadSave(out GameState loadedState);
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
            _dragonSpawner = FindAnyObjectByType<DragonSpawner>();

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

            if (_dragonSpawner == null)
            {
                Debug.LogError("GameSaveManager requires a DragonSpawner in the scene.", this);
            }

            return _gridManager != null &&
                   _buildManager != null &&
                   _landPurchaseManager != null &&
                   _dragonSpawner != null;
        }

        private SaveReadResult ReadSave(out GameState loadedState)
        {
            loadedState = null;
            string path = GetPersistentSavePath();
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
                Debug.LogError($"Could not read the game save: {exception.Message}", this);
                _saveBlocked = true;
                return SaveReadResult.Unavailable;
            }
            catch (UnauthorizedAccessException exception)
            {
                Debug.LogError($"Could not read the game save: {exception.Message}", this);
                _saveBlocked = true;
                return SaveReadResult.Unavailable;
            }
            catch (SecurityException exception)
            {
                Debug.LogError($"Could not read the game save: {exception.Message}", this);
                _saveBlocked = true;
                return SaveReadResult.Unavailable;
            }

            SaveDocument document;
            try
            {
                document = JsonUtility.FromJson<SaveDocument>(json);
            }
            catch (ArgumentException exception)
            {
                BackupInvalidSave($"JSON could not be parsed: {exception.Message}");
                return SaveReadResult.Invalid;
            }
            catch (UnityException exception)
            {
                BackupInvalidSave($"JSON could not be parsed: {exception.Message}");
                return SaveReadResult.Invalid;
            }

            if (document == null)
            {
                BackupInvalidSave("JSON did not contain a save document");
                return SaveReadResult.Invalid;
            }

            if (document.SchemaVersion != CurrentSchemaVersion)
            {
                BackupInvalidSave($"unsupported schema version {document.SchemaVersion}");
                return SaveReadResult.Invalid;
            }

            if (!ValidateGameState(document.State))
            {
                BackupInvalidSave("save data is missing required or valid GameState fields");
                return SaveReadResult.Invalid;
            }

            loadedState = document.State;
            return SaveReadResult.Loaded;
        }

        private bool ValidateGameState(GameState state)
        {
            if (state == null ||
                state.Inventory == null ||
                state.OwnedHexes == null ||
                !IsFinite(state.Position) ||
                !IsFinite(state.HomePosition))
            {
                return false;
            }

            if (_playerGatherer == null || _playerGatherer.ItemDefinitions == null)
            {
                Debug.LogError("GameSaveManager cannot validate inventory without configured ItemDefinitions.", this);
                _saveBlocked = true;
                return false;
            }

            try
            {
                _ = new PlayerInventory(state.Inventory, _playerGatherer.ItemDefinitions);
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
            GameState state = _playerMover.State;
            state.EnsureInitialized();
            state.OwnerId = loadedState.OwnerId;
            state.Position = loadedState.Position;
            state.Hunger = loadedState.Hunger;
            state.MaxHunger = loadedState.MaxHunger;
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
            state.DragonDefeated = loadedState.DragonDefeated;
            state.Health = loadedState.Health;
            state.Energy = loadedState.Energy;
            state.Currency = loadedState.Currency;
            _playerMover.transform.position = state.Position;
        }

        private void ResetNewGameState()
        {
            GameState state = _playerMover.State;
            state.EnsureInitialized();
            state.Inventory.Clear();
            state.OwnedHexes.Clear();
            state.Position = _playerMover.transform.position;
            state.Hunger = state.MaxHunger;
            state.HomePosition = Vector3.zero;
            state.HasHome = false;
            state.DragonDefeated = false;
            state.Health = 100f;
            state.Energy = 100f;
            state.Currency = 0;
        }

        private void RestoreWorld()
        {
            GameState state = _playerMover.State;
            if (!_landPurchaseManager.RestoreFromState(state))
            {
                Debug.LogError("Could not restore owned land from the save.", this);
                return;
            }

            _buildManager.RestoreHomeFromState(state);
            _dragonSpawner.RestoreDragonState(state.DragonDefeated);
        }

        private void ResetWorld()
        {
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
            _dragonSpawner.RestoreDragonState(false);
        }

        private static bool IsFinite(Vector3 value)
        {
            return IsFinite(value.x) && IsFinite(value.y) && IsFinite(value.z);
        }

        private static bool IsFinite(float value)
        {
            return !float.IsNaN(value) && !float.IsInfinity(value);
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
