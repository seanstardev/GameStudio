using System.Threading;
using System.Threading.Tasks;

namespace GameStudio.Engine
{
    /// <summary>Prepares changes to authored game data for Engine validation.</summary>
    public interface IDataSavePlanner
    {
        Task<string> PlanDataAsync(DataSaveRequestDto request, CancellationToken cancellation);
    }
}
