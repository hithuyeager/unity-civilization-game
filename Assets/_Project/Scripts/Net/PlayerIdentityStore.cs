using System;
using System.IO;
using System.Text;

namespace Civilization.Net
{
    public static class PlayerIdentityStore
    {
        private const string FilePrefix = "player-id-";
        private const string FileSuffix = ".guid";
        private const string DefaultProfile = "default";

        public static bool LoadOrCreateGuid(
            string persistentDataPath,
            string profile,
            out string guid,
            out string error)
        {
            guid = null;
            error = "";
            if (string.IsNullOrWhiteSpace(persistentDataPath))
            {
                error = "The persistent data path is empty.";
                return false;
            }

            try
            {
                Directory.CreateDirectory(persistentDataPath);
                string path = Path.Combine(
                    persistentDataPath,
                    FilePrefix + SanitizeProfile(profile) + FileSuffix);

                if (File.Exists(path))
                {
                    string existing = File.ReadAllText(path, Encoding.UTF8);
                    if (PlayerGuidRules.TryNormalize(existing, out string normalized, out _))
                    {
                        guid = normalized;
                        if (!string.Equals(existing.Trim(), normalized, StringComparison.Ordinal))
                        {
                            File.WriteAllText(path, normalized, Encoding.UTF8);
                        }

                        return true;
                    }
                }

                string created = Guid.NewGuid().ToString("N");
                if (!PlayerGuidRules.TryNormalize(created, out string createdNormalized, out string guidError))
                {
                    error = guidError;
                    return false;
                }

                File.WriteAllText(path, createdNormalized, Encoding.UTF8);
                guid = createdNormalized;
                return true;
            }
            catch (Exception exception)
            {
                error = exception.Message;
                guid = null;
                return false;
            }
        }

        public static string SanitizeProfile(string profile)
        {
            if (string.IsNullOrWhiteSpace(profile))
            {
                return DefaultProfile;
            }

            string trimmed = profile.Trim();
            var builder = new StringBuilder(trimmed.Length);
            for (int i = 0; i < trimmed.Length; i++)
            {
                char c = trimmed[i];
                bool isLetter = (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z');
                bool isDigit = c >= '0' && c <= '9';
                if (isLetter || isDigit || c == '_' || c == '-')
                {
                    builder.Append(char.ToLowerInvariant(c));
                }
                else
                {
                    builder.Append('_');
                }
            }

            string safe = builder.ToString();
            return string.IsNullOrEmpty(safe) ? DefaultProfile : safe;
        }
    }
}
