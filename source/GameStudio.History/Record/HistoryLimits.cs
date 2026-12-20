namespace GameStudio.History
{
    /// <summary>Defines the size limits enforced when reading or writing history.</summary>
    public static class HistoryLimits
    {
        public const int ImageBytes = 64 * 1024 * 1024;
        public const int OriginalPatchBytes = 8 * 1024 * 1024;
        public const int PayloadBytes = 72 * 1024 * 1024;
        public const int XmlBytes = 224 * 1024 * 1024;
        public const int MetadataBytes = 1024 * 1024;
    }
}
