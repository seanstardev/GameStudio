namespace GameStudio.Engine
{
    /// <summary>Supplies identifiers without coupling Engine operations to a particular generator.</summary>
    public interface IEngineIdentitySource
    {
        string NewId();
    }
}
