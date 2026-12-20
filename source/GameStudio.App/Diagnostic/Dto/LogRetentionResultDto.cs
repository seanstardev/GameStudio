namespace GameStudio.App
{
    internal sealed record LogRetentionResultDto(int FilesBefore, long BytesBefore, int FilesAfter,
        long BytesAfter, int DeletedFiles, long DeletedBytes, int SkippedFiles, string? Error);
}
