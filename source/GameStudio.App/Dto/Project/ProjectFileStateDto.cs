namespace GameStudio.App
{
    /// <summary>Describes the current game selection and whether its source can be exported.</summary>
    internal sealed record ProjectFileStateDto(string GamePath, string Name, bool HasProject, bool CanExport);
}
