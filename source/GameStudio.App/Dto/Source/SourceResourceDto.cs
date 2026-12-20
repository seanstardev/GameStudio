using System;

namespace GameStudio.App
{
    /// <summary>Identifies a source resource and its size for inclusion in a request.</summary>
    internal sealed record SourceResourceDto
    {
        public string Uid { get; }
        public string Path { get; }
        public int Bytes { get; }
        public int Lines { get; }

        public SourceResourceDto(string uid, string path, int bytes, int lines)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(uid);
            ArgumentException.ThrowIfNullOrWhiteSpace(path);
            ArgumentOutOfRangeException.ThrowIfNegative(bytes);
            ArgumentOutOfRangeException.ThrowIfNegative(lines);
            Uid = uid;
            Path = path;
            Bytes = bytes;
            Lines = lines;
        }
    }
}
