using System;
using System.Collections.Generic;
using System.Linq;

namespace GameStudio.Engine
{
    public sealed class GameResourceDto
    {
        public string Uid { get; }
        public string Path { get; }
        public string MediaType { get; }
        public string Text { get; }
        public IReadOnlyList<string> Lines { get; }

        public GameResourceDto(string uid, string path, string mediaType, IEnumerable<string> lines)
        {
            Uid = uid
                ?? throw new ArgumentNullException(nameof(uid));

            Path = path
                ?? throw new ArgumentNullException(nameof(path));

            MediaType = mediaType
                ?? throw new ArgumentNullException(nameof(mediaType));

            if (lines == null)
                throw new ArgumentNullException(nameof(lines));

            var copy = lines.ToArray();

            if (copy.Any(line => line == null))
                throw new ArgumentException(
                    "Resource lines cannot contain null.", nameof(lines));

            Lines = Array.AsReadOnly(copy);
            Text = string.Join("\n", copy);
        }
    }
}
