using System;

namespace GameStudio.Engine
{
    public sealed class HistoryAgentDto
    {
        public string Name { get; }
        public string? Id { get; }
        public string? Url { get; }
        public string? IconSource { get; }

        public HistoryAgentDto(string name, string? id = null, string? url = null, string? iconSource = null)
        {
            if (name == null)
                throw new ArgumentNullException(nameof(name));
            if (string.IsNullOrWhiteSpace(name))
                throw new ArgumentException("An agent name is required.", nameof(name));

            Name = name;
            Id = id;
            Url = url;
            IconSource = iconSource;
        }
    }
}
