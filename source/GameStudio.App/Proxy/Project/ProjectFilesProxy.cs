using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using GameStudio.Engine;

namespace GameStudio.App
{
    /// <summary>Coordinates access to the selected game and the lifetime of its attached native Engine.</summary>
    internal sealed class ProjectFilesProxy : IDisposable
    {
        private bool _engineOwned;
        public bool NativeEngineEnabled
            => _engineOwned;
        public NativeProjectEngine? Engine { get; private set; }
        public long ChangeVersion
            => Interlocked.Read(ref _revision) + (Engine?.ChangeVersion
                ?? 0);

        public Task EngineCompletion
            => Engine?.Completion
                ?? Task.CompletedTask;

        public void AttachEngine(NativeProjectEngine engine)
        {
            ArgumentNullException.ThrowIfNull(engine);
            if (Engine != null || string.Equals(engine.Name, State.Name, StringComparison.OrdinalIgnoreCase) == false)
                throw new InvalidOperationException(
                    "The engine must be attached once to its exact project scope.");

            Engine = engine;
            _engineOwned = true;
            _connected = true;
            PublishState();
        }

        private string _root;
        private readonly string? _workspaceRoot;
        private volatile bool _busy;
        private volatile bool _deletingCheckpoint;

        // Held from confirmation through refresh. Only the deletion itself may proceed.
        public bool DeletingCheckpoint
        {
            get
                => _deletingCheckpoint;
            set
                => _deletingCheckpoint = value;
        }

        private readonly bool _fixedProject;
        private ProjectFileStateDto _state = new("", "", false, false);

        // Display hints only. Requests still resolve and validate authoritative files under _gate.
        public ProjectFileStateDto State
            => Volatile.Read(ref _state);

        public string ActiveGamePath
        {
            get { lock (_gate) return Resolve("game.html", "file"); }
        }

        public string ActiveProjectName
        {
            get { lock (_gate) return Path.GetFileName(_root); }
        }

        public bool HasProject
        {
            get { lock (_gate) return File.Exists(Path.Combine(_root, "game.html")); }
        }

        public bool CanExport
        {
            get { lock (_gate) return _connected && HasProject; }
        }

        public ProjectSourceDto CaptureSource()
        {
            lock (_gate)
            {
                ObjectDisposedException.ThrowIf(_disposed, this);
                EnsureEngineAvailable();

                var html = Engine == null
                    ? File.ReadAllBytes(Resolve("game.html", "file"))
                    : Engine.Session.CaptureSourceAsync().GetAwaiter().GetResult().CopyHtml();

                return new ProjectSourceDto(html);
            }
        }

        private string ReferencePath
            => Path.Combine(StudioRuntime.Create(_workspaceRoot
                ?? Directory.GetParent(_root)?.Parent?.Parent?.FullName
                ?? throw new InvalidOperationException(
                    "The workspace reference path is unavailable.")).Folders.Data, "Agent", "agent-reference.txt");

        public SourceExportDto CaptureExportSnapshot()
        {
            lock (_gate)
            {
                ObjectDisposedException.ThrowIf(_disposed, this);
                EnsureEngineAvailable();
                if (_connected == false)
                    throw new InvalidOperationException("Connect the project before uploading source.");

                return Engine != null
                    ? Engine.PrepareSourceAsync().GetAwaiter().GetResult()
                    : SourceExport.PrepareAsync(File.ReadAllBytes(Resolve("game.html", "file")),
                        File.ReadAllText(ReferencePath)).GetAwaiter().GetResult();
            }
        }

        public byte[] CaptureExport(string? uid = null, string format = "aider")
        {
            GameStudio.Core.Response.PatchFormat.Name(format);

            var snapshot = CaptureExportSnapshot();

            return Encoding.UTF8.GetBytes(snapshot.Attachment(uid, format == "aider-explicit").Text);
        }

        public string ListenerId(string agentId)
        {
            lock (_gate)
            {
                ObjectDisposedException.ThrowIf(_disposed, this);

                return Engine == null
                    ? ProjectStudioState.PairId(StudioStatePath(), agentId)
                    : Engine.Metadata.GetBindingAsync(agentId).GetAwaiter().GetResult();
            }
        }

