using System;
using System.Collections.Generic;
using System.Reflection;
using Civilization.Core;
using Civilization.Economy;
using Civilization.Player;
using NUnit.Framework;
using UnityEngine;

namespace Civilization.Tests
{
    internal static class TestItemFactory
    {
        private static readonly FieldInfo IdField =
            typeof(ItemDefinition).GetField("id", BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly FieldInfo DisplayNameField =
            typeof(ItemDefinition).GetField("displayName", BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly FieldInfo CategoryField =
            typeof(ItemDefinition).GetField("category", BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly FieldInfo StackLimitField =
            typeof(ItemDefinition).GetField("stackLimit", BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly FieldInfo UseEffectField =
            typeof(ItemDefinition).GetField("useEffect", BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly FieldInfo RestoreAmountField =
            typeof(ItemDefinition).GetField("restoreAmount", BindingFlags.Instance | BindingFlags.NonPublic);

        public static ItemDefinition Create(
            string id,
            string displayName,
            int stackLimit = 100,
            ItemCategory category = ItemCategory.Resource,
            ItemUseEffect useEffect = ItemUseEffect.None,
            float restoreAmount = 0f)
        {
            ItemDefinition definition = ScriptableObject.CreateInstance<ItemDefinition>();
            IdField.SetValue(definition, id);
            DisplayNameField.SetValue(definition, displayName);
            CategoryField.SetValue(definition, category);
            StackLimitField.SetValue(definition, stackLimit);
            UseEffectField.SetValue(definition, useEffect);
            RestoreAmountField.SetValue(definition, restoreAmount);
            return definition;
        }
    }

    public sealed class EconomyAndBuildingTests
    {
        private readonly List<ItemDefinition> _items = new();

        [TearDown]
        public void TearDown()
        {
            for (int i = 0; i < _items.Count; i++)
            {
                if (_items[i] != null)
                {
                    UnityEngine.Object.DestroyImmediate(_items[i]);
                }
            }

            _items.Clear();
        }

        private ItemDefinition Item(
            string id,
            string displayName,
            int stackLimit = 100,
            ItemCategory category = ItemCategory.Resource,
            ItemUseEffect useEffect = ItemUseEffect.None,
            float restoreAmount = 0f)
        {
            ItemDefinition definition = TestItemFactory.Create(
                id,
                displayName,
                stackLimit,
                category,
                useEffect,
                restoreAmount);
            _items.Add(definition);
            return definition;
        }

        [Test]
        public void InventoryRejectsInvalidDefinitionsAndStacks()
        {
            ItemDefinition wood = Item(ItemIds.Wood, "Wood", 10);

            Assert.Throws<ArgumentNullException>(() => new PlayerInventory(null, new[] { wood }));
            Assert.Throws<ArgumentNullException>(() => new PlayerInventory(new List<InventoryStack>(), null));
            Assert.Throws<ArgumentException>(() => new PlayerInventory(
                new List<InventoryStack>(),
                new ItemDefinition[] { null }));
            Assert.Throws<ArgumentException>(() => new PlayerInventory(
                new List<InventoryStack>(),
                new[] { Item("", "Missing Id", 1) }));
            Assert.Throws<ArgumentException>(() => new PlayerInventory(
                new List<InventoryStack>(),
                new[] { Item("id-only", " ", 1) }));
            Assert.Throws<ArgumentException>(() => new PlayerInventory(
                new List<InventoryStack>(),
                new[] { Item("zero-stack", "Zero", 0) }));
            Assert.Throws<ArgumentException>(() => new PlayerInventory(
                new List<InventoryStack>(),
                new[] { wood, Item(ItemIds.Wood, "Duplicate Wood", 5) }));

            Assert.Throws<ArgumentException>(() => new PlayerInventory(
                new List<InventoryStack> { null },
                new[] { wood }));
            Assert.Throws<ArgumentException>(() => new PlayerInventory(
                new List<InventoryStack> { new InventoryStack { ItemId = "unknown", Amount = 1 } },
                new[] { wood }));
            Assert.Throws<ArgumentException>(() => new PlayerInventory(
                new List<InventoryStack> { new InventoryStack { ItemId = ItemIds.Wood, Amount = -1 } },
                new[] { wood }));
            Assert.Throws<ArgumentException>(() => new PlayerInventory(
                new List<InventoryStack> { new InventoryStack { ItemId = ItemIds.Wood, Amount = 11 } },
                new[] { wood }));
            Assert.Throws<ArgumentException>(() => new PlayerInventory(
                new List<InventoryStack>
                {
                    new InventoryStack { ItemId = ItemIds.Wood, Amount = 7 },
                    new InventoryStack { ItemId = ItemIds.Wood, Amount = 4 }
                },
                new[] { wood }));
        }

        [Test]
        public void InventoryTryAddValidatesCapacityAndAmounts()
        {
            ItemDefinition wood = Item(ItemIds.Wood, "Wood", 10);
            var stacks = new List<InventoryStack>();
            var inventory = new PlayerInventory(stacks, new[] { wood });

            Assert.AreEqual(0, inventory.GetAmount(ItemIds.Wood));
            Assert.AreEqual(10, inventory.GetAvailableCapacity(ItemIds.Wood));
            Assert.IsTrue(inventory.TryAdd(ItemIds.Wood, 0));
            Assert.AreEqual(0, stacks.Count);

            Assert.IsTrue(inventory.TryAdd(ItemIds.Wood, 6));
            Assert.AreEqual(6, inventory.GetAmount(ItemIds.Wood));
            Assert.AreEqual(4, inventory.GetAvailableCapacity(ItemIds.Wood));
            Assert.AreEqual(1, stacks.Count);

            Assert.IsFalse(inventory.TryAdd(ItemIds.Wood, 5));
            Assert.AreEqual(6, inventory.GetAmount(ItemIds.Wood));

            Assert.IsTrue(inventory.TryAdd(ItemIds.Wood, 4));
            Assert.AreEqual(10, inventory.GetAmount(ItemIds.Wood));
            Assert.AreEqual(0, inventory.GetAvailableCapacity(ItemIds.Wood));
            Assert.AreEqual(1, stacks.Count);

            Assert.IsFalse(inventory.TryAdd(ItemIds.Wood, 1));
            Assert.Throws<ArgumentOutOfRangeException>(() => inventory.TryAdd(ItemIds.Wood, -1));
            Assert.Throws<ArgumentException>(() => inventory.TryAdd("unknown", 1));
            Assert.Throws<ArgumentException>(() => inventory.GetAmount("unknown"));
            Assert.Throws<ArgumentException>(() => inventory.GetAvailableCapacity("unknown"));
        }

        [Test]
        public void InventorySpendIsAllOrNothingAndDeductsAcrossStacks()
        {
            ItemDefinition wood = Item(ItemIds.Wood, "Wood", 10);
            ItemDefinition gold = Item(ItemIds.Gold, "Gold", 5);
            var stacks = new List<InventoryStack>
            {
                new InventoryStack { ItemId = ItemIds.Wood, Amount = 2 },
                new InventoryStack { ItemId = ItemIds.Wood, Amount = 3 },
                new InventoryStack { ItemId = ItemIds.Gold, Amount = 3 }
            };
            var inventory = new PlayerInventory(stacks, new[] { wood, gold });

            Assert.AreEqual(5, inventory.GetAmount(ItemIds.Wood));
            Assert.AreEqual(3, inventory.GetAmount(ItemIds.Gold));

            var affordable = new Dictionary<string, int>
            {
                { ItemIds.Wood, 4 },
                { ItemIds.Gold, 2 }
            };
            Assert.IsTrue(inventory.Spend(affordable));
            Assert.AreEqual(1, inventory.GetAmount(ItemIds.Wood));
            Assert.AreEqual(1, inventory.GetAmount(ItemIds.Gold));

            var unaffordable = new Dictionary<string, int>
            {
                { ItemIds.Wood, 1 },
                { ItemIds.Gold, 2 }
            };
            Assert.IsFalse(inventory.Spend(unaffordable));
            Assert.AreEqual(1, inventory.GetAmount(ItemIds.Wood));
            Assert.AreEqual(1, inventory.GetAmount(ItemIds.Gold));

            Assert.IsTrue(inventory.Spend(new Dictionary<string, int>()));
            Assert.IsTrue(inventory.Spend(new Dictionary<string, int> { { ItemIds.Wood, 0 } }));
            Assert.Throws<ArgumentNullException>(() => inventory.Spend(null));
            Assert.Throws<ArgumentException>(() => inventory.Spend(
                new Dictionary<string, int> { { "unknown", 1 } }));
            Assert.Throws<ArgumentOutOfRangeException>(() => inventory.Spend(
                new Dictionary<string, int> { { ItemIds.Wood, -1 } }));
            Assert.AreEqual(1, inventory.GetAmount(ItemIds.Wood));
            Assert.AreEqual(1, inventory.GetAmount(ItemIds.Gold));

            Assert.IsTrue(inventory.Spend(new Dictionary<string, int> { { ItemIds.Wood, 1 }, { ItemIds.Gold, 1 } }));
            Assert.AreEqual(0, inventory.GetAmount(ItemIds.Wood));
            Assert.AreEqual(0, inventory.GetAmount(ItemIds.Gold));
        }

        [Test]
        public void LandPurchaseCostCanBeSpentOnlyWhenAllResourcesAreAvailable()
        {
            ItemDefinition wood = Item(ItemIds.Wood, "Wood", 50);
            ItemDefinition gold = Item(ItemIds.Gold, "Gold", 50);
            var stacks = new List<InventoryStack>
            {
                new InventoryStack { ItemId = ItemIds.Wood, Amount = 10 },
                new InventoryStack { ItemId = ItemIds.Gold, Amount = 10 }
            };
            var inventory = new PlayerInventory(stacks, new[] { wood, gold });
            var pricing = new LandPricing(10, 10, false, 5);

            Assert.IsTrue(pricing.TryCreatePurchaseCost(out Dictionary<string, int> cost));
            Assert.IsTrue(inventory.Spend(cost));
            Assert.AreEqual(0, inventory.GetAmount(ItemIds.Wood));
            Assert.AreEqual(0, inventory.GetAmount(ItemIds.Gold));

            Assert.IsFalse(inventory.Spend(cost));
            Assert.AreEqual(0, inventory.GetAmount(ItemIds.Wood));
            Assert.AreEqual(0, inventory.GetAmount(ItemIds.Gold));
        }

        [Test]
        public void BuildPricingReportsClanUpgradeRequirementsAndLandEligibility()
        {
            var pricing = new BuildPricing(
                npcHouseWoodCost: 15,
                stableWoodCost: 20,
                level2OwnedHexes: 2,
                level2WoodCost: 20,
                level3OwnedHexes: 4,
                level3WoodCost: 40);

            Assert.AreEqual(10, BuildPricing.HomeWoodCost);
            Assert.AreEqual(15, pricing.NpcHouseWoodCost);
            Assert.AreEqual(20, pricing.StableWoodCost);

            pricing.GetClanUpgradeRequirement(1, out int requiredHexes, out int requiredWood);
            Assert.AreEqual(2, requiredHexes);
            Assert.AreEqual(20, requiredWood);
            pricing.GetClanUpgradeRequirement(2, out requiredHexes, out requiredWood);
            Assert.AreEqual(4, requiredHexes);
            Assert.AreEqual(40, requiredWood);
            pricing.GetClanUpgradeRequirement(3, out requiredHexes, out requiredWood);
            Assert.AreEqual(4, requiredHexes);
            Assert.AreEqual(40, requiredWood);

            Assert.IsFalse(pricing.CanUpgradeClanByLand(1, 1, out requiredHexes, out requiredWood));
            Assert.AreEqual(2, requiredHexes);
            Assert.AreEqual(20, requiredWood);
            Assert.IsTrue(pricing.CanUpgradeClanByLand(1, 2, out requiredHexes, out requiredWood));
            Assert.IsTrue(pricing.CanUpgradeClanByLand(2, 4, out requiredHexes, out requiredWood));
            Assert.AreEqual(4, requiredHexes);
            Assert.AreEqual(40, requiredWood);
            Assert.IsFalse(pricing.CanUpgradeClanByLand(2, 3, out requiredHexes, out requiredWood));
            Assert.IsFalse(pricing.CanUpgradeClanByLand(3, 100, out requiredHexes, out requiredWood));
            Assert.AreEqual(4, requiredHexes);
            Assert.AreEqual(40, requiredWood);
        }

        [Test]
        public void BuildingPlacementCostsDeductWoodOnlyWhenAffordable()
        {
            ItemDefinition wood = Item(ItemIds.Wood, "Wood", 100);
            var stacks = new List<InventoryStack>
            {
                new InventoryStack { ItemId = ItemIds.Wood, Amount = 25 }
            };
            var inventory = new PlayerInventory(stacks, new[] { wood });
            var pricing = new BuildPricing(15, 20, 2, 20, 4, 40);

            Dictionary<string, int> houseCost = ResourceCosts.ForWood(pricing.NpcHouseWoodCost);
            Assert.IsTrue(inventory.Spend(houseCost));
            Assert.AreEqual(10, inventory.GetAmount(ItemIds.Wood));

            Dictionary<string, int> stableCost = ResourceCosts.ForWood(pricing.StableWoodCost);
            Assert.IsFalse(inventory.Spend(stableCost));
            Assert.AreEqual(10, inventory.GetAmount(ItemIds.Wood));

            Assert.IsTrue(inventory.Spend(ResourceCosts.ForWood(BuildPricing.HomeWoodCost)));
            Assert.AreEqual(0, inventory.GetAmount(ItemIds.Wood));
            Assert.IsFalse(inventory.Spend(ResourceCosts.ForWood(BuildPricing.HomeWoodCost)));
            Assert.AreEqual(0, inventory.GetAmount(ItemIds.Wood));
        }
    }
}
