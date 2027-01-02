using System;
using System.Collections.Generic;

namespace Civilization.Net
{
    public sealed class PlayerIdentityRegistry
    {
        public const ulong NoOwnerKey = 0UL;

        private readonly Dictionary<string, ulong> _ownerKeysByGuid =
            new Dictionary<string, ulong>(StringComparer.Ordinal);
        private ulong _nextOwnerKey = 1UL;

        public ulong NextOwnerKey => _nextOwnerKey;
        public int Count => _ownerKeysByGuid.Count;
        public IReadOnlyDictionary<string, ulong> Entries => _ownerKeysByGuid;

        public bool TryGetOrCreateOwnerKey(string guid, out ulong ownerKey)
        {
            ownerKey = NoOwnerKey;
            if (!PlayerGuidRules.TryNormalize(guid, out string normalizedGuid))
            {
                return false;
            }

            if (_ownerKeysByGuid.TryGetValue(normalizedGuid, out ownerKey))
            {
                return true;
            }

            if (_nextOwnerKey == NoOwnerKey)
            {
                return false;
            }

            ownerKey = _nextOwnerKey;
            _ownerKeysByGuid.Add(normalizedGuid, ownerKey);
            _nextOwnerKey = _nextOwnerKey == ulong.MaxValue ? NoOwnerKey : _nextOwnerKey + 1UL;
            return true;
        }

        public bool TryGetOwnerKey(string guid, out ulong ownerKey)
        {
            ownerKey = NoOwnerKey;
            if (!PlayerGuidRules.TryNormalize(guid, out string normalizedGuid))
            {
                return false;
            }

            return _ownerKeysByGuid.TryGetValue(normalizedGuid, out ownerKey);
        }

        public void Clear()
        {
            _ownerKeysByGuid.Clear();
            _nextOwnerKey = 1UL;
        }
    }
}
