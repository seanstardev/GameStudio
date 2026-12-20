using System;
using System.Collections.Generic;
using System.Linq;

namespace GameStudio.Engine
{
    public sealed class ResourceBundleDto
    {
        public string Id { get; }
        public string Name { get; }
        public string Description { get; }
        public string Agent { get; }
        public DateTimeOffset CreatedAt { get; }
        public string Directory { get; }
        public string Scope { get; }
        public IReadOnlyList<ResourceFileDto> Files { get; }
        public bool IsStartingPoint { get; }

        internal ResourceBundleDto(string id, string name, string description, string agent,
            DateTimeOffset createdAt, string directory, string scope, IEnumerable<ResourceFileDto> files, bool isStartingPoint = false)
        {
            Id = id
                ?? throw new ArgumentNullException(nameof(id));

            Name = name
                ?? throw new ArgumentNullException(nameof(name));

            Description = description
                ?? throw new ArgumentNullException(nameof(description));

            Agent = agent
                ?? throw new ArgumentNullException(nameof(agent));

            Directory = directory
                ?? throw new ArgumentNullException(nameof(directory));

            Scope = scope
                ?? throw new ArgumentNullException(nameof(scope));

            CreatedAt = createdAt;
            IsStartingPoint = isStartingPoint;

            Files = Array.AsReadOnly((files
                ?? throw new ArgumentNullException(nameof(files))).ToArray());
        }
    }
}
