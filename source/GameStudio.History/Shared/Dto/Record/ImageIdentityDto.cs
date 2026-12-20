using System;
using System.Text.RegularExpressions;

namespace GameStudio.History
{
    public sealed class ImageIdentityDto
    {
        public int Bytes { get; }
        public string Sha256 { get; }

        public ImageIdentityDto(int bytes, string sha256)
        {
            if (bytes < 0 || bytes > HistoryLimits.ImageBytes)
                throw new ArgumentOutOfRangeException(nameof(bytes));
            if (sha256 == null)
                throw new ArgumentNullException(nameof(sha256));
            if (Regex.IsMatch(sha256, "\\A[0-9a-f]{64}\\z") == false)
                throw new ArgumentException(
                    "A lowercase SHA-256 is required.", nameof(sha256));

            Bytes = bytes;
            Sha256 = sha256;
        }

        public static ImageIdentityDto From(byte[] bytes)
        {
            if (bytes == null)
                throw new ArgumentNullException(nameof(bytes));

            if (bytes.Length > HistoryLimits.ImageBytes)
                throw new ArgumentOutOfRangeException(nameof(bytes));

            return new ImageIdentityDto(bytes.Length, HistoryIdentity.Sha256(bytes));
        }
    }
}