        public bool WasPatchApplied(string hash)
        {
            lock (_gate)
                return Engine == null
                    ? ProjectStudioState.Contains(StudioStatePath(), hash)
                    : Engine.Metadata.ReadAsync().GetAwaiter().GetResult().AppliedHashes.Contains(hash, StringComparer.Ordinal);
        }

        public void RecordAppliedPatch(string hash)
        {
            lock (_gate)
            {
                if (Engine == null)
                    ProjectStudioState.Record(StudioStatePath(), hash);
                else
                    Engine.Metadata.RecordAppliedAsync(hash).GetAwaiter().GetResult();
            }
        }

        public string? LoadLastAgent()
        {
            lock (_gate)
                return Engine == null
                    ? ProjectStudioState.LastAgent(StudioStatePath())
                    : Engine.Metadata.ReadAsync().GetAwaiter().GetResult().LastAgent;
        }

        public void SaveLastAgent(string agentId)
        {
            lock (_gate)
            {
                if (Engine == null)
                    ProjectStudioState.SaveLastAgent(StudioStatePath(), agentId);
                else
                    Engine.Metadata.SaveLastAgentAsync(agentId).GetAwaiter().GetResult();
            }
        }

        public bool LoadIncludeScreenshot()
        {
            lock (_gate)
                return Engine == null
                    ? ProjectStudioState.IncludeScreenshot(StudioStatePath())
                    : Engine.Metadata.ReadAsync().GetAwaiter().GetResult().IncludeScreenshot;
        }

        public void SaveAgentPage(GameStudio.Engine.AgentPageDto page)
        {
            ArgumentNullException.ThrowIfNull(page);

            lock (_gate)
            {
                ObjectDisposedException.ThrowIf(_disposed, this);
                EnsureEngineAvailable();

                var engine = Engine
                    ?? throw new InvalidOperationException(
                        "Agent pages require an open native project session.");

                engine.Metadata.SaveAgentPageAsync(page).GetAwaiter().GetResult();
            }
        }

        public void SaveResourceMode(bool enabled)
        {
            lock (_gate)
            {
                ObjectDisposedException.ThrowIf(_disposed, this);
                EnsureEngineAvailable();
                if (Engine == null)
                    ProjectStudioState.SaveResourceMode(StudioStatePath(), enabled);
                else
                    Engine.Metadata.SaveResourceModeAsync(enabled).GetAwaiter().GetResult();
            }
        }

        public void SaveIncludeScreenshot(bool includeScreenshot)
        {
            lock (_gate)
            {
                if (Engine == null)
                    ProjectStudioState.SaveIncludeScreenshot(StudioStatePath(), includeScreenshot);
                else
                    Engine.Metadata.SaveIncludeScreenshotAsync(includeScreenshot).GetAwaiter().GetResult();
            }
        }

        private void EnsureEngineAvailable()
        {
            if (_engineOwned && (Engine == null || Engine.IsClosing))
                throw new InvalidOperationException(
                    "The native project session could not reopen after a workspace operation. Close this tab and reopen the game from Open game; legacy writes remain disabled.");
        }

        private string StudioStatePath()
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            EnsureEngineAvailable();
            // Resolve the authoritative game first, including workspace and reparse guards.
            var directory = Path.GetDirectoryName(Resolve("game.html", "file"))!;
            RejectLink(Path.Combine(directory, "studio"));
            var path = Path.Combine(directory, "studio", "studio-state.xml");
            RejectLink(path);

            return path;
        }

        public void SetBusy(bool busy, bool changesAtRisk = false)
        {
            _busy = busy;
        }

        private readonly object _gate = new();
        private bool _connected;
        private bool _disposed;
        private long _revision;

        public ProjectFilesProxy(string root, bool workspace = false)
            : this(root, workspace, null)
        {
        }

        public ProjectFilesProxy(string root, bool workspace, string? preferredProject, bool fixedProject = false)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(root);
            _root = Path.GetFullPath(root);
            _fixedProject = fixedProject;

