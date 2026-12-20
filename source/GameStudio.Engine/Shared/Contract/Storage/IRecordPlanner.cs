namespace GameStudio.Engine
{
    /// <summary>Combines the planning operations required for authored data and player saves.</summary>
    public interface IRecordPlanner : IUserSavePlanner, IDataSavePlanner
    {
    }
}
