using System;
using System.Collections.Generic;
using System.Linq;

namespace GameStudio.App
{
    /// <summary>Captures the ordered agents and tags available to the workspace.</summary>
    internal sealed record AgentCatalogDto
    {
        public IReadOnlyList<AgentDefinitionDto> Agents { get; }
        public IReadOnlyList<string> Tags { get; }

        public AgentCatalogDto(IEnumerable<AgentDefinitionDto> agents, IEnumerable<string> tags)
        {
            ArgumentNullException.ThrowIfNull(agents);
            ArgumentNullException.ThrowIfNull(tags);
            var ownedAgents = agents.ToArray();
            var ownedTags = tags.ToArray();
            if (ownedAgents.Any(agent => agent == null) || ownedTags.Any(tag => string.IsNullOrWhiteSpace(tag)))
                throw new ArgumentException(
                    "Agent catalogs must not contain null agents or empty tags.");

            Agents = Array.AsReadOnly(ownedAgents);
            Tags = Array.AsReadOnly(ownedTags);
        }
    }
}
