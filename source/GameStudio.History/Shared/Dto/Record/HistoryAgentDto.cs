namespace GameStudio.History
{
    public sealed class HistoryAgentDto
    {
        public string Name { get; }
        public string? Id { get; }
        public string? Url { get; }
        public string? IconSource { get; }

        public HistoryAgentDto(string name, string? id = null, string? url = null, string? iconSource = null)
        {
            Name = HistoryIdentity.Required(name, nameof(name));
            Id = id;
            Url = url;
            IconSource = iconSource;
        }
    }
}
