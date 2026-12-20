using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using GameStudio.Engine;

namespace GameStudio.App
{
    // Owns one pinned engine handle. Browser controls and modal callbacks stay in the app.
    /// <summary>Adapts project session operations and change notifications for the desktop host.</summary>
    internal sealed class NativeProjectEngine : IDisposable
    {
        private readonly WorkspaceProject _project;
        private readonly AppLog _errorLog;
        private readonly GameStudio.Content.ContentStore _content;
        private readonly SemaphoreSlim _refresh = new(1, 1);
        private readonly Dictionary<string, ProjectActivityLease> _activities = new(StringComparer.Ordinal);
        private readonly object _activityGate = new();
        private IReadOnlyList<HistoryEntryDto> _history = Array.Empty<HistoryEntryDto>();
        private string _historySignature = "";
        private string? _presentationStamp;
        private bool _historyInitialized;
        private int _closing;
        private long _changeVersion;

        public long ChangeVersion
            => Interlocked.Read(ref _changeVersion);
        private readonly object _followUpGate = new();
        private Task _followUpTask = Task.CompletedTask;
        private Task? _closeTask;

        public bool HasHistorySnapshot
            => Volatile.Read(ref _historyInitialized);

        public ProjectHistoryUpdateDto CurrentHistory
            => new(Volatile.Read(ref _history), false, null);

        public bool IsClosing
            => Volatile.Read(ref _closing) != 0;

        public string Name
            => _project.Name;

        public ProjectSession Session
            => _project.Session;

        public IProjectStorage Storage
            => _project.Storage;

        public StudioMetadataStore Metadata { get; }
        public ProjectCreationDto? Creation { get; private set; }
        public bool IsCreating
            => Creation?.IsCreating(Volatile.Read(ref _history)) == true;
        public PrivateRecordStore PrivateRecords { get; }
        public SourceExportStore Exports { get; }
        public Task Completion
            => _closeTask
                ?? _project.Completion;

        public Task FollowUpCompletion
        {
            get
            {
                lock (_followUpGate)
                    return _followUpTask;
            }
        }

        // Events own snapshots and may originate on a worker; the presentation dispatches them.
        public event Action? UserSavesChangedEvt;

        public void NotifyUserSavesChanged()
            => UserSavesChangedEvt?.Invoke();

        public event Action<ProjectHistoryUpdateDto>? HistoryChangedEvt;
        public event Action<string>? FollowUpFailedEvt;

        private NativeProjectEngine(WorkspaceProject project, string root)
        {
            _project = project
                ?? throw new ArgumentNullException(nameof(project));

            _content = StudioRuntime.Create(root);
            _errorLog = new AppLog(_content.Folders.Workspace);

            Metadata = new StudioMetadataStore(project.Storage);

            // Capture both planners from the same document service. Renderer recovery replaces only its transport.
            var planner = ContainerCodec.Bridge as IRecordPlanner;
            PrivateRecords = new PrivateRecordStore(project.Storage) { UserPlanner = planner };
            project.Session.DataPlanner = planner;
            Exports = new SourceExportStore(project.Storage);
        }

        public static async Task<NativeProjectEngine> OpenAsync(string root, string name, CancellationToken cancellation = default)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(root);
            var project = await new GameStudio.Engine.ProjectWorkspace(Path.Combine(root, "Workspace")).OpenAsync(name, cancellation).ConfigureAwait(false);

            var engine = new NativeProjectEngine(project, root);

            try
            {
                await engine.RefreshHistoryCoreAsync(false, false, cancellation, project.InitialSourceHash).ConfigureAwait(false);

                return engine;
            }
            catch
            {
                await engine.CloseAsync().ConfigureAwait(false);

                throw;
            }
        }

        public async Task<DiffValidationDto> ValidateAsync(string id, string body, CancellationToken cancellation)
        {
            PreparedProjectChange? prepared = null;
            var clock = Stopwatch.StartNew();
            long preparationMilliseconds = 0;

            try
            {
                prepared = await Session.PreparePatchAsync(id, body, cancellation).ConfigureAwait(false);
                preparationMilliseconds = clock.ElapsedMilliseconds;

                var operations = prepared.Operations;
                if (operations.Count == 0)
                    return new DiffValidationDto(true);

                var paths = operations.Select(edit => edit.Path).Distinct(StringComparer.Ordinal).ToArray();
                var description = prepared.Summary;
                if (string.IsNullOrWhiteSpace(description) || description == "Source update")
                    description = string.Join(", ", operations.Take(3).Select(edit => edit.Description))
                        + (operations.Count > 3
                            ? "…"
                            : "");

                return new DiffValidationDto(true)
                {
                    Preview = new UpdatePreviewDto(description, paths.Length, operations.Count,
                        paths.Any(path => path.StartsWith("data/", StringComparison.Ordinal)))
                };
            }
            catch (PatchRejectedException error)
            {
                var diagnostic = error.Diagnostic;

                var details = JsonSerializer.Serialize(new
                {
                    code = diagnostic.Code, path = diagnostic.Path, block = diagnostic.Block,
                    responseLine = diagnostic.ResponseLine, hunk = diagnostic.Hunk, sourceLine = diagnostic.SourceLine,
                    sourceEndLine = diagnostic.SourceEndLine, column = diagnostic.Column, matches = diagnostic.Matches,
                    section = diagnostic.Section, element = diagnostic.Element
                });

                return new DiffValidationDto(false, error.Message, details);
            }
            finally
            {
                if (prepared != null)
                {
                    prepared.Dispose();

                    await prepared.Completion.ConfigureAwait(false);
                }

                try
                {
                    var metadata = JsonSerializer.Serialize(new
                    {
                        id, project = Name, prepared = prepared != null, preparationMilliseconds,
                        totalMilliseconds = clock.ElapsedMilliseconds
                    });

                    await Task.Run(() => _errorLog.TryWrite("patch-validation", metadata)).ConfigureAwait(false);
                }
                catch (Exception error)
                {
                    DiagnosticFailureReporter.Report("patch-validation-timing", error);
                }
            }
        }

