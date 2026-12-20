using System.Threading;
using System.Threading.Tasks;

namespace GameStudio.Engine
{
    // An unavailable planner fails the operation before filesystem admission.
    /// <summary>Prepares player data for the private save path.</summary>
    public interface IUserSavePlanner
    {
        Task<string> PlanUserAsync(UserSaveRequestDto request, CancellationToken cancellation);
    }
}
