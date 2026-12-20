using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace GameStudio.Engine
{
    /// <summary>Resolves workspace entries and enforces staging and name constraints.</summary>
    internal static class WorkspaceRules
    {
        internal static string Staging(string prefix, IEngineIdentitySource identities)
        {
            var id = identities.NewId();

            if (Guid.TryParseExact(id, "N", out _) == false)
                throw new InvalidOperationException(
                    "Workspace staging requires a compact GUID identity.");

            return prefix + id;
        }

        internal static GameContainerDto ValidateGame(byte[] bytes, CancellationToken cancellation)
        {
            cancellation.ThrowIfCancellationRequested();

            if (bytes.Length > ContainerCodec.MaximumBytes)
                throw new InvalidDataException(
                    "Game exceeds the 64 MiB project limit.");

            var container = ContainerCodec.Read(new UTF8Encoding(false, true).GetString(bytes));
            if (container.PublicationHash == null)
                new ModuleValidator().Validate(container.Resources, cancellation);

            return container;
        }

        internal static async Task<WorkspaceEntryDto> FindAsync(IWorkspaceStorage storage, string name, CancellationToken cancellation)
        {
            var entries = await storage.ListAsync(cancellation).ConfigureAwait(false);
            var matches = entries.Where(entry => string.Equals(entry.Name, name, StringComparison.OrdinalIgnoreCase)).ToArray();

            if (matches.Length > 1)
                throw new IOException(
                    "Project names are ambiguous by case. Resolve the workspace collision before opening or renaming.");
            if (matches.Length == 0 || matches[0].Kind != WorkspaceEntryKindEnum.Project)
                throw new DirectoryNotFoundException(
                    "The selected committed project is unavailable: " + name);

            return matches[0];
        }

        internal static async Task AvailableAsync(IWorkspaceStorage storage, string name, string? excluding, CancellationToken cancellation)
        {
            var entries = await storage.ListAsync(cancellation).ConfigureAwait(false);

            if (entries.Any(entry => entry.Name != excluding && string.Equals(entry.Name, name, StringComparison.OrdinalIgnoreCase)))
                throw new IOException(
                    "A project, directory or file with this name already exists.");
        }

        internal static async Task<bool> ExactAsync(IWorkspaceStorage storage, string name, byte[] bytes)
        {
            var entries = await storage.ListAsync(CancellationToken.None).ConfigureAwait(false);

            if (entries.Count(entry => entry.Name == name) != 1)
                return false;

            var read = await storage.ReadGameAsync(name, CancellationToken.None).ConfigureAwait(false);

            return read != null && read.SequenceEqual(bytes);
        }

        internal static async Task<IReadOnlyList<string>> PresentAsync(IWorkspaceStorage storage, params string[] names)
        {
            var entries = await storage.ListAsync(CancellationToken.None).ConfigureAwait(false);

            return Array.AsReadOnly(entries.Where(entry => names.Contains(entry.Name, StringComparer.Ordinal))
                .Select(entry => entry.Name).ToArray());
        }

        internal static async Task ReleaseAllAsync(WorkspaceMutationResultDto result, Exception? operationError, params IWorkspaceLease?[] leases)
        {
            var failures = new List<Exception>();

            foreach (var lease in leases)
            {
                if (lease == null)
                    continue;

                try
                {
                    lease.Dispose();

                    await lease.Completion.ConfigureAwait(false);
                }
                catch (Exception error)
                {
                    failures.Add(error);
                }
            }

            if (failures.Count == 0)
                return;
            if (operationError != null)
                failures.Insert(0, operationError);

            var outcome = result.Outcome == MutationOutcomeEnum.Committed
                ? MutationOutcomeEnum.CommittedWithWarning
                : result.Outcome;

            throw new WorkspaceMutationException(new WorkspaceMutationResultDto(outcome,
                result.Name, result.PreviousName, result.SourceHash, result.RecoveryNames, result.RecoveryLocationsVerified), new AggregateException(failures));
        }
    }
}