        public ProjectActivityLease AdmitActivity()
        {
            lock (_followUpGate)
            {
                if (IsClosing)
                    throw new InvalidOperationException(
                        "The game is closing; no new activity was admitted.");

                return Session.StartActivity();
            }
        }

        public void AdoptActivity(string id, ProjectActivityLease lease)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(id);
            ArgumentNullException.ThrowIfNull(lease);

            lock (_activityGate)
            {
                if (_closing != 0 || _activities.ContainsKey(id))
                {
                    lease.Dispose();
                    throw new InvalidOperationException(
                        "This game activity is closing or already registered.");
                }
                _activities.Add(id, lease);
            }
        }

        public void SynchronizeActivities(IReadOnlyList<DiffActivityDto> snapshot)
        {
            ArgumentNullException.ThrowIfNull(snapshot);

            var active = snapshot.Where(item => item.IsResource == false && item.Phase is "waiting" or "processing" or "applying" or "rejected" or "ready" or "blocked")
                .Select(item => item.DiffId).ToHashSet(StringComparer.Ordinal);

            lock (_activityGate)
            {
                foreach (var id in _activities.Keys.Where(id => active.Contains(id) == false).ToArray())
                {
                    _activities[id].Dispose();
                    _activities.Remove(id);
                }
            }
        }

        public async Task<SourceExportDto> PrepareSourceAsync(CancellationToken cancellation = default)
        {
            var reference = await ReadReferenceAsync(cancellation).ConfigureAwait(false);
            var export = await Exports.EnsureAsync(reference, cancellation).ConfigureAwait(false);
            var verified = await ReadReferenceAsync(cancellation).ConfigureAwait(false);
            if (verified != reference)
                throw new IOException(
                    "The shared reference changed during export preparation. Retry against its current contents.");

            return export;
        }

        private Task<string> ReadReferenceAsync(CancellationToken cancellation)
        {
            return Task.Run(() =>
            {
                cancellation.ThrowIfCancellationRequested();
                var bytes = _content.ReadBytes("Agent/agent-reference.txt");
                if (bytes.Length > 2 * 1024 * 1024)
                    throw new IOException(
                        "The shared reference exceeds its 2 MiB allowance.");

                var text = new UTF8Encoding(false, true).GetString(bytes);

                return text.Length > 0 && text[0] == '\uFEFF'
                    ? text[1..]
                    : text;
            }, cancellation);
        }

        public void QueueAfterCommit()
        {
            Interlocked.Increment(ref _changeVersion);
            lock (_followUpGate)
            {
                if (IsClosing)
                    return;
                var previous = _followUpTask;

                _followUpTask = Task.Run(async () =>
                {
                    try
                    {
                        await previous.ConfigureAwait(false);

                        await AfterCommitAsync().ConfigureAwait(false);
                    }
                    catch (Exception error)
                    {
                        await _errorLog.RecordErrorAsync("engine-follow-up", error, projectName: Name).ConfigureAwait(false);
                    }
                });
            }
        }

        public async Task AfterCommitAsync()
        {
            try
            {
                await RefreshHistoryAsync(true).ConfigureAwait(false);
            }
            catch (Exception error)
            {
                await _errorLog.RecordErrorAsync("engine-follow-up", error, projectName: Name).ConfigureAwait(false);

                FollowUpFailedEvt?.Invoke("The change committed; history display needs refresh: " + error.Message);
            }
        }

        public async Task RefreshHistoryIfChangedAsync(long changeVersion)
        {
            // A change outside the normal publication path requires a fresh folder index.
            var stamp = await Task.Run(async () =>
            {
                var values = new List<string> { changeVersion.ToString(System.Globalization.CultureInfo.InvariantCulture) };
                foreach (var directory in new[] { "state/applied", "state/redo" })
                foreach (var name in await Storage.ListAsync(directory).ConfigureAwait(false))
                {
                    if (Regex.IsMatch(name, "\\Adiff-[A-Za-z0-9_-]+\\.xml\\z", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant) == false)
                        continue;
                    var info = await Storage.InspectAsync(directory + "/" + name).ConfigureAwait(false);
                    values.Add(directory + "/" + name + ":" + info?.Length + ":" + info?.ModifiedAt.Ticks);
                }

                foreach (var path in new[] { "state/base.html", "state/transition.xml" })
                {
                    var info = await Storage.InspectAsync(path).ConfigureAwait(false);
                    values.Add(path + ":" + info?.Length + ":" + info?.ModifiedAt.Ticks);
                }

                return string.Join("|", values);
            }).ConfigureAwait(false);

            if (_presentationStamp == stamp)
                return;

            await RefreshHistoryCoreAsync(false, true, CancellationToken.None).ConfigureAwait(false);

            _presentationStamp = stamp;
        }

        public Task RefreshHistoryAsync(bool announce = false, CancellationToken cancellation = default)
            => RefreshHistoryCoreAsync(announce, false, cancellation);

        private async Task RefreshHistoryCoreAsync(bool announce, bool reload, CancellationToken cancellation, string? openingHash = null)
        {
            await _refresh.WaitAsync(cancellation).ConfigureAwait(false);

            try
            {
                var rows = openingHash != null
                    ? await Session.ReadOpeningHistoryAsync(openingHash, cancellation).ConfigureAwait(false)
                    : reload
                    ? await Session.ReadHistoryAsync(cancellation).ConfigureAwait(false)
                    : await Session.ReadCurrentHistoryAsync(cancellation).ConfigureAwait(false);

                Creation = (await Metadata.ReadAsync(cancellation).ConfigureAwait(false)).Creation;

                var signature = Creation?.Origin + ":" + Creation?.StartingPointResourceId + ":" + Creation?.BaselineCreated
                    + "|" + string.Join("|", rows.Select(row => row.Name + ":" + row.Fingerprint));

                if (_historyInitialized && signature == _historySignature)
                    return;

                var previous = _history.ToDictionary(row => row.Name, StringComparer.Ordinal);
                var recent = rows.FirstOrDefault(row => previous.TryGetValue(row.Name, out var old) == false || old.Fingerprint != row.Fingerprint);
                var reveal = _historyInitialized && (announce || recent != null);
                _history = rows;
                _presentationStamp = null;
                Interlocked.Increment(ref _changeVersion);
                _historySignature = signature;
                Volatile.Write(ref _historyInitialized, true);
                HistoryChangedEvt?.Invoke(new ProjectHistoryUpdateDto(rows, reveal, recent?.Name));
            }
            finally
            {
                _refresh.Release();
            }
        }

        // Drains immutable observations on owned background workers, including final drains.
        public void WriteDiagnostics()
        {
            try
            {
                WriteDiagnosticsCore();
            }
            catch (Exception error)
            {
                DiagnosticFailureReporter.Report("project-engine", error);
            }
        }

        private void WriteDiagnosticsCore()
        {
            var observations = Session.DrainDiagnostics();
            if (observations.Count == 0)
                return;
            var log = new AppLog(_content.Folders.Workspace);
            foreach (var group in observations.GroupBy(item => item.OperationId))
            {
                var rows = group.ToArray();
                var retained = RetainDiagnosticRows(rows);

                var message = "Engine observations=" + rows.Length + "; omitted middle observations=" + (rows.Length - retained.Length)
                    + "; cumulative dropped=" + Session.DroppedDiagnosticObservations + ".\n"
                    + string.Join("\n", retained.Select(item => item.Utc.ToString("O") + " " + item.OperationId + " " + item.Kind
                        + " " + item.Stage + " " + item.Event + " step=" + item.Step + " elapsed=" + item.ElapsedMilliseconds
                        + "ms duration=" + item.DurationMilliseconds + "ms suppressed=" + item.Suppressed));

                log.TryWrite("project-engine", message, rows[0].Reference, projectName: Name);
            }
        }

        internal static OperationObservationDto[] RetainDiagnosticRows(OperationObservationDto[] rows)
        {
            if (rows == null)
                throw new ArgumentNullException(nameof(rows));

            return rows.Length <= 14
                ? rows
                : rows.Take(2).Concat(rows.Skip(rows.Length - 12)).ToArray();
        }

        public Task CloseForCheckpointAsync()
        {
            lock (_followUpGate)
            {
                Session.AssertCheckpointIdle();
                return CloseAsync();
            }
        }

        public Task CloseAsync()
        {
            lock (_followUpGate)
            {
                if (_closeTask != null)
                    return _closeTask;
                Interlocked.Exchange(ref _closing, 1);
                lock (_activityGate)
                {
                    foreach (var lease in _activities.Values)
                        lease.Dispose();
                    _activities.Clear();
                }
                // Keep storage alive until every admitted History refresh has drained.
                var followUp = _followUpTask;

                _closeTask = Task.Run(async () =>
                {
                    try
                    {
                        await followUp.ConfigureAwait(false);
                    }
                    finally
                    {
                        await _project.CloseAsync().ConfigureAwait(false);
                    }
                });

                return _closeTask;
            }
        }

        public void Dispose()
        {
            _ = CloseAsync();
        }
    }
}
