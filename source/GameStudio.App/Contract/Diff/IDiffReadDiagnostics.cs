namespace GameStudio.App
{
    /// <summary>Exposes the diagnostic result of the most recent response read.</summary>
    internal interface IDiffReadDiagnostics
    {
        DiffReadStatusDto? LastDiffRead { get; }
    }
}
