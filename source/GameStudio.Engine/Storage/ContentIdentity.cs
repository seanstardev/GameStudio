using System;
using System.Security.Cryptography;
using System.Text;
using GameStudio.Core.Response;

namespace GameStudio.Engine
{
    /// <summary>Calculates identities used to compare stored content.</summary>
    public static class ContentIdentity
    {
        public static string Hash(byte[] bytes)
        {
            if (bytes == null)
                throw new ArgumentNullException(nameof(bytes));

            using var algorithm = SHA256.Create();
            var digest = algorithm.ComputeHash(bytes);

            return Hex(digest);
        }

        internal static string Hex(byte[] digest)
        {
            var result = new StringBuilder(digest.Length * 2);

            foreach (var value in digest)
                result.Append(value.ToString("x2", System.Globalization.CultureInfo.InvariantCulture));

            return result.ToString();
        }

        public static string EditHash(string body)
        {
            if (body == null)
                throw new ArgumentNullException(nameof(body));

            var normalized = PatchResponse.WithoutSummary(PatchParser.ResponseBody(body)).TrimEnd('\n');

            return Hash(Encoding.UTF8.GetBytes(normalized));
        }
    }
}
