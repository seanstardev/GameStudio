using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace GameStudio.Engine
{
    /// <summary>Validates project names and proposes unused names for copies.</summary>
    public static class ProjectNamePolicy
    {
        public static void Validate(string name)
        {
            ValidateEntry(name);

            if (IsReserved(name))
                throw new ArgumentException(
                    "This name is reserved for workspace coordination or recovery.", nameof(name));
        }

        public static string SuggestCopyName(string name, IEnumerable<string> existingNames)
        {
            Validate(name);
            if (existingNames == null)
                throw new ArgumentNullException(nameof(existingNames));
            var existing = new HashSet<string>(existingNames, StringComparer.OrdinalIgnoreCase);
            for (long number = 2; number <= (long)existing.Count + 2; number++)
            {
                var suffix = " (" + number.ToString(System.Globalization.CultureInfo.InvariantCulture) + ")";
                var stem = name.Substring(0, Math.Min(name.Length, 80 - suffix.Length)).TrimEnd(' ', '.');
                var candidate = stem + suffix;
                if (existing.Contains(candidate) == false)
                    return candidate;
            }

            throw new InvalidOperationException("No available game name could be suggested.");
        }

        public static bool IsReserved(string name)
        {
            if (name == null)
                throw new ArgumentNullException(nameof(name));

            return name.Equals(".none", StringComparison.OrdinalIgnoreCase)
                || name.StartsWith(".new-game-", StringComparison.OrdinalIgnoreCase)
                || name.StartsWith(".rename-", StringComparison.OrdinalIgnoreCase);
        }

        internal static void ValidateEntry(string name)
        {
            if (name == null)
                throw new ArgumentNullException(nameof(name));

            if (name.Length == 0 || name.Length > 80 || name != name.Trim() || name == "." || name == ".."
                || Regex.IsMatch(name, "[<>:\"/\\\\|?*\\x00-\\x1f\\x7f]") || name.EndsWith(".", StringComparison.Ordinal)
                || Regex.IsMatch(name, "\\A(con|prn|aux|nul|com[0-9¹²³]|lpt[0-9¹²³])(?:\\.|\\z)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
                throw new ArgumentException(
                    "Use a filename-safe game name of 1–80 characters, without reserved names or trailing spaces/dots.", nameof(name));
        }
    }
}
