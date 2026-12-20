using System;
using System.Collections.Generic;
using System.Linq;

namespace GameStudio.Core.Response
{
    /// <summary>Groups the resource material returned for one request.</summary>
    public sealed class ResourceReplyDto
    {
        public string Name { get; }
        public string Description { get; }
        public IReadOnlyList<ResourcePayloadFileDto> Files { get; }

        internal ResourceReplyDto(string name, string description, IEnumerable<ResourcePayloadFileDto> files)
        {
            Name = name
                ?? throw new ArgumentNullException(nameof(name));

            Description = description
                ?? throw new ArgumentNullException(nameof(description));

            Files = Array.AsReadOnly((files
                ?? throw new ArgumentNullException(nameof(files))).ToArray());
        }
    }
}
