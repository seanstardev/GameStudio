namespace GameStudio.App
{
    /// <summary>Summarises the files and edits a proposed update would affect.</summary>
    internal sealed record UpdatePreviewDto(string Description, int FileCount, int ChangeCount, bool ChangesData);
}
