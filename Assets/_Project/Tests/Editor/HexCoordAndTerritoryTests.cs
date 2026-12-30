using System;
using System.Collections.Generic;
using Civilization.Core;
using Civilization.Economy;
using Civilization.World;
using NUnit.Framework;

namespace Civilization.Tests
{
    public sealed class HexCoordAndTerritoryTests
    {
        [Test]
        public void HexDistanceMatchesAxialFormulaAndIsSymmetric()
        {
            var origin = new HexCoord(0, 0);
            Assert.AreEqual(0, origin.DistanceTo(origin));
            Assert.AreEqual(0, HexCoord.Distance(new HexCoord(3, -2), new HexCoord(3, -2)));
            Assert.AreEqual(1, origin.DistanceTo(new HexCoord(1, 0)));
            Assert.AreEqual(1, origin.DistanceTo(new HexCoord(0, 1)));
            Assert.AreEqual(1, origin.DistanceTo(new HexCoord(-1, 1)));
            Assert.AreEqual(1, origin.DistanceTo(new HexCoord(-1, 0)));
            Assert.AreEqual(1, origin.DistanceTo(new HexCoord(0, -1)));
            Assert.AreEqual(1, origin.DistanceTo(new HexCoord(1, -1)));
            Assert.AreEqual(2, origin.DistanceTo(new HexCoord(2, -1)));
            Assert.AreEqual(5, origin.DistanceTo(new HexCoord(3, -5)));
            Assert.AreEqual(3, new HexCoord(-2, 3).DistanceTo(new HexCoord(1, 0)));
            Assert.AreEqual(
                new HexCoord(-2, 3).DistanceTo(new HexCoord(1, 0)),
                new HexCoord(1, 0).DistanceTo(new HexCoord(-2, 3)));
            Assert.AreEqual(
                new HexCoord(7, -3).DistanceTo(new HexCoord(-4, 2)),
                HexCoord.Distance(new HexCoord(7, -3), new HexCoord(-4, 2)));
        }

        [Test]
        public void NeighborsReturnSixDistinctAdjacentCoords()
        {
            var center = new HexCoord(2, -3);

            Assert.AreEqual(6, HexCoord.DirectionCount);
            Assert.AreEqual(6, HexCoord.Directions.Count);

            HexCoord[] neighbors = center.GetNeighbors();
            HexCoord[] staticNeighbors = HexCoord.GetNeighbors(center);
            Assert.AreEqual(6, neighbors.Length);
            CollectionAssert.AreEqual(neighbors, staticNeighbors);
            CollectionAssert.AllItemsAreUnique(neighbors);
            CollectionAssert.DoesNotContain(neighbors, center);

            for (int i = 0; i < neighbors.Length; i++)
            {
                Assert.AreEqual(1, center.DistanceTo(neighbors[i]));
                Assert.AreEqual(1, neighbors[i].DistanceTo(center));
                Assert.AreEqual(new HexCoord(center.q + HexCoord.Directions[i].q, center.r + HexCoord.Directions[i].r), neighbors[i]);
                Assert.AreEqual(neighbors[i], center.GetNeighbor(i));
            }

            Assert.Throws<ArgumentOutOfRangeException>(() => center.GetNeighbor(-1));
            Assert.Throws<ArgumentOutOfRangeException>(() => center.GetNeighbor(6));
        }

        [Test]
        public void WallEdgeKeyNormalizesWrappedEdgeIndexes()
        {
            var hex = new HexCoord(2, -1);

            WallEdgeKey zero = new WallEdgeKey(hex, 6).Normalize();
            Assert.AreEqual(hex, zero.Hex);
            Assert.AreEqual(0, zero.EdgeIndex);
            Assert.IsTrue(zero.IsNormalized);
            Assert.AreEqual(new WallEdgeKey(hex, 0), zero);
            Assert.AreEqual(new WallEdgeKey(hex, 0).GetHashCode(), zero.GetHashCode());

            Assert.AreEqual(0, new WallEdgeKey(hex, 12).Normalize().EdgeIndex);
            Assert.AreEqual(5, new WallEdgeKey(hex, -1).Normalize().EdgeIndex);
            Assert.AreEqual(4, new WallEdgeKey(hex, -2).Normalize().EdgeIndex);
            Assert.AreEqual(5, new WallEdgeKey(hex, -7).Normalize().EdgeIndex);
            Assert.AreEqual(new WallEdgeKey(hex, 5), new WallEdgeKey(hex, -1).Normalize());

            Assert.IsFalse(new WallEdgeKey(hex, -1).IsNormalized);
            Assert.IsFalse(new WallEdgeKey(hex, 6).IsNormalized);
            Assert.AreEqual(0, WallEdgeKey.NormalizeEdgeIndex(0));
            Assert.AreEqual(5, WallEdgeKey.NormalizeEdgeIndex(-1));
            Assert.AreEqual(1, WallEdgeKey.NormalizeEdgeIndex(7));
        }

        [Test]
        public void WallEdgeKeyEqualityRequiresHexAndRawEdge()
        {
            var hex = new HexCoord(2, -1);
            var key = new WallEdgeKey(hex, 2);
            var same = new WallEdgeKey(new HexCoord(2, -1), 2);

            Assert.AreEqual(key, same);
            Assert.IsTrue(key.Equals(same));
            Assert.IsTrue(key == same);
            Assert.IsFalse(key != same);
            Assert.AreEqual(key.GetHashCode(), same.GetHashCode());

            Assert.AreNotEqual(key, new WallEdgeKey(hex, 3));
            Assert.AreNotEqual(key, new WallEdgeKey(new HexCoord(1, 0), 2));
            Assert.IsFalse(key.Equals(new WallEdgeKey(hex, 8)));
            Assert.IsFalse(key == new WallEdgeKey(hex, 8));
        }

