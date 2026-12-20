using System.Threading;
using System.Threading.Tasks;
using GameStudio.Engine;

namespace GameStudio.App
{
    /// <summary>Validates a proposed patch and exposes the separate operation that applies it.</summary>
    internal interface IDiffCandidateValidator
    {
        // True only when ApplyDiffAsync validates current source under the engine write lease.
        bool ValidatesDuringApply
            => false;

        Task<DiffValidationDto> ValidateDiffAsync(string diffId, string patch, CancellationToken cancellation);
        Task<string> ApplyDiffAsync(string diffId, string patch, string projectName);
        Task<string> ApplyAgentDiffAsync(string diffId, string patch, string projectName, HistoryAgentDto? agent)
            => ApplyDiffAsync(diffId, patch, projectName);
    }
}
