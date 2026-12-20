using System;

namespace GameStudio.Engine
{
    internal sealed class ProjectSeedFileDto
    {
        internal string Source { get; }
        internal string Target { get; }
        internal string Hash { get; }
        internal long Bytes { get; }

        internal ProjectSeedFileDto(string source, string target, string hash, long bytes)
        {
            Source = source
                ?? throw new ArgumentNullException(nameof(source));

            Target = target
                ?? throw new ArgumentNullException(nameof(target));

            Hash = hash
                ?? throw new ArgumentNullException(nameof(hash));

            Bytes = bytes;
        }
    }
}
