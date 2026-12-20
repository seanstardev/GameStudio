using System;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace GameStudio.Engine
{
    /// <summary>Prepares the initial project files before exposing a new workspace entry.</summary>
    internal sealed class ProjectProvisioner
    {
        private readonly IWorkspaceStorage _storage;
        private readonly IEngineIdentitySource _identities;

        internal ProjectProvisioner(IWorkspaceStorage storage, IEngineIdentitySource identities)
        {
            _storage = storage
                ?? throw new ArgumentNullException(nameof(storage));

            _identities = identities
                ?? throw new ArgumentNullException(nameof(identities));
        }

        internal async Task<WorkspaceMutationResultDto> CreateAsync(string name, byte[] bytes, CancellationToken cancellation, ProjectCreationSeed? seed = null)
        {
            // Every creation path forks the game, including copies and checkpoint seeds.
            var source = WorkspaceRules.ValidateGame(bytes, cancellation);
            var catalog = source.CopyCatalog();
            catalog["gameUid"] = "uid_" + Guid.NewGuid().ToString("N");
            bytes = Encoding.UTF8.GetBytes(ContainerCodec.WriteCatalog(catalog, cancellation));

            var staging = WorkspaceRules.Staging(".new-game-", _identities);
            var hash = ContentIdentity.Hash(bytes);
            IWorkspaceMutation? mutation = null;
            IWorkspaceLease? targetLease = null;
            Exception? operationError = null;
            var started = false;
            var result = new WorkspaceMutationResultDto(MutationOutcomeEnum.NotApplied, name, null, hash, Array.Empty<string>());

            try
            {
                mutation = await _storage.AcquireMutationAsync(cancellation).ConfigureAwait(false);
                await WorkspaceRules.AvailableAsync(_storage, name, null, cancellation).ConfigureAwait(false);
                targetLease = await _storage.AcquireProjectLeaseAsync(name, true, cancellation).ConfigureAwait(false);
                started = true;

                await mutation.CreateStagingAsync(staging, bytes, cancellation).ConfigureAwait(false);

                if (await WorkspaceRules.ExactAsync(_storage, staging, bytes).ConfigureAwait(false) == false)
                    throw new System.IO.IOException(
                        "Staged game verification failed; no destination publication was admitted.");

                if (seed != null)
                {
                    seed.Write(staging, cancellation);
                    if (seed.Matches(staging) == false)
                        throw new System.IO.IOException("Staged starting data verification failed.");
                }
                cancellation.ThrowIfCancellationRequested();

                // Publication drains after admission; cancellation cannot imply rollback of a moved directory.
                await mutation.MoveAsync(staging, name, CancellationToken.None).ConfigureAwait(false);

                if (await WorkspaceRules.ExactAsync(_storage, name, bytes).ConfigureAwait(false) == false
                    || seed != null && seed.Matches(name) == false)
                    throw new System.IO.IOException(
                        "Created project verification failed. Inspect the reported recovery names.");

                result = new WorkspaceMutationResultDto(MutationOutcomeEnum.Committed, name, null, hash, Array.Empty<string>());

                return result;
            }
            catch (Exception error)
            {
                operationError = error;

                if (started == false)
                    throw;

                try
                {
                    var present = await WorkspaceRules.PresentAsync(_storage, name, staging).ConfigureAwait(false);

                    if (present.Contains(name) && present.Contains(staging) == false
                        && await WorkspaceRules.ExactAsync(_storage, name, bytes).ConfigureAwait(false)
                        && (seed == null || seed.Matches(name)))
                    {
                        result = new WorkspaceMutationResultDto(MutationOutcomeEnum.CommittedWithWarning, name, null, hash, Array.Empty<string>());
                    }
                    else if (present.Contains(name))
                    {
                        result = new WorkspaceMutationResultDto(MutationOutcomeEnum.RecoveryRequired, name, null, hash, present);
                    }
                    else
                    {
                        if (seed != null && present.Contains(staging))
                            seed.Clear(staging);
                        await mutation!.RemoveOwnedStagingAsync(staging, CancellationToken.None).ConfigureAwait(false);
                        present = await WorkspaceRules.PresentAsync(_storage, staging).ConfigureAwait(false);

                        if (present.Count != 0)
                            result = new WorkspaceMutationResultDto(MutationOutcomeEnum.RecoveryRequired, name, null, hash, present);
                    }
                }
                catch (Exception cleanupError)
                {
                    operationError = new AggregateException(error, cleanupError);

                    try
                    {
                        var present = await WorkspaceRules.PresentAsync(_storage, staging, name).ConfigureAwait(false);
                        result = new WorkspaceMutationResultDto(MutationOutcomeEnum.RecoveryRequired, name, null, hash, present);
                    }
                    catch (Exception probeError)
                    {
                        operationError = new AggregateException(operationError, probeError);
                        result = new WorkspaceMutationResultDto(MutationOutcomeEnum.RecoveryRequired, name, null, hash, new[] { staging, name }, false);
                    }
                }

                if (result.Outcome == MutationOutcomeEnum.NotApplied && error is OperationCanceledException)
                    throw;

                throw new WorkspaceMutationException(result, operationError);
            }
            finally
            {
                await WorkspaceRules.ReleaseAllAsync(result, operationError, targetLease, mutation).ConfigureAwait(false);
            }
        }
    }
}
