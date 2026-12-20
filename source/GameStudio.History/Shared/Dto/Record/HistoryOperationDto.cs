namespace GameStudio.History
{
    public sealed class HistoryOperationDto
    {
        public string Operation { get; }
        public string Path { get; }
        public string Description { get; }
        public string? Uid { get; }

        public HistoryOperationDto(string operation, string path, string description, string? uid = null)
        {
            Operation = HistoryIdentity.Required(operation, nameof(operation), 64);
            Path = HistoryIdentity.Required(path, nameof(path));

            Description = description
                ?? throw new System.ArgumentNullException(nameof(description));

            Uid = uid;
        }
    }
}