            if (workspace)
            {
                _workspaceRoot = _root;
                var projects = NativeWorkspaceAdapter.List(_workspaceRoot);

                var selected = projects.FirstOrDefault(name => string.Equals(name, preferredProject, StringComparison.OrdinalIgnoreCase))
                    ?? (fixedProject
                        ? null
                        : projects.FirstOrDefault())
                    ?? ".none";

                _root = Path.Combine(_workspaceRoot, "Workspace", "games", selected);
            }
            PublishState();
        }

        public CheckpointDeletionResultDto DeleteCheckpoint(string folder, string identity, bool permanently)
        {
            lock (_gate)
            {
                ObjectDisposedException.ThrowIf(_disposed, this);
                EnsureEngineAvailable();
                if (_workspaceRoot == null || Engine == null || _busy)
                    throw new InvalidOperationException(
                        "Finish this game's work before deleting a checkpoint.");
                Engine.Session.AssertCheckpointIdle();

                return new CheckpointStore(_root).Delete(folder, identity, new GameStudio.Platform.DesktopRecycleBin(), permanently);
            }
        }

        public void CheckpointOperation(string? restoreFolder, string tag, string description, byte[] screenshot, string expectedState)
        {
            lock (_gate)
            {
                ObjectDisposedException.ThrowIf(_disposed, this);
                EnsureEngineAvailable();
                if (_workspaceRoot == null || Engine == null || _busy || _deletingCheckpoint)
                    throw new InvalidOperationException(
                        "Finish this game's work before changing checkpoints.");
                var old = Engine;
                var clock = Stopwatch.StartNew();
                old.CloseForCheckpointAsync().GetAwaiter().GetResult();
                var closeMilliseconds = clock.Elapsed.TotalMilliseconds;
                Engine = null;
                var store = new CheckpointStore(_root);
                var mutationMilliseconds = 0.0;
                var reopenMilliseconds = 0.0;

                try
                {
                    if (restoreFolder == null)
                        store.Create(tag, description, screenshot, expectedState);
                    else
                        store.Restore(restoreFolder);
                }
                catch (Exception error)
                {
                    new AppLog(Path.Combine(_workspaceRoot, "Workspace")).TryWriteError("checkpoint-operation", error, projectName: old.Name);
                    if (File.Exists(Path.Combine(store.ProjectFolder, ".checkpoint-operation", "transaction.xml")) == false)
                        throw;
                    // An admitted transaction is completed, never rolled back or reported as unapplied.
                    store.Recover();
                }
                finally
                {
                    mutationMilliseconds = clock.Elapsed.TotalMilliseconds - closeMilliseconds;
                    var reopening = clock.Elapsed.TotalMilliseconds;

                    // A failed admitted operation must recover before a writable session can reopen.
                    try
                    {
                        store.Recover();
                        _root = store.ProjectFolder;
                        Engine = NativeProjectEngine.OpenAsync(_workspaceRoot, Path.GetFileName(_root)).GetAwaiter().GetResult();
                        Engine.QueueAfterCommit();
                    }
                    finally
                    {
                        _connected = Engine != null;
                        _revision++;
                        PublishState();
                        reopenMilliseconds = clock.Elapsed.TotalMilliseconds - reopening;
                        new AppLog(Path.Combine(_workspaceRoot, "Workspace")).TryWrite("checkpoint-timing", JsonSerializer.Serialize(new
                        {
                            action = restoreFolder == null
                                ? "create"
                                : "restore",
                            totalMilliseconds = clock.Elapsed.TotalMilliseconds,
                            closeMilliseconds, mutationMilliseconds, reopenMilliseconds,
                            stages = store.DrainDiagnostics()
                        }), projectName: old.Name);
                    }
                }
            }
        }

        public void Rename(string name)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(name);
            lock (_gate)
            {
                ObjectDisposedException.ThrowIf(_disposed, this);

                try
                {
                    RenameCore(name);
                }
                finally
                {
                    if (_engineOwned)
                    {
                        _connected = Engine != null && Engine.IsClosing == false;
                        PublishState();
                    }
                }
            }
        }

        public void Dispose()
        {
            Engine?.Dispose();

            lock (_gate)
            {
                _disposed = true;
                _connected = false;
                PublishState();
            }

        }

        private void RenameCore(string name)
        {
            if (_workspaceRoot == null)
                throw new InvalidOperationException(
                    "This game has no workspace.");
            EnsureEngineAvailable();
            if (_busy || _deletingCheckpoint)
                throw new InvalidOperationException(
                    "Finish this game's pending activities before renaming it.");
            NativeWorkspaceAdapter.ValidateName(name);
            var previous = ActiveProjectName;
            if (Engine == null)
                NativeWorkspaceAdapter.Rename(_workspaceRoot, previous, name);
            else
            {
                var old = Engine;
                var expected = old.Session.CaptureSourceAsync().GetAwaiter().GetResult().SourceHash;
                old.CloseAsync().GetAwaiter().GetResult();
                Engine = null;
                string? reopened = previous;
                Exception? renameFailure = null;

                try
                {
                    new GameStudio.Engine.ProjectWorkspace(Path.Combine(_workspaceRoot, "Workspace")).RenameAsync(previous, name, expected).GetAwaiter().GetResult();
                    reopened = name;
                }
                catch (GameStudio.Engine.WorkspaceMutationException error)
                {
                    renameFailure = error;
                    if (error.Result.Outcome == GameStudio.Engine.MutationOutcomeEnum.CommittedWithWarning)
                    {
                        reopened = name;
                        new AppLog(Path.Combine(_workspaceRoot, "Workspace")).TryWriteError("workspace-warning", error, projectName: name);
                    }
                    else
                    {
                        if (error.Result.Outcome == GameStudio.Engine.MutationOutcomeEnum.RecoveryRequired)
                            reopened = null;

                        throw;
                    }
                }
                catch (Exception error)
                {
                    renameFailure = error;

                    throw;
                }
                finally
                {
                    if (reopened != null)
                    {
                        try
                        {
                            Engine = NativeProjectEngine.OpenAsync(_workspaceRoot, reopened).GetAwaiter().GetResult();
                        }
                        catch (Exception reopenError)
                        {
                            _connected = false;
                            if (reopened == name)
                            {
                                _root = NativeWorkspaceAdapter.GameFolder(_workspaceRoot, name);
                                PublishState();
                                throw new IOException(
                                    "The game was renamed to " + name + " but its native session could not reopen. Close this tab and reopen that game from Open game.", reopenError);
                            }
                            if (renameFailure != null)
                                throw new AggregateException(
                                    "Rename did not complete and its original session could not reopen. Close this tab and inspect Open game before retrying.", renameFailure, reopenError);

                            throw;
                        }
                    }
                }
            }
            _root = NativeWorkspaceAdapter.GameFolder(_workspaceRoot, name);
            _connected = _engineOwned && Engine != null;
            _revision++;
            PublishState();
        }

        private void PublishState()
        {
            var hasProject = _disposed == false && File.Exists(Path.Combine(_root, "game.html"));

            var state = new ProjectFileStateDto(
                Path.Combine(_root, "game.html"),
                Path.GetFileName(_root),
                hasProject,
                _connected && hasProject);

            Volatile.Write(ref _state, state);
        }







        private string Resolve(string relative, string kind)
        {
            if (relative != "game.html" || kind != "file")
                throw new UnauthorizedAccessException(
                    "Path is outside the permitted standalone project resources.");

            var target = _root;

            if (_workspaceRoot != null)
                NativeWorkspaceAdapter.GameFolder(_workspaceRoot, ActiveProjectName);

            RejectLink(target);

            foreach (var part in relative.Split('/', StringSplitOptions.RemoveEmptyEntries))
            {
                target = Path.Combine(target, part);
                RejectLink(target);
            }

            return target;
        }

        private static void RejectLink(string path)
        {
            try
            {
                if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                    throw new UnauthorizedAccessException(
                        "Symbolic links and junctions are not supported in project operations.");
            }
            catch (FileNotFoundException)
            {
                // Missing source is reported by the calling read operation.
            }
            catch (DirectoryNotFoundException)
            {
                // Missing source is reported by the calling read operation.
            }
        }

    }
}
