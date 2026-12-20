using System;
using System.IO;
using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace GameStudio.History
{
    /// <summary>Computes and verifies the identities used to link history records.</summary>
    public static class HistoryIdentity
    {
        public static string Sha256(byte[] bytes)
        {
            if (bytes == null)
                throw new ArgumentNullException(nameof(bytes));

            using var algorithm = SHA256.Create();
            var hash = algorithm.ComputeHash(bytes);

            return BitConverter.ToString(hash).Replace("-", "").ToLowerInvariant();
        }

        internal static string Required(string value, string name, int maximum = 4096)
        {
            if (value == null)
                throw new ArgumentNullException(name);
            if (string.IsNullOrWhiteSpace(value) || value.Length > maximum)
                throw new ArgumentException(
                    "A bounded nonempty value is required.", name);

            return value;
        }

        internal static string Identifier(string value, string name)
        {
            Required(value, name, 128);

            if (Regex.IsMatch(value, "\\A[a-zA-Z0-9_-]+\\z") == false)
                throw new ArgumentException(
                    "Invalid history identifier.", name);

            return value;
        }

        internal static void Verify(byte[] bytes, int length, string hash)
        {
            if (bytes.Length != length || Sha256(bytes) != hash)
                throw new InvalidDataException(
                    "History content length or SHA-256 does not match.");
        }
    }
}
