using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace GameStudio.Engine
{
    /// <summary>Lists, opens and manages games under an authorised workspace directory.</summary>
    public sealed class ProjectWorkspace
    {
        private readonly IWorkspaceStorage _storage;
        private readonly IEngineIdentitySource _identities;

        public ProjectWorkspace(string authorisedDirectory)
            : this(new FileWorkspaceStorage(authorisedDirectory), new EngineIdentitySource())
        {
        }

        public ProjectWorkspace(IWorkspaceStorage storage, IEngineIdentitySource identities)
        {
            _storage = storage
                  ?? throw new ArgumentNullException(nameof(storage));

            _identities = identities
                  ?? throw new ArgumentNullException(nameof(identities));
        }

        public Task<WorkspaceCatalogDto> ListAsync(CancellationToken cancellation = default)
        {
            return Task.Run(async () => new WorkspaceCatalogDto(
                await _storage.ListAsync(cancellation).ConfigureAwait(false)), cancellation);
        }

        public Task<WorkspaceMutationResultDto> CreateAsync(string name, byte[] starterHtml, CancellationToken cancellation = default)
        {
            ProjectNamePolicy.Validate(name);

            if (starterHtml == null)
                throw new ArgumentNullException(nameof(starterHtml));
            if (starterHtml.Length > ContainerCodec.MaximumBytes)
                throw new ArgumentException(
                    "Game exceeds the project size limit.", nameof(starterHtml));

            var owned = starterHtml.ToArray();

            return Task.Run(() => new ProjectProvisioner(_storage, _identities).CreateAsync(name, owned, cancellation), cancellation);
        }

        public Task<WorkspaceMutationResultDto> DeleteAsync(string name, string expectedSourceHash, int expectedCheckpointCount, CancellationToken cancellation = default)
            => DeleteCheckedAsync(name, expectedSourceHash, expectedCheckpointCount, false, cancellation);

        public Task<WorkspaceMutationResultDto> DeletePermanentlyAsync(string name, string expectedSourceHash, int expectedCheckpointCount, CancellationToken cancellation = default)
            => DeleteCheckedAsync(name, expectedSourceHash, expectedCheckpointCount, true, cancellation);

        public Task<WorkspaceMutationResultDto> RenameAsync(string name, string destination, string? expectedSourceHash = null, CancellationToken cancellation = default)
        {
            ProjectNamePolicy.Validate(name);
            ProjectNamePolicy.Validate(destination);

            if (expectedSourceHash != null && (expectedSourceHash.Length != 64 || expectedSourceHash.Any(character => "0123456789abcdef".IndexOf(character) < 0)))
                throw new ArgumentException(
                    "Supply the exact SHA-256 source hash, or null.", nameof(expectedSourceHash));

            return Task.Run(() => new WorkspaceRenamer(_storage, _identities).RenameAsync(name, destination, expectedSourceHash, cancellation), cancellation);
        }

        public Task<WorkspaceProject> OpenAsync(string name, CancellationToken cancellation = default)
        {
            ProjectNamePolicy.Validate(name);

            return Task.Run(() => OpenCoreAsync(name, cancellation), cancellation);
        }

        private Task<WorkspaceMutationResultDto> DeleteCheckedAsync(string name, string expectedSourceHash, int expectedCheckpointCount, bool permanently, CancellationToken cancellation)
        {
            ProjectNamePolicy.Validate(name);
            if (expectedSourceHash == null)
                throw new ArgumentNullException(nameof(expectedSourceHash));
            if (expectedSourceHash.Length != 64 || expectedSourceHash.Any(character => "0123456789abcdef".IndexOf(character) < 0))
                throw new ArgumentException(
                    "Supply the exact SHA-256 game hash.", nameof(expectedSourceHash));

            if (expectedCheckpointCount < 0)
                throw new ArgumentOutOfRangeException(nameof(expectedCheckpointCount));

            return Task.Run(() => new WorkspaceDeleter(_storage).DeleteAsync(name, expectedSourceHash, expectedCheckpointCount, cancellation, permanently), cancellation);
        }

        private async Task<WorkspaceProject> OpenCoreAsync(string name, CancellationToken cancellation)
        {
            var mutation = await _storage.AcquireMutationAsync(cancellation).ConfigureAwait(false);
            IWorkspaceLease? lease = null;
            ProjectStorageScope? sessionScope = null;
            ProjectStorageScope? externalScope = null;
            WorkspaceProject? opened = null;
            Exception? operationError = null;

            try
            {
                var entry = await WorkspaceRules.FindAsync(_storage, name, cancellation).ConfigureAwait(false);
                lease = await _storage.AcquireProjectLeaseAsync(entry.Name, false, cancellation).ConfigureAwait(false);
                var storage = _storage.ProjectStorage(entry.Name);

                var bytes = await storage.ReadAsync("game.html", cancellation).ConfigureAwait(false)
                    ?? throw new FileNotFoundException(
                        "The selected game is missing.");

                WorkspaceRules.ValidateGame(bytes, cancellation);
                sessionScope = new ProjectStorageScope(storage);
                externalScope = new ProjectStorageScope(storage);
                var session = await ProjectSession.OpenAsync(sessionScope, cancellation).ConfigureAwait(false);

                var expected = session.RecoveredOpeningSourceHash
                    ?? ContentIdentity.Hash(bytes);

                opened = new WorkspaceProject(entry.Name, expected, session, sessionScope, externalScope, lease);

                var current = await storage.ReadAsync("game.html", cancellation).ConfigureAwait(false);

                var matches = current != null && (session.RecoveredOpeningSourceHash == null
                    ? current.SequenceEqual(bytes)
                    : ContentIdentity.Hash(current) == expected);

                if (current == null || matches == false)
                    throw new IOException(
                        "The game changed while opening. Retry against its current committed source.");

                if (session.RecoveredOpeningSourceHash != null)
                    WorkspaceRules.ValidateGame(current, cancellation);

                return opened;
            }
            catch (Exception error)
            {
                operationError = error;

                try
                {
                    if (opened != null)
                    {
                        await opened.CloseAsync().ConfigureAwait(false);
                    }
                    else
                    {
                        sessionScope?.Dispose();
                        externalScope?.Dispose();

                        await Task.WhenAll(sessionScope?.Completion
                            ?? Task.CompletedTask, externalScope?.Completion
                              ?? Task.CompletedTask).ConfigureAwait(false);

                        lease?.Dispose();

                        if (lease != null)
                            await lease.Completion.ConfigureAwait(false);
                    }
                }
                catch (Exception cleanupError)
                {
                    throw new AggregateException(error, cleanupError);
                }

                throw;
            }
            finally
            {
                try
                {
                    mutation.Dispose();

                    await mutation.Completion.ConfigureAwait(false);
                }
                catch (Exception releaseError)
                {
                    Exception failure = operationError == null
                        ? releaseError
                        : new AggregateException(operationError, releaseError);

                    try
                    {
                        if (opened != null)
                            await opened.CloseAsync().ConfigureAwait(false);
                    }
                    catch (Exception cleanupError)
                    {
                        failure = new AggregateException(failure, cleanupError);
                    }

                    if (ReferenceEquals(failure, releaseError))
                        throw;

                    throw failure;
                }
            }
        }
    }
}
