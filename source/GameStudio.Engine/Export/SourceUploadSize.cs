using System;
using System.Collections.Generic;

namespace GameStudio.Engine
{
    /// <summary>Checks the size and part limits applied to an outgoing project upload.</summary>
    public static class SourceUploadSize
    {
        public const int MaximumParts = 9999;
        public const int RecommendedBytes = 100000;

        public static IReadOnlyList<int?> Steps { get; } = Array.AsReadOnly(new int?[]
        {
            25000,
            50000,
            RecommendedBytes,
            200000,
            400000,
            800000,
            1600000,
            null
        });

        public static void Validate(int? bytes)
        {
            if (bytes.HasValue && (bytes.Value < 4096 || bytes.Value > 67108864))
                throw new ArgumentOutOfRangeException(nameof(bytes), "A part size must be between 4 KiB and 64 MiB, or Full file.");
        }
    }
}
