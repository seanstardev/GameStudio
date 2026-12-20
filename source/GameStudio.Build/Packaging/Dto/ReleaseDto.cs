namespace GameStudio.Build
{
    /// <summary>Release selected and hashed by the Engine checkpoint reader.</summary>
    internal sealed record ReleaseDto(string Project, string Folder, string Game, string Snap);
}
