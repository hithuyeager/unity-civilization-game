using System;
using Civilization.Net;
using NUnit.Framework;

namespace Civilization.Tests
{
    public sealed class PlayerIdentityTests
    {
        [TestCase(null)]
        [TestCase("")]
        [TestCase("   ")]
        public void GuidValidation_RejectsMissingGuid(string raw)
        {
            Assert.IsFalse(PlayerGuidRules.TryNormalize(raw, out string normalized, out string error));
            Assert.IsNull(normalized);
            Assert.AreEqual("GUID is required.", error);
        }

        [TestCase("not-a-guid")]
        [TestCase("1234")]
        [TestCase("00000000-0000-0000-0000-000000000000")]
        public void GuidValidation_RejectsInvalidGuid(string raw)
        {
            Assert.IsFalse(PlayerGuidRules.TryNormalize(raw, out string normalized, out string error));
            Assert.IsNull(normalized);
            Assert.AreEqual("GUID is invalid.", error);
        }

        [Test]
        public void GuidValidation_NormalizesValidGuid()
        {
            Guid guid = Guid.NewGuid();
            string dashed = guid.ToString("D");
            string expected = guid.ToString("N");

            Assert.IsTrue(PlayerGuidRules.TryNormalize(dashed, out string normalized, out string error));
            Assert.AreEqual(expected, normalized);
            Assert.AreEqual("", error);
        }

        [Test]
        public void Registry_KeysStartAtOneAndStayStableForSameGuid()
        {
            var registry = new PlayerIdentityRegistry();
            Guid guid = Guid.NewGuid();
            string firstGuid = guid.ToString("N");
            string dashedGuid = guid.ToString("D");
            string secondGuid = Guid.NewGuid().ToString("N");

            Assert.IsTrue(registry.TryGetOrCreateOwnerKey(firstGuid, out ulong firstKey));
            Assert.AreEqual(1UL, firstKey);
            Assert.AreNotEqual(PlayerIdentityRegistry.NoOwnerKey, firstKey);

            Assert.IsTrue(registry.TryGetOrCreateOwnerKey(dashedGuid, out ulong repeatedKey));
            Assert.AreEqual(firstKey, repeatedKey);

            Assert.IsTrue(registry.TryGetOrCreateOwnerKey(secondGuid, out ulong secondKey));
            Assert.AreEqual(2UL, secondKey);
            Assert.IsTrue(registry.TryGetOwnerKey(firstGuid, out ulong lookedUpKey));
            Assert.AreEqual(firstKey, lookedUpKey);
            Assert.AreEqual(2, registry.Count);
            Assert.AreEqual(3UL, registry.NextOwnerKey);
        }

        [Test]
        public void Registry_RejectsInvalidGuid()
        {
            var registry = new PlayerIdentityRegistry();

            Assert.IsFalse(registry.TryGetOrCreateOwnerKey("missing", out ulong ownerKey));
            Assert.AreEqual(PlayerIdentityRegistry.NoOwnerKey, ownerKey);
            Assert.IsFalse(registry.TryGetOwnerKey("missing", out ownerKey));
            Assert.AreEqual(PlayerIdentityRegistry.NoOwnerKey, ownerKey);
            Assert.AreEqual(0, registry.Count);
        }

        [Test]
        public void Registry_ClearResetsKeysForNewHostSession()
        {
            var registry = new PlayerIdentityRegistry();
            Assert.IsTrue(registry.TryGetOrCreateOwnerKey(Guid.NewGuid().ToString("N"), out ulong firstKey));
            Assert.AreEqual(1UL, firstKey);

            registry.Clear();

            Assert.AreEqual(0, registry.Count);
            Assert.AreEqual(1UL, registry.NextOwnerKey);
            Assert.IsTrue(registry.TryGetOrCreateOwnerKey(Guid.NewGuid().ToString("N"), out ulong nextKey));
            Assert.AreEqual(1UL, nextKey);
        }
    }
}
