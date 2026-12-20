using System;

namespace GameStudio.Engine
{
    public sealed class CheckpointInfoDto
    {
        public string Folder { get; }
        public long Number { get; }
        public string GameName { get; }
        public string Tag { get; }
        public string Description { get; }
        public DateTimeOffset CreatedAt { get; }
        public DateTimeOffset ModifiedAt { get; }
        public long Bytes { get; }
        public long GameBytes { get; }
        public int HistoryCount { get; }
        public string StateHash { get; }

        internal CheckpointInfoDto(string folder, long number, string name, string tag, string description,
            DateTimeOffset created, DateTimeOffset modified, long bytes, long gameBytes, int historyCount, string stateHash)
        {
            Folder = folder;
            Number = number;
            GameName = name;
            Tag = tag;
            Description = description;
            CreatedAt = created;
            ModifiedAt = modified;
            Bytes = bytes;
            GameBytes = gameBytes;
            HistoryCount = historyCount;
            StateHash = stateHash;
        }
    }
}
