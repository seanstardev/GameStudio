using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace GameStudio.Engine
{
    /// <summary>Checks the source identity and destination availability before moving a project.</summary>
    internal sealed class WorkspaceRenamer
    {
        private readonly IWorkspaceStorage _storage;
        private readonly IEngineIdentitySource _identities;

        internal WorkspaceRenamer(IWorkspaceStorage storage, IEngineIdentitySource identities)
        {
            _storage = storage
                ?? throw new ArgumentNullException(nameof(storage));

            _identities = identities
                ?? throw new ArgumentNullException(nameof(identities));
        }

        internal async Task<WorkspaceMutationResultDto> RenameAsync(string requested, string destination, string? expectedHash, CancellationToken cancellation)
        {
            IWorkspaceMutation? mutation = null;
            IWorkspaceLease? sourceLease = null;
            IWorkspaceLease? targetLease = null;
            Exception? operationError = null;
            var source = requested;
            var staging = WorkspaceRules.Staging(".rename-", _identities);
            byte[]? bytes = null;
            var attempted = false;
            var result = new WorkspaceMutationResultDto(MutationOutcomeEnum.NotApplied, destination, source, null, Array.Empty<string>());

            try
            {
                mutation = await _storage.AcquireMutationAsync(cancellation).ConfigureAwait(false);
                var entry = await WorkspaceRules.FindAsync(_storage, requested, cancellation).ConfigureAwait(false);
                source = entry.Name;

                await WorkspaceRules.AvailableAsync(_storage, destination, source, cancellation).ConfigureAwait(false);
                sourceLease = await _storage.AcquireProjectLeaseAsync(source, true, cancellation).ConfigureAwait(false);

                if (string.Equals(source, destination, StringComparison.OrdinalIgnoreCase) == false)
                    targetLease = await _storage.AcquireProjectLeaseAsync(destination, true, cancellation).ConfigureAwait(false);

                bytes = await _storage.ReadGameAsync(source, cancellation).ConfigureAwait(false)
                    ?? throw new FileNotFoundException(
                        "The project game is missing.");

                WorkspaceRules.ValidateGame(bytes, cancellation);
                var hash = ContentIdentity.Hash(bytes);

                if (expectedHash != null && expectedHash != hash)
                    throw new IOException(
                        "The project changed before rename; no directory move was admitted.");

                result = new WorkspaceMutationResultDto(MutationOutcomeEnum.NotApplied, destination, source, hash, Array.Empty<string>());

                if (source == destination)
                {
                    result = new WorkspaceMutationResultDto(MutationOutcomeEnum.Unchanged, destination, source, hash, Array.Empty<string>());

                    return result;
                }

                await WorkspaceRules.AvailableAsync(_storage, staging, null, cancellation).ConfigureAwait(false);
                cancellation.ThrowIfCancellationRequested();
                attempted = true;

                if (string.Equals(source, destination, StringComparison.OrdinalIgnoreCase))
                {
                    await mutation.MoveAsync(source, staging, CancellationToken.None).ConfigureAwait(false);

                    await mutation.MoveAsync(staging, destination, CancellationToken.None).ConfigureAwait(false);
                }
                else
                {
                    await mutation.MoveAsync(source, destination, CancellationToken.None).ConfigureAwait(false);
                }

                if (await WorkspaceRules.ExactAsync(_storage, destination, bytes).ConfigureAwait(false) == false)
                    throw new IOException(
                        "Renamed project verification failed.");

                result = new WorkspaceMutationResultDto(MutationOutcomeEnum.Committed, destination, source, hash, Array.Empty<string>());

                return result;
            }
            catch (Exception error)
            {
                operationError = error;

                if (attempted == false)
                    throw;

                var outcome = MutationOutcomeEnum.RecoveryRequired;
                IReadOnlyList<string> recovery = new[] { source, staging, destination };
                var locationsVerified = false;

                try
                {
                    recovery = await WorkspaceRules.PresentAsync(_storage, source, staging, destination).ConfigureAwait(false);
                    locationsVerified = true;

                    if (recovery.Contains(destination) && recovery.Contains(source) == false && recovery.Contains(staging) == false
                        && await WorkspaceRules.ExactAsync(_storage, destination, bytes!).ConfigureAwait(false))
                    {
                        outcome = MutationOutcomeEnum.CommittedWithWarning;
                        recovery = Array.Empty<string>();
                    }
                    else if (recovery.Count == 1 && recovery.Contains(staging))
                    {
                        await mutation!.MoveAsync(staging, source, CancellationToken.None).ConfigureAwait(false);

                        if (await WorkspaceRules.ExactAsync(_storage, source, bytes!).ConfigureAwait(false))
                        {
                            outcome = MutationOutcomeEnum.NotApplied;
                            recovery = Array.Empty<string>();
                        }
                    }
                    else if (recovery.Count == 1 && recovery.Contains(source)
                        && await WorkspaceRules.ExactAsync(_storage, source, bytes!).ConfigureAwait(false))
                    {
                        outcome = MutationOutcomeEnum.NotApplied;
                        recovery = Array.Empty<string>();
                    }
                }
                catch (Exception recoveryError)
                {
                    operationError = new AggregateException(error, recoveryError);

                    try
                    {
                        recovery = await WorkspaceRules.PresentAsync(_storage, source, staging, destination).ConfigureAwait(false);
                        locationsVerified = true;

                        if (recovery.Count == 1 && recovery.Contains(source)
                            && await WorkspaceRules.ExactAsync(_storage, source, bytes!).ConfigureAwait(false))
                        {
                            outcome = MutationOutcomeEnum.NotApplied;
                            recovery = Array.Empty<string>();
                        }
                    }
                    catch (Exception probeError)
                    {
                        operationError = new AggregateException(operationError, probeError);
                        recovery = new[] { source, staging, destination };
                        locationsVerified = false;
                    }
                }

                result = new WorkspaceMutationResultDto(outcome, destination, source, result.SourceHash, recovery, locationsVerified);

                throw new WorkspaceMutationException(result, operationError);
            }
            finally
            {
                await WorkspaceRules.ReleaseAllAsync(result, operationError, targetLease, sourceLease, mutation).ConfigureAwait(false);
            }
        }
    }
}
