using System;
using System.Text.RegularExpressions;

namespace GameStudio.Engine
{
    /// <summary>Checks record paths and revisions at the storage boundary.</summary>
    internal static class RecordValidation
    {
        internal const int MaximumRecordBytes = 2 * 1024 * 1024;

        internal static string Path(string kind, string key)
        {
            if (kind == null)
                throw new ArgumentNullException(nameof(kind));
            if (key == null)
                throw new ArgumentNullException(nameof(key));
            if (kind != "data" && kind != "user")
                throw new ArgumentException(
                    "Use data or user.", nameof(kind));
            if (Regex.IsMatch(key, "\\A[a-z0-9][a-z0-9_-]{0,63}\\z", RegexOptions.CultureInvariant) == false
                || Regex.IsMatch(key, "\\A(con|prn|aux|nul|com[0-9]|lpt[0-9])\\z", RegexOptions.CultureInvariant))
                throw new ArgumentException(
                    "Record keys must be filename-safe lowercase letters, digits, hyphens or underscores.", nameof(key));

            return kind == "data"
                ? "data/" + key + ".json"
                : "user/" + key + ".json";
        }

        internal static void Revision(string? expected)
        {
            if (expected != null && expected.Length == 0)
                throw new ArgumentException(
                    "Supply the read revision, or null for a missing record.", nameof(expected));
        }
    }
}