        [Test]
        public void LandPricingBuildsPurchaseAndRepairCosts()
        {
            var pricing = new LandPricing(10, 5, false, 3);
            Assert.IsTrue(pricing.TryCreatePurchaseCost(out Dictionary<string, int> cost));
            Assert.AreEqual(2, cost.Count);
            Assert.AreEqual(10, cost[ItemIds.Gold]);
            Assert.AreEqual(5, cost[ItemIds.Wood]);
            Assert.IsFalse(pricing.FreeBuyForTesting);
            Assert.AreEqual(3, pricing.RepairWoodCost);

            Assert.IsTrue(new LandPricing(7, 0, false, 0).TryCreatePurchaseCost(out Dictionary<string, int> goldOnly));
            Assert.AreEqual(1, goldOnly.Count);
            Assert.AreEqual(7, goldOnly[ItemIds.Gold]);
            Assert.IsFalse(goldOnly.ContainsKey(ItemIds.Wood));

            Assert.IsTrue(new LandPricing(0, 4, true, 0).TryCreatePurchaseCost(out Dictionary<string, int> woodOnly));
            Assert.AreEqual(1, woodOnly.Count);
            Assert.AreEqual(4, woodOnly[ItemIds.Wood]);
            Assert.IsFalse(woodOnly.ContainsKey(ItemIds.Gold));

            Assert.IsTrue(new LandPricing(0, 0, true, 0).TryCreatePurchaseCost(out Dictionary<string, int> free));
            Assert.AreEqual(0, free.Count);

            Dictionary<string, int> repair = pricing.CreateRepairCost();
            Assert.AreEqual(1, repair.Count);
            Assert.AreEqual(3, repair[ItemIds.Wood]);
        }

        [Test]
        public void LandPricingRejectsNegativePurchaseCosts()
        {
            var negativeGold = new LandPricing(-1, 5, false, 1);
            Assert.IsFalse(negativeGold.TryCreatePurchaseCost(out Dictionary<string, int> cost));
            Assert.IsNull(cost);

            var negativeWood = new LandPricing(5, -1, false, 1);
            Assert.IsFalse(negativeWood.TryCreatePurchaseCost(out Dictionary<string, int> secondCost));
            Assert.IsNull(secondCost);

            Assert.IsTrue(ResourceCosts.AreNonNegative(0, 0));
            Assert.IsTrue(ResourceCosts.AreNonNegative(10, 5));
            Assert.IsFalse(ResourceCosts.AreNonNegative(-1, 0));
            Assert.IsFalse(ResourceCosts.AreNonNegative(0, -1));
        }

        [Test]
        public void ResourceCostsBuildItemKeyedAndLandCosts()
        {
            Dictionary<string, int> woodCost = ResourceCosts.ForWood(15);
            Assert.AreEqual(1, woodCost.Count);
            Assert.AreEqual(15, woodCost[ItemIds.Wood]);
            Assert.AreEqual(15, ResourceCosts.ForItem(ItemIds.Wood, 15)[ItemIds.Wood]);

            Dictionary<string, int> landCost = ResourceCosts.ForLandPurchase(10, 20);
            Assert.AreEqual(2, landCost.Count);
            Assert.AreEqual(10, landCost[ItemIds.Gold]);
            Assert.AreEqual(20, landCost[ItemIds.Wood]);

            Dictionary<string, int> emptyCost = ResourceCosts.ForLandPurchase(0, -5);
            Assert.AreEqual(0, emptyCost.Count);
        }

        [Test]
        public void LandPurchaseRulesCheckAdjacencyAndGateHexes()
        {
            var origin = new HexCoord(0, 0);
            IReadOnlyList<HexCoord> directions = HexCoord.Directions;

            Assert.IsTrue(LandPurchaseRules.IsAdjacentToOwnedHex(
                origin,
                directions,
                coord => coord.Equals(new HexCoord(1, 0))));
            Assert.IsTrue(LandPurchaseRules.IsAdjacentToOwnedHex(
                origin,
                directions,
                coord => coord.Equals(new HexCoord(-1, 1))));
            Assert.IsFalse(LandPurchaseRules.IsAdjacentToOwnedHex(
                origin,
                directions,
                coord => coord.Equals(new HexCoord(2, 0))));
            Assert.IsFalse(LandPurchaseRules.IsAdjacentToOwnedHex(origin, null, coord => true));
            Assert.IsFalse(LandPurchaseRules.IsAdjacentToOwnedHex(origin, directions, null));

            var gateKey = new WallEdgeKey(origin, 1);
            Assert.IsTrue(LandPurchaseRules.TryGetGateHexes(
                gateKey,
                directions,
                coord => coord.Equals(origin),
                out HexCoord inner,
                out HexCoord outer));
            Assert.AreEqual(origin, inner);
            Assert.AreEqual(new HexCoord(0, 1), outer);

            Assert.IsFalse(LandPurchaseRules.TryGetGateHexes(
                gateKey,
                directions,
                coord => coord.Equals(origin) || coord.Equals(outer),
                out _,
                out _));
            Assert.IsFalse(LandPurchaseRules.TryGetGateHexes(
                new WallEdgeKey(origin, 6),
                directions,
                coord => coord.Equals(origin),
                out _,
                out _));
        }
    }
}
