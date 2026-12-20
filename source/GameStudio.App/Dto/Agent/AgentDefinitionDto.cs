using System;
using System.Collections.Generic;
using System.Linq;

namespace GameStudio.App
{
    /// <summary>Describes a configured agent, including its availability, instructions and upload preferences.</summary>
    internal sealed record AgentDefinitionDto
    {
        public string Id { get; }
        public string Name { get; }
        public string IconSource { get; }
        public string Url { get; }
        public string Description { get; }
        public bool Disabled { get; }
        public string DisabledReason { get; }
        public string UsageInstruction { get; }
        public string Notes { get; }
        public AgentRatingsDto Ratings { get; }
        public AgentDiffFormatEnum DiffFormat { get; }
        public int? MaxProjectPartBytes { get; }
        public bool PreferForResources { get; init; }
        public IReadOnlyList<string> Tags { get; }

        public AgentDefinitionDto(string id, string name, string iconSource, string url, string description,
            bool disabled, string disabledReason, IEnumerable<string> tags)
            : this(id, name, iconSource, url, description, disabled, disabledReason, tags, "", "", null)
        {
        }

        public AgentDefinitionDto(
            string id,
            string name,
            string iconSource,
            string url,
            string description,
            bool disabled,
            string disabledReason,
            IEnumerable<string> tags,
            string usageInstruction,
            string notes,
            AgentRatingsDto? ratings)
            : this(id, name, iconSource, url, description, disabled, disabledReason, tags, usageInstruction, notes, ratings, AgentDiffFormatEnum.Default)
        {
        }

        public AgentDefinitionDto(string id, string name, string iconSource, string url, string description,
            bool disabled, string disabledReason, IEnumerable<string> tags, string usageInstruction, string notes,
            AgentRatingsDto? ratings, AgentDiffFormatEnum diffFormat)
            : this(id, name, iconSource, url, description, disabled, disabledReason, tags, usageInstruction, notes, ratings, diffFormat, null)
        {
        }

        public AgentDefinitionDto(string id, string name, string iconSource, string url, string description,
            bool disabled, string disabledReason, IEnumerable<string> tags, string usageInstruction, string notes,
            AgentRatingsDto? ratings, AgentDiffFormatEnum diffFormat, int? maxProjectPartBytes)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(id);
            ArgumentException.ThrowIfNullOrWhiteSpace(name);
            ArgumentNullException.ThrowIfNull(iconSource);
            ArgumentNullException.ThrowIfNull(url);
            ArgumentNullException.ThrowIfNull(description);
            ArgumentNullException.ThrowIfNull(disabledReason);
            ArgumentNullException.ThrowIfNull(usageInstruction);
            ArgumentNullException.ThrowIfNull(notes);
            ArgumentNullException.ThrowIfNull(tags);
            if (Enum.IsDefined(diffFormat) == false)
                throw new ArgumentOutOfRangeException(nameof(diffFormat));
            var ownedTags = tags.ToArray();
            if (ownedTags.Any(tag => string.IsNullOrWhiteSpace(tag)))
                throw new ArgumentException(
                    "Agent tags must not be empty.");

            GameStudio.Engine.SourceUploadSize.Validate(maxProjectPartBytes);
            MaxProjectPartBytes = maxProjectPartBytes;
            Id = id;
            Name = name;
            IconSource = iconSource;
            Url = url;
            Description = description;
            Disabled = disabled;
            DisabledReason = disabledReason;
            UsageInstruction = usageInstruction;
            Notes = notes;
            DiffFormat = diffFormat;

            Ratings = ratings
                ?? new AgentRatingsDto();

            Tags = Array.AsReadOnly(ownedTags);
        }
    }
}
