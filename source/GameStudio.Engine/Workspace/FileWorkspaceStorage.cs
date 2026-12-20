using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace GameStudio.Engine
{
    /// <summary>Maps workspace catalogue and mutation operations to the authorised directory.</summary>
    public sealed class FileWorkspaceStorage : IWorkspaceStorage
    {
        private readonly string _root;
        private readonly string _projects;
        private readonly IWorkspaceRecycleBin? _recycleBin;

        public FileWorkspaceStorage(string authorisedRoot, IWorkspaceRecycleBin? recycleBin = null)
        {
            if (authorisedRoot == null)
                throw new ArgumentNullException(nameof(authorisedRoot));
            if (string.IsNullOrWhiteSpace(authorisedRoot))
                throw new ArgumentException(
                    "An authorised workspace directory is required.", nameof(authorisedRoot));

            _recycleBin = recycleBin;

            _root = Path.GetFullPath(authorisedRoot);
            _projects = Path.Combine(_root, "games");
        }

        public Task<IReadOnlyList<WorkspaceEntryDto>> ListAsync(CancellationToken cancellation = default)
        {
            return Task.Run<IReadOnlyList<WorkspaceEntryDto>>(() =>
            {
                Check();

                if (Directory.Exists(_projects) == false)
                    return Array.Empty<WorkspaceEntryDto>();

                var entries = new List<WorkspaceEntryDto>();

                foreach (var path in Directory.EnumerateFileSystemEntries(_projects))
                {
                    cancellation.ThrowIfCancellationRequested();
                    var name = Path.GetFileName(path);
                    var attributes = File.GetAttributes(path);
                    var kind = WorkspaceEntryKindEnum.MissingGame;

                    if ((attributes & FileAttributes.ReparsePoint) != 0)
                        kind = WorkspaceEntryKindEnum.ReparsePoint;
                    else if ((attributes & FileAttributes.Directory) == 0)
                        kind = WorkspaceEntryKindEnum.File;
                    else
                    {
                        try
                        {
                            ProjectNamePolicy.ValidateEntry(name);

                            if (ProjectNamePolicy.IsReserved(name))
                                kind = WorkspaceEntryKindEnum.Staging;
                            else if (File.Exists(Path.Combine(path, "game.html")))
                                kind = WorkspaceEntryKindEnum.Project;
                        }
                        catch (ArgumentException)
                        {
                            kind = WorkspaceEntryKindEnum.InvalidName;
                        }
                    }

                    if (kind == WorkspaceEntryKindEnum.Project)
                    {
                        var game = Path.Combine(path, "game.html");

                        if ((File.GetAttributes(game) & FileAttributes.ReparsePoint) != 0)
                        {
                            entries.Add(new WorkspaceEntryDto(name, WorkspaceEntryKindEnum.ReparsePoint));

                            continue;
                        }

                        var info = new FileInfo(game);

                        entries.Add(new WorkspaceEntryDto(name, kind, info.Length,
                            new DateTimeOffset(Directory.GetCreationTimeUtc(path)), new DateTimeOffset(info.LastWriteTimeUtc)));
                    }
                    else
                    {
                        entries.Add(new WorkspaceEntryDto(name, kind));
                    }
                }

                return Array.AsReadOnly(entries.OrderBy(entry => entry.Name, StringComparer.OrdinalIgnoreCase)
                    .ThenBy(entry => entry.Name, StringComparer.Ordinal).ToArray());
            }, cancellation);
        }

        public Task<byte[]?> ReadGameAsync(string name, CancellationToken cancellation = default)
        {
            ProjectNamePolicy.ValidateEntry(name);

            return Task.Run(async () =>
            {
                var folder = Resolve(name);

                if (Directory.Exists(folder) == false)
                    return null;

                return await new FileProjectStorage(folder).ReadAsync("game.html", cancellation).ConfigureAwait(false);
            }, cancellation);
        }

        public IProjectStorage ProjectStorage(string name)
        {
            ProjectNamePolicy.ValidateEntry(name);

            return new FileProjectStorage(Resolve(name));
        }

        public async Task<IWorkspaceMutation> AcquireMutationAsync(CancellationToken cancellation = default)
        {
            var lease = await WorkspaceFileLease.AcquireAsync(_root, Path.Combine(_root, ".gamestudio-workspace.lock"),
                false, true, "workspace", cancellation).ConfigureAwait(false);

            return new FileWorkspaceMutation(_root, _projects, lease, _recycleBin);
        }

        public Task<IWorkspaceLease> AcquireProjectLeaseAsync(string name, bool exclusive, CancellationToken cancellation = default)
        {
            ProjectNamePolicy.Validate(name);
            var hash = ContentIdentity.Hash(Encoding.UTF8.GetBytes(name.ToUpperInvariant()));

            return WorkspaceFileLease.AcquireAsync(_root, Path.Combine(_root, ".gamestudio-project-" + hash + ".lock"),
                exclusive == false, false, name, cancellation);
        }

        private string Resolve(string name)
        {
            Check();
            var target = Path.Combine(_projects, name);
            AtomicFileIO.Check(_root, target);
            AtomicFileIO.Check(_root, Path.Combine(target, "game.html"));

            return target;
        }

        private void Check()
        {
            AtomicFileIO.Check(_root, _projects);

            if (Directory.Exists(_root) == false)
                throw new DirectoryNotFoundException(
                    "The authorised workspace directory does not exist.");
        }
    }
}
