using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace GameStudio.Engine
{
    /// <summary>Checks the deletion target and performs the explicitly selected removal operation.</summary>
    internal sealed class WorkspaceDeleter
    {
        private readonly IWorkspaceStorage _storage;

        internal WorkspaceDeleter(IWorkspaceStorage storage)
        {
            _storage = storage
                  ?? throw new ArgumentNullException(nameof(storage));
        }

        internal async Task<WorkspaceMutationResultDto> DeleteAsync(string name, string expectedHash, int expectedCheckpointCount, CancellationToken cancellation, bool permanently = false)
        {
            IWorkspaceMutation? mutation = null;
            IWorkspaceLease? lease = null;
            Exception? operationError = null;
            var attempted = false;
            var result = new WorkspaceMutationResultDto(MutationOutcomeEnum.NotApplied, name, null, expectedHash, Array.Empty<string>());

            try
            {
                mutation = await _storage.AcquireMutationAsync(cancellation).ConfigureAwait(false);
                var entry = await WorkspaceRules.FindAsync(_storage, name, cancellation).ConfigureAwait(false);
                lease = await _storage.AcquireProjectLeaseAsync(entry.Name, true, cancellation).ConfigureAwait(false);

                var bytes = await _storage.ReadGameAsync(entry.Name, cancellation).ConfigureAwait(false)
                      ?? throw new FileNotFoundException(
                          "The selected game is missing.");

                if (ContentIdentity.Hash(bytes) != expectedHash)
                    throw new IOException(
                        "The game changed after confirmation. Open it and confirm deletion again.");
                cancellation.ThrowIfCancellationRequested();
                attempted = true;
                if (permanently)
                    await mutation.DeletePermanentlyAsync(entry.Name, expectedHash, expectedCheckpointCount, CancellationToken.None).ConfigureAwait(false);
                else
                    await mutation.RecycleAsync(entry.Name, expectedHash, expectedCheckpointCount, CancellationToken.None).ConfigureAwait(false);
                var entries = await _storage.ListAsync(CancellationToken.None).ConfigureAwait(false);
                if (entries.Any(item => string.Equals(item.Name, entry.Name, StringComparison.OrdinalIgnoreCase)))
                    throw new IOException(
                        "The deletion operation did not remove the game folder.");
                result = new WorkspaceMutationResultDto(MutationOutcomeEnum.Committed, name, null, expectedHash, Array.Empty<string>());

                return result;
            }
            catch (Exception error)
            {
                operationError = error;
                if (attempted == false)
                    throw;

                try
                {
                    var entries = await _storage.ListAsync(CancellationToken.None).ConfigureAwait(false);
                    var remains = entries.Any(item => string.Equals(item.Name, name, StringComparison.OrdinalIgnoreCase));

                    result = new WorkspaceMutationResultDto(remains
                        ? MutationOutcomeEnum.RecoveryRequired
                        : MutationOutcomeEnum.CommittedWithWarning, name, null, expectedHash, remains
                            ? new[] { name }
                            : Array.Empty<string>());
                }
                catch (Exception probeError)
                {
                    operationError = new AggregateException(error, probeError);
                    result = new WorkspaceMutationResultDto(MutationOutcomeEnum.RecoveryRequired, name, null, expectedHash, new[] { name }, false);
                }

                throw new WorkspaceMutationException(result, operationError);
            }
            finally
            {
                await WorkspaceRules.ReleaseAllAsync(result, operationError, lease, mutation).ConfigureAwait(false);
            }
        }
    }
}
