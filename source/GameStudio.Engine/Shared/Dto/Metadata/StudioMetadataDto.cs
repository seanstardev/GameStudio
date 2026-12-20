using System;
using System.Collections.Generic;
using System.Linq;

namespace GameStudio.Engine
{
    public sealed class StudioMetadataDto
    {
        public string? LastAgent { get; }
        public bool IncludeScreenshot { get; }
        public bool ResourceMode { get; }
        public IReadOnlyDictionary<string, string> Bindings { get; }
        public IReadOnlyList<string> AppliedHashes { get; }
        public IReadOnlyDictionary<string, AgentPageDto> AgentPages { get; }
        public ProjectCreationDto? Creation { get; }

        internal StudioMetadataDto(string? lastAgent, IDictionary<string, string> bindings, IEnumerable<string> hashes,
            bool includeScreenshot = true, IEnumerable<AgentPageDto>? agentPages = null, ProjectCreationDto? creation = null, bool resourceMode = true)
        {
            LastAgent = lastAgent;
            IncludeScreenshot = includeScreenshot;
            ResourceMode = resourceMode;
            Creation = creation;

            if (bindings == null)
                throw new ArgumentNullException(nameof(bindings));
            if (hashes == null)
                throw new ArgumentNullException(nameof(hashes));

            Bindings = new System.Collections.ObjectModel.ReadOnlyDictionary<string, string>(new Dictionary<string, string>(bindings, StringComparer.Ordinal));
            AppliedHashes = Array.AsReadOnly(hashes.ToArray());

            var pages = agentPages
                ?? Enumerable.Empty<AgentPageDto>();

            AgentPages = new System.Collections.ObjectModel.ReadOnlyDictionary<string, AgentPageDto>(
                pages.ToDictionary(page => page.AgentId, StringComparer.Ordinal));
        }
    }
}
