namespace GameStudio.App
{
    /// <summary>Supplies the evidence captured during a particular response scan.</summary>
    internal interface IDiffReadContextSource
    {
        DiffReadContextDto? GetReadContext(string diffId);
    }
}
