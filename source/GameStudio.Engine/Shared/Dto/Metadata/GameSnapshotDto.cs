using System;

namespace GameStudio.Engine
{
    public sealed class GameSnapshotDto
    {
        public string Path { get; }
        public DateTimeOffset TakenAtUtc { get; }
        public long Bytes { get; }
        public bool IsLatest
            => Path == "snap.png";

        internal GameSnapshotDto(string path, DateTimeOffset takenAtUtc, long bytes)
        {
            Path = path
                ?? throw new ArgumentNullException(nameof(path));

            TakenAtUtc = takenAtUtc;
            Bytes = bytes;
        }
    }
}
