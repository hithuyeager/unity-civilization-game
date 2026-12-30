using System;
using System.Collections.Generic;
using System.IO;
using Civilization.Core;
using Civilization.Monsters;
using Civilization.Player;
using Civilization.World;
using NUnit.Framework;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Civilization.Tests
{
    public sealed class GameSaveManagerTests
    {
        private readonly List<ItemDefinition> _items = new();
        private string _tempDirectory;
        private string _savePath;

        [SetUp]
        public void SetUp()
        {
            _tempDirectory = Path.Combine(
                Path.GetTempPath(),
                "CivilizationSaveTests-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_tempDirectory);
            _savePath = Path.Combine(_tempDirectory, "civilization-save.json");
        }

        [TearDown]
        public void TearDown()
        {
            for (int i = 0; i < _items.Count; i++)
            {
                if (_items[i] != null)
                {
                    Object.DestroyImmediate(_items[i]);
                }
            }

            _items.Clear();

            try
            {
                if (Directory.Exists(_tempDirectory))
                {
                    Directory.Delete(_tempDirectory, true);
                }
            }
            catch (IOException)
            {
            }
        }

        private ItemDefinition Wood(int stackLimit = 100)
        {
            ItemDefinition definition = TestItemFactory.Create(ItemIds.Wood, "Wood", stackLimit);
            _items.Add(definition);
            return definition;
        }

        private static GameState CreateValidState()
        {
            var state = new GameState();
            state.EnsureInitialized();
            state.OwnerId = 123456789UL;
            state.Position = new Vector3(1f, 2f, 3f);
            state.SetMaxHealth(120f);
            state.SetHealth(80f);
            state.SetMaxEnergy(150f);
            state.SetEnergy(65f);
            state.Inventory.Add(new InventoryStack { ItemId = ItemIds.Wood, Amount = 7 });
            state.OwnedHexes.Add(new HexCoord(0, 0));
            state.OwnedHexes.Add(new HexCoord(1, 0));
            state.HomePosition = new Vector3(4f, 0f, 5f);
            state.HasHome = true;
            state.HasStable = true;
            state.StablePosition = new Vector3(6f, 0f, 7f);
            state.OwnedHorses.Add(new MonsterData
            {
                Id = "horse-1",
                Species = MonsterSpecies.Horse,
                CurrentHp = 40f,
                MaxHp = 50f,
                Position = new Vector3(8f, 0f, 9f),
                IsCaptured = true
            });
            state.CapturedBossIds.Add("dragon");
            state.BossRespawns.Add(new BossRespawnEntry { BossId = "bird", RemainingSeconds = 12.5f });
            state.Currency = 77;
            state.ClanLevel = 2;
            var housePosition = new Vector3(10f, 0f, 0f);
            state.NpcHousePositions.Add(housePosition);
            state.NpcIdentities.Add(new NpcIdentityRecord
            {
                StableId = "npc-1",
                HousePosition = housePosition
            });
            state.NpcHouseGatherPreferences.Add(new NpcHouseGatherPreference
            {
                HousePosition = housePosition,
                ItemId = ItemIds.Coal
            });
            state.WallDamage.Add(new WallDamageEntry
            {
                Hex = new HexCoord(0, 0),
                EdgeIndex = 2,
                Hp = 33f
            });
            state.HasGate = true;
            state.GateHex = new HexCoord(0, 0);
            state.GateEdgeIndex = 2;
            state.GateGuardNpcIds.Add("npc-1");
            state.GateBossId = "dragon";
            return state;
        }

        [Test]
        public void SerializeAndParseRoundTripsAllSavedStateFields()
        {
            ItemDefinition wood = Wood();
            GameState original = CreateValidState();

            string json = GameSaveManager.SerializeStateToJson(original);
            Assert.IsNotEmpty(json);

            GameSaveManager.SaveReadResult result = GameSaveManager.ParseSaveJson(
                json,
                new[] { wood },
                out GameState loaded,
                out int schemaVersion,
                out bool assignmentsNeedSave,
                out string failureReason,
                out bool definitionsUnavailable);

            Assert.AreEqual(GameSaveManager.SaveReadResult.Loaded, result, failureReason);
            Assert.IsNull(failureReason);
            Assert.IsFalse(definitionsUnavailable);
            Assert.IsFalse(assignmentsNeedSave);
            Assert.AreEqual(GameSaveManager.CurrentSchemaVersion, schemaVersion);
            Assert.IsNotNull(loaded);

            Assert.AreEqual(original.OwnerId, loaded.OwnerId);
            Assert.AreEqual(original.Position, loaded.Position);
            Assert.AreEqual(80f, loaded.Health, 0.0001f);
            Assert.AreEqual(120f, loaded.MaxHealth, 0.0001f);
            Assert.AreEqual(65f, loaded.Energy, 0.0001f);
            Assert.AreEqual(150f, loaded.MaxEnergy, 0.0001f);
            Assert.AreEqual(77, loaded.Currency);
            Assert.AreEqual(2, loaded.ClanLevel);
            Assert.AreEqual(original.HomePosition, loaded.HomePosition);
            Assert.IsTrue(loaded.HasHome);
            Assert.IsTrue(loaded.HasStable);
            Assert.AreEqual(original.StablePosition, loaded.StablePosition);
            Assert.AreEqual(1, loaded.Inventory.Count);
            Assert.AreEqual(ItemIds.Wood, loaded.Inventory[0].ItemId);
            Assert.AreEqual(7, loaded.Inventory[0].Amount);
            CollectionAssert.AreEqual(original.OwnedHexes, loaded.OwnedHexes);
            Assert.AreEqual(1, loaded.OwnedHorses.Count);
            Assert.AreEqual("horse-1", loaded.OwnedHorses[0].Id);
            Assert.AreEqual(MonsterSpecies.Horse, loaded.OwnedHorses[0].Species);
            Assert.AreEqual(40f, loaded.OwnedHorses[0].CurrentHp, 0.0001f);
            Assert.AreEqual(50f, loaded.OwnedHorses[0].MaxHp, 0.0001f);
            Assert.AreEqual(original.OwnedHorses[0].Position, loaded.OwnedHorses[0].Position);
            Assert.IsTrue(loaded.OwnedHorses[0].IsCaptured);
            CollectionAssert.AreEqual(original.CapturedBossIds, loaded.CapturedBossIds);
            Assert.AreEqual(1, loaded.BossRespawns.Count);
            Assert.AreEqual("bird", loaded.BossRespawns[0].BossId);
            Assert.AreEqual(12.5f, loaded.BossRespawns[0].RemainingSeconds, 0.0001f);
            CollectionAssert.AreEqual(original.NpcHousePositions, loaded.NpcHousePositions);
            Assert.AreEqual(1, loaded.NpcIdentities.Count);
            Assert.AreEqual("npc-1", loaded.NpcIdentities[0].StableId);
            Assert.AreEqual(original.NpcIdentities[0].HousePosition, loaded.NpcIdentities[0].HousePosition);
            Assert.AreEqual(1, loaded.NpcHouseGatherPreferences.Count);
            Assert.AreEqual(ItemIds.Coal, loaded.NpcHouseGatherPreferences[0].ItemId);
            Assert.AreEqual(1, loaded.WallDamage.Count);
            Assert.AreEqual(original.WallDamage[0].Hex, loaded.WallDamage[0].Hex);
            Assert.AreEqual(2, loaded.WallDamage[0].EdgeIndex);
            Assert.AreEqual(33f, loaded.WallDamage[0].Hp, 0.0001f);
            Assert.IsTrue(loaded.HasGate);
            Assert.AreEqual(original.GateHex, loaded.GateHex);
            Assert.AreEqual(2, loaded.GateEdgeIndex);
            CollectionAssert.AreEqual(original.GateGuardNpcIds, loaded.GateGuardNpcIds);
            Assert.AreEqual("dragon", loaded.GateBossId);
        }

        [Test]
        public void EmptyStateUsesSchemaDefaults()
        {
            ItemDefinition wood = Wood();
            const string json = "{\"SchemaVersion\":2,\"State\":{}}";

            GameSaveManager.SaveReadResult result = GameSaveManager.ParseSaveJson(
                json,
                new[] { wood },
                out GameState loaded,
                out int schemaVersion,
                out bool assignmentsNeedSave,
                out string failureReason,
                out bool definitionsUnavailable);

            Assert.AreEqual(GameSaveManager.SaveReadResult.Loaded, result, failureReason);
            Assert.IsFalse(definitionsUnavailable);
            Assert.IsFalse(assignmentsNeedSave);
            Assert.AreEqual(2, schemaVersion);
            Assert.AreEqual(100f, loaded.Health, 0.0001f);
            Assert.AreEqual(100f, loaded.MaxHealth, 0.0001f);
            Assert.AreEqual(100f, loaded.Energy, 0.0001f);
            Assert.AreEqual(100f, loaded.MaxEnergy, 0.0001f);
            Assert.AreEqual(1, loaded.ClanLevel);
            Assert.AreEqual(0, loaded.Currency);
            Assert.IsTrue(loaded.Position == Vector3.zero);
            Assert.IsTrue(loaded.HomePosition == Vector3.zero);
            Assert.IsFalse(loaded.HasHome);
            Assert.IsFalse(loaded.HasStable);
            Assert.IsFalse(loaded.HasGate);
            Assert.AreEqual(0, loaded.GateEdgeIndex);
            Assert.AreEqual("", loaded.GateBossId);
            Assert.AreEqual(0, loaded.Inventory.Count);
            Assert.AreEqual(0, loaded.OwnedHexes.Count);
            Assert.AreEqual(0, loaded.OwnedHorses.Count);
            Assert.AreEqual(0, loaded.CapturedBossIds.Count);
            Assert.AreEqual(0, loaded.BossRespawns.Count);
            Assert.AreEqual(0, loaded.NpcHousePositions.Count);
            Assert.AreEqual(0, loaded.NpcIdentities.Count);
            Assert.AreEqual(0, loaded.NpcHouseGatherPreferences.Count);
            Assert.AreEqual(0, loaded.WallDamage.Count);
            Assert.AreEqual(0, loaded.GateGuardNpcIds.Count);
        }

        [Test]
        public void SchemaVersionOneLoadsAndInvalidClanLevelDefaultsDeserialize()
        {
            ItemDefinition wood = Wood();
            const string json = "{\"SchemaVersion\":1,\"State\":{\"Health\":50,\"ClanLevel\":0}}";

            GameSaveManager.SaveReadResult result = GameSaveManager.ParseSaveJson(
                json,
                new[] { wood },
                out GameState loaded,
                out int schemaVersion,
                out bool assignmentsNeedSave,
                out string failureReason,
                out bool definitionsUnavailable);

            Assert.AreEqual(GameSaveManager.SaveReadResult.Loaded, result, failureReason);
            Assert.IsFalse(definitionsUnavailable);
            Assert.AreEqual(1, schemaVersion);
            Assert.AreEqual(50f, loaded.Health, 0.0001f);
            Assert.AreEqual(100f, loaded.MaxHealth, 0.0001f);
            Assert.AreEqual(1, loaded.ClanLevel);
            Assert.AreEqual("", loaded.GateBossId);
        }

        [Test]
        public void ParseRejectsUnsupportedSchemaMissingStateAndInvalidFields()
        {
            ItemDefinition wood = Wood();
            var definitions = new[] { wood };

            Assert.AreEqual(
                GameSaveManager.SaveReadResult.Invalid,
                GameSaveManager.ParseSaveJson(
                    "{\"SchemaVersion\":0,\"State\":{}}",
                    definitions,
                    out _,
                    out _,
                    out _,
                    out string schemaZeroReason,
                    out _));
            Assert.IsNotNull(schemaZeroReason);

            Assert.AreEqual(
                GameSaveManager.SaveReadResult.Invalid,
                GameSaveManager.ParseSaveJson(
                    "{\"SchemaVersion\":3,\"State\":{}}",
                    definitions,
                    out _,
                    out _,
                    out _,
                    out string futureReason,
                    out _));
            Assert.IsNotNull(futureReason);

            Assert.AreEqual(
                GameSaveManager.SaveReadResult.Invalid,
                GameSaveManager.ParseSaveJson(
                    "{\"SchemaVersion\":2}",
                    definitions,
                    out _,
                    out _,
                    out _,
                    out string missingStateReason,
                    out _));
            Assert.IsNotNull(missingStateReason);

            Assert.AreEqual(
                GameSaveManager.SaveReadResult.Invalid,
                GameSaveManager.ParseSaveJson(
                    "{\"SchemaVersion\":2,\"State\":null}",
                    definitions,
                    out _,
                    out _,
                    out _,
                    out string nullStateReason,
                    out _));
            Assert.IsNotNull(nullStateReason);

            Assert.AreEqual(
                GameSaveManager.SaveReadResult.Invalid,
                GameSaveManager.ParseSaveJson(
                    "{\"SchemaVersion\":2,\"State\":",
                    definitions,
                    out _,
                    out _,
                    out _,
                    out string corruptReason,
                    out _));
            Assert.IsNotNull(corruptReason);

            GameState duplicateHexes = CreateValidState();
            duplicateHexes.OwnedHexes.Add(new HexCoord(0, 0));
            string duplicateJson = GameSaveManager.SerializeStateToJson(duplicateHexes);
            Assert.AreEqual(
                GameSaveManager.SaveReadResult.Invalid,
                GameSaveManager.ParseSaveJson(
                    duplicateJson,
                    definitions,
                    out _,
                    out _,
                    out _,
                    out string duplicateReason,
                    out _));
            Assert.IsNotNull(duplicateReason);

            GameState invalidInventory = CreateValidState();
            invalidInventory.Inventory[0].Amount = 1000;
            string invalidInventoryJson = GameSaveManager.SerializeStateToJson(invalidInventory);
            Assert.AreEqual(
                GameSaveManager.SaveReadResult.Invalid,
                GameSaveManager.ParseSaveJson(
                    invalidInventoryJson,
                    definitions,
                    out _,
                    out _,
                    out _,
                    out string inventoryReason,
                    out _));
            Assert.IsNotNull(inventoryReason);
        }

        [Test]
        public void ParseReportsUnavailableDefinitionsSeparately()
        {
            GameState state = CreateValidState();
            string json = GameSaveManager.SerializeStateToJson(state);

            Assert.AreEqual(
                GameSaveManager.SaveReadResult.Invalid,
                GameSaveManager.ParseSaveJson(
                    json,
                    null,
                    out GameState loaded,
                    out _,
                    out _,
                    out string failureReason,
                    out bool definitionsUnavailable));

            Assert.IsNull(loaded);
            Assert.IsTrue(definitionsUnavailable);
            Assert.IsNotNull(failureReason);
        }

        [Test]
        public void ReadSaveFileHandlesMissingCorruptUnsupportedAndValidFiles()
        {
            ItemDefinition wood = Wood();
            var definitions = new[] { wood };

            Assert.AreEqual(
                GameSaveManager.SaveReadResult.Missing,
                GameSaveManager.ReadSaveFile(
                    _savePath,
                    definitions,
                    out GameState missingState,
                    out int missingSchema,
                    out _,
                    out _,
                    out _));
            Assert.IsNull(missingState);
            Assert.AreEqual(0, missingSchema);

            File.WriteAllText(_savePath, "{\"SchemaVersion\":2,\"State\":");
            Assert.AreEqual(
                GameSaveManager.SaveReadResult.Invalid,
                GameSaveManager.ReadSaveFile(
                    _savePath,
                    definitions,
                    out GameState corruptState,
                    out _,
                    out _,
                    out string corruptReason,
                    out _));
            Assert.IsNull(corruptState);
            Assert.IsNotNull(corruptReason);

            File.WriteAllText(_savePath, "{\"SchemaVersion\":9,\"State\":{}}");
            Assert.AreEqual(
                GameSaveManager.SaveReadResult.Invalid,
                GameSaveManager.ReadSaveFile(
                    _savePath,
                    definitions,
                    out _,
                    out _,
                    out _,
                    out string schemaReason,
                    out _));
            Assert.IsNotNull(schemaReason);

            string json = GameSaveManager.SerializeStateToJson(CreateValidState());
            File.WriteAllText(_savePath, json);
            Assert.AreEqual(
                GameSaveManager.SaveReadResult.Loaded,
                GameSaveManager.ReadSaveFile(
                    _savePath,
                    definitions,
                    out GameState loaded,
                    out int schemaVersion,
                    out bool assignmentsNeedSave,
                    out string failureReason,
                    out bool definitionsUnavailable));
            Assert.IsNotNull(loaded);
            Assert.AreEqual(GameSaveManager.CurrentSchemaVersion, schemaVersion);
            Assert.IsFalse(assignmentsNeedSave);
            Assert.IsNull(failureReason);
            Assert.IsFalse(definitionsUnavailable);
            Assert.AreEqual(80f, loaded.Health, 0.0001f);
        }
    }
}
