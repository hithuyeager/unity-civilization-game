using System;

namespace Civilization.Net
{
    public static class PlayerGuidRules
    {
        public static bool TryNormalize(string raw, out string normalizedGuid, out string error)
        {
            normalizedGuid = null;
            if (string.IsNullOrWhiteSpace(raw))
            {
                error = "GUID is required.";
                return false;
            }

            if (!Guid.TryParse(raw.Trim(), out Guid parsed) || parsed == Guid.Empty)
            {
                error = "GUID is invalid.";
                return false;
            }

            normalizedGuid = parsed.ToString("N");
            error = "";
            return true;
        }

        public static bool TryNormalize(string raw, out string normalizedGuid)
        {
            return TryNormalize(raw, out normalizedGuid, out _);
        }
    }
}
