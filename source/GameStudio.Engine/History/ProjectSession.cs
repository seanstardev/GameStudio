using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace GameStudio.Engine
{
    /// <summary>Coordinates reads and exclusive changes to one open project, including Undo and Redo.</summary>
    public sealed class ProjectSession : IDisposable
    {
        public IDataSavePlanner? DataPlanner { get; set; }

        private readonly IProjectStorage _storage;
        private readonly IEngineClock _clock;
        private readonly PatchPlanner _planner;
        private readonly IEngineIdentitySource _identities;
        private readonly XmlHistoryStore _journals;
        private readonly HistoryStartup _startup;
        private readonly StudioMetadataStore _metadata;
        private readonly SemaphoreSlim _admission = new(1, 1);
        private readonly object _control = new();
        private readonly string _gameUid;
        private PreparedProjectChange? _prepared;
        private byte[]? _sourceBytes;
        private GameContainerDto? _sourceContainer;
        private bool _closed;
        private Task? _closing;
        private int _activities;
        private bool _historyReserved;
        private Exception? _publicationFailure;
        private string? _pendingAuthoredHistory;

        private readonly OperationDiagnostics _diagnostics = new();

        internal string? RecoveredOpeningSourceHash { get; private set; }

        public IReadOnlyList<OperationObservationDto> DrainDiagnostics()
            => _diagnostics.Drain();

        public long DroppedDiagnosticObservations
            => _diagnostics.DroppedObservations;

        private ProjectSession(IProjectStorage storage, IEngineClock clock, IEngineIdentitySource identities, string gameUid)
        {
            _storage = storage
                ?? throw new ArgumentNullException(nameof(storage));

            _clock = clock
                ?? throw new ArgumentNullException(nameof(clock));

            _gameUid = gameUid
                ?? throw new ArgumentNullException(nameof(gameUid));

            _identities = identities
                ?? throw new ArgumentNullException(nameof(identities));

            _planner = new PatchPlanner(identities);
            _journals = new XmlHistoryStore(storage, clock, gameUid);
            _metadata = new StudioMetadataStore(storage, identities);
            _startup = new HistoryStartup(storage, gameUid);
        }

        public static Task<ProjectSession> OpenAsync(IProjectStorage storage, CancellationToken cancellation = default)
            => OpenAsync(storage, new EngineClock(), new EngineIdentitySource(), cancellation);

        public static async Task<ProjectSession> OpenAsync(IProjectStorage storage, IEngineClock clock, IEngineIdentitySource identities, CancellationToken cancellation = default)
        {
            if (storage == null)
                throw new ArgumentNullException(nameof(storage));
            if (clock == null)
                throw new ArgumentNullException(nameof(clock));
            if (identities == null)
                throw new ArgumentNullException(nameof(identities));

            if (await storage.InspectAsync(".checkpoint-operation/transaction.xml", cancellation).ConfigureAwait(false) != null)
                throw new InvalidOperationException(
                    "Checkpoint recovery must finish before opening a writable game session.");

            var bytes = await storage.ReadAsync("game.html", cancellation).ConfigureAwait(false)
                ?? throw new FileNotFoundException(
                    "The standalone game.html is missing.");

            var container = await Task.Run(() => ContainerCodec.Read(Decode(bytes)), cancellation).ConfigureAwait(false);

            var session = new ProjectSession(storage, clock, identities, container.GameUid);
            var mutation = await storage.AcquireMutationAsync(cancellation).ConfigureAwait(false);

            try
            {
                session.RecoveredOpeningSourceHash = await session._startup.EnsureAsync(mutation, true, cancellation).ConfigureAwait(false);

                if (session.RecoveredOpeningSourceHash != null)
                {
                    var recovered = await session.GameAsync(cancellation).ConfigureAwait(false);

                    if (ContentIdentity.Hash(recovered) != session.RecoveredOpeningSourceHash)
                        throw new IOException(
                            "The recovered game changed before its session could open.");
                }
            }
            catch
            {
                session.Dispose();
                throw;
            }
            finally
            {
                mutation.Dispose();

                await mutation.Completion.ConfigureAwait(false);
            }

            return session;
        }

        public Task<IReadOnlyList<HistoryEntryDto>> ReadHistoryAsync(CancellationToken cancellation = default)
            => ReadHistoryCoreAsync(true, cancellation);

        public Task<IReadOnlyList<HistoryEntryDto>> ReadCurrentHistoryAsync(CancellationToken cancellation = default)
            => ReadHistoryCoreAsync(false, cancellation);

        public Task<IReadOnlyList<HistoryEntryDto>> ReadOpeningHistoryAsync(string expected, CancellationToken cancellation)
        {
            if (string.IsNullOrWhiteSpace(expected))
                throw new ArgumentException("An opening hash is required.", nameof(expected));

            return ReadHistoryCoreAsync(false, cancellation, expected);
        }

        private Task<IReadOnlyList<HistoryEntryDto>> ReadHistoryCoreAsync(bool reload, CancellationToken cancellation, string? expected = null)
        {
            var admission = _admission.WaitAsync(cancellation);

            return Task.Run(async () =>
            {
                await admission.ConfigureAwait(false);

                try
                {
                    Active();

                    var mutation = await _storage.AcquireMutationAsync(cancellation).ConfigureAwait(false);

                    try
                    {
                        if (reload)
                            _journals.Invalidate();

                        return await _journals.ListAsync(mutation, cancellation, expected).ConfigureAwait(false);
                    }
                    finally
                    {
                        mutation.Dispose();
                        await mutation.Completion.ConfigureAwait(false);
                    }
                }
                finally
                {
                    _admission.Release();
                }
            });
        }

        /// <summary>Captures the source snapshot used to prepare outgoing project material.</summary>
        public Task<ProjectSourceSnapshotDto> CaptureSourceAsync(CancellationToken cancellation = default)
        {
            var admission = _admission.WaitAsync(cancellation);

            return Task.Run(async () =>
            {
                await admission.ConfigureAwait(false);

                try
                {
                    Active();
                    var bytes = await GameAsync(cancellation).ConfigureAwait(false);

                    return new ProjectSourceSnapshotDto(bytes, ContainerCodec.Read(Decode(bytes)));
                }
                finally
                {
                    _admission.Release();
                }
            });
        }

        // Explorer needs the verified bytes only. GameAsync reuses validation for unchanged images.
        /// <summary>Reads the stored game HTML through the open project session.</summary>
        public async Task<byte[]> ReadSavedHtmlAsync(CancellationToken cancellation = default)
        {
            await _admission.WaitAsync(cancellation).ConfigureAwait(false);

            try
            {
                Active();

                return await GameAsync(cancellation).ConfigureAwait(false);
            }
            finally
            {
                _admission.Release();
            }
        }

        public void AssertCheckpointIdle()
        {
            lock (_control)
            {
                Active();
                if (_activities != 0 || _prepared != null || _historyReserved)
                    throw new InvalidOperationException(
                        "Finish this game's activities and pending mutations before changing checkpoints.");

                _journals.Invalidate();
            }
        }

        /// <summary>Registers an operation whose lifetime must be respected by checkpoint admission.</summary>
        public ProjectActivityLease StartActivity()
        {
            lock (_control)
            {
                Active();

                if (_historyReserved)
                    throw new InvalidOperationException(
                        "Wait for this game's history operation before starting an activity.");

                _activities++;

                return new ProjectActivityLease(this);
            }
        }

        public Task<HistoryDetailDto?> ReadHistoryDetailAsync(string name, CancellationToken cancellation = default)
        {
            XmlHistoryStore.Name(name);
            var admission = _admission.WaitAsync(cancellation);

            return Task.Run(async () =>
            {
                await admission.ConfigureAwait(false);

                try
                {
                    Active();
                    var mutation = await _storage.AcquireMutationAsync(cancellation).ConfigureAwait(false);

                    try
                    {
                        var record = await _journals.ReadAsync(mutation, name, cancellation).ConfigureAwait(false);

                        if (record == null)
                            return null;

                        var images = await _journals.ImagesAsync(mutation, name, cancellation).ConfigureAwait(false);

                        return new HistoryDetailDto(record.Entry, record.SourceText, images.CopyBeforeHtml(), images.CopyAfterHtml());
                    }
                    finally
                    {
                        mutation.Dispose();
                        await mutation.Completion.ConfigureAwait(false);
                    }
                }
                finally
                {
                    _admission.Release();
                }
            });
        }

        public async Task<HistoryPreviewDto?> ReadHistoryPreviewAsync(string name, CancellationToken cancellation = default)
        {
            XmlHistoryStore.Name(name);
            await _admission.WaitAsync(cancellation).ConfigureAwait(false);
            IProjectMutation? mutation = null;

            try
            {
                Active();
                mutation = await _storage.AcquireMutationAsync(cancellation).ConfigureAwait(false);
                var record = await _journals.ReadAsync(mutation, name, cancellation).ConfigureAwait(false);

                return record == null
                    ? null
                    : new HistoryPreviewDto(record.Entry, record.SourceText);
            }
            finally
            {
                try
                {
                    if (mutation != null)
                    {
                        mutation.Dispose();
                        await mutation.Completion.ConfigureAwait(false);
                    }
                }
                finally
                {
                    _admission.Release();
                }
            }
        }

        internal void ReleaseActivity()
        {
            lock (_control)
                _activities--;
        }

        /// <summary>Plans an agent edit against the current project. The caller must commit or dispose the prepared change.</summary>
        public Task<PreparedProjectChange> PreparePatchAsync(string diffId, string body, CancellationToken cancellation = default, HistoryAgentDto? agent = null)
        {
            if (diffId == null)
                throw new ArgumentNullException(nameof(diffId));
            if (body == null)
                throw new ArgumentNullException(nameof(body));

            XmlHistoryStore.Name(diffId + ".xml");
            var admission = _admission.WaitAsync(cancellation);

            return Task.Run(() => PreparePatchCoreAsync(diffId, body, cancellation, admission, agent: agent));
        }





        private async Task<PreparedProjectChange> PreparePatchCoreAsync(string diffId, string body, CancellationToken cancellation, Task admission, HistoryAgentDto? agent = null)
        {
            await admission.ConfigureAwait(false);
            IProjectMutation? mutation = null;

            try
            {
                Active();
                cancellation.ThrowIfCancellationRequested();
                var patch = PatchParser.ResponseBody(body);
                mutation = await _storage.AcquireMutationAsync(cancellation).ConfigureAwait(false);
                var history = await MaintainHistoryAsync(mutation, cancellation).ConfigureAwait(false);

                var before = await GameAsync(cancellation).ConfigureAwait(false);
                var previous = await _journals.ReadAsync(mutation, diffId + ".xml", cancellation).ConfigureAwait(false);

                if (previous != null)
                {
                    if (ContentIdentity.EditHash(previous.SourceText) != ContentIdentity.EditHash(patch))
                        throw new InvalidOperationException(
                            "This patch already has a different or incomplete history entry.");

                    if (previous.Entry.State == HistoryStateEnum.Applying)
                    {
                        var restored = previous.Change.RedoGame(before);
                        var html = Decode(restored);

                        var recoveredPlan = new PatchPlanDto(html, previous.Entry.Summary, ContainerCodec.Read(html), previous.Entry.Operations,
                            previous.Entry.SourceFormat == "aider"
                                ? PatchFormatEnum.Aider
                                : previous.Entry.SourceFormat == "aider-explicit"
                                    ? PatchFormatEnum.AiderExplicit
                                : previous.Entry.SourceFormat == "v4a"
                                    ? PatchFormatEnum.V4a
                                    : null);

                        return Publish(new PreparedProjectChange(this, mutation, before, ProjectChangeKindEnum.Patch,
                            Array.Empty<HistoryRangeStepDto>(), diffId, patch, recoveredPlan, agent: agent));
                    }

                    return Publish(new PreparedProjectChange(this, mutation, before, ProjectChangeKindEnum.Patch,
                        Array.Empty<HistoryRangeStepDto>(), diffId, patch, duplicate: true, duplicateHistoryName: diffId + ".xml"));
                }


                if (history.Any(entry => (entry.State != HistoryStateEnum.Applied && entry.State != HistoryStateEnum.Undone)))
                    throw new InvalidOperationException(
                        "Recover the interrupted history before applying more changes.");

                var hash = ContentIdentity.EditHash(patch);

                if (await _metadata.ContainsAsync(hash, cancellation).ConfigureAwait(false))
                    return Publish(new PreparedProjectChange(this, mutation, before, ProjectChangeKindEnum.Patch,
                        Array.Empty<HistoryRangeStepDto>(), diffId, patch, duplicate: true));

                var duplicate = await _journals.FindPatchAsync(mutation, history, hash, cancellation).ConfigureAwait(false);
                if (duplicate != null)
                    return Publish(new PreparedProjectChange(this, mutation, before, ProjectChangeKindEnum.Patch,
                        Array.Empty<HistoryRangeStepDto>(), diffId, patch, duplicate: true, duplicateHistoryName: duplicate));

                var plan = await Task.Run(() => _planner.Plan(ContainerCodec.Read(Decode(before)), patch, cancellation), cancellation).ConfigureAwait(false);

                return Publish(new PreparedProjectChange(this, mutation, before, ProjectChangeKindEnum.Patch,
                    Array.Empty<HistoryRangeStepDto>(), diffId, patch, plan, agent: agent));
            }
            catch (Exception error)
            {
                await AbandonAsync(mutation, error).ConfigureAwait(false);

                throw;
            }
        }

        public async Task<ProjectMutationResultDto> ApplyAsync(string diffId, string body, CancellationToken cancellation = default)
        {
            using var prepared = await PreparePatchAsync(diffId, body, cancellation).ConfigureAwait(false);
            cancellation.ThrowIfCancellationRequested();

            return await prepared.CommitAsync().ConfigureAwait(false);
        }

        public async Task<IReadOnlyList<GameRecordDto>> ReadAuthoredAsync(CancellationToken cancellation = default)
        {
            await _admission.WaitAsync(cancellation).ConfigureAwait(false);

            try
            {
                Active();
                var bytes = await GameAsync(cancellation).ConfigureAwait(false);

                return await Task.Run(() => AuthoredDocumentStore.List(ContainerCodec.Read(Decode(bytes))), cancellation).ConfigureAwait(false);
            }
            finally
            {
                _admission.Release();
            }
        }

        // Hosted readback can finish an accepted transition. Never resubmit the edit or
        // reopen admission on the strength of matching document contents alone.
        public async Task<bool> RecoverAuthoredPublicationAsync()
        {
            string name;
            lock (_control)
            {
                if (_pendingAuthoredHistory == null)
                    return false;

                name = _pendingAuthoredHistory;
            }

            await _admission.WaitAsync().ConfigureAwait(false);

            try
            {
                lock (_control)
                {
                    if (_closed || _pendingAuthoredHistory != name)
                        return false;
                }

                var mutation = await _storage.AcquireMutationAsync(CancellationToken.None).ConfigureAwait(false);

                try
                {
                    await _journals.RecoverAsync(mutation, CancellationToken.None).ConfigureAwait(false);
                    if (await _journals.ConfirmAsync(mutation, name, ProjectChangeKindEnum.Authored).ConfigureAwait(false) == false)
                        return false;

                    await GameAsync(CancellationToken.None).ConfigureAwait(false);
                }
                finally
                {
                    mutation.Dispose();
                    await mutation.Completion.ConfigureAwait(false);
                }

                lock (_control)
                {
                    _pendingAuthoredHistory = null;
                    _publicationFailure = null;
                }

                return true;
            }
            finally
            {
                _admission.Release();
            }
        }

        public async Task<AuthoredWriteResultDto> WriteAuthoredAsync(
            string key, string? payloadJson, string? expectedRevision, bool delete = false,
            CancellationToken cancellation = default)
        {
            using var prepared = await PrepareAuthoredAsync(key, payloadJson, expectedRevision, delete, cancellation).ConfigureAwait(false);
            cancellation.ThrowIfCancellationRequested();

            var record = prepared.DataRecord;

            var result = await prepared.CommitAsync().ConfigureAwait(false);

            return new AuthoredWriteResultDto(record, result.Outcome == MutationOutcomeEnum.Committed, delete, result);
        }

        public Task<PreparedProjectChange> PrepareAuthoredAsync(
            string key, string? payloadJson, string? expectedRevision, bool delete = false,
            CancellationToken cancellation = default)
        {
            RecordValidation.Path("data", key);
            RecordValidation.Revision(expectedRevision);

            if (delete == false && payloadJson == null)
                throw new ArgumentNullException(nameof(payloadJson));

            var admission = _admission.WaitAsync(cancellation);

            return Task.Run(() => PrepareAuthoredCoreAsync(key, payloadJson, expectedRevision, delete, cancellation, admission));
        }

        private async Task<PreparedProjectChange> PrepareAuthoredCoreAsync(
            string key, string? payloadJson, string? expectedRevision, bool delete,
            CancellationToken cancellation, Task admission)
        {
            await admission.ConfigureAwait(false);
            IProjectMutation? mutation = null;
            GameStudio.History.HistoryCommitPlan? historyPlan = null;

            try
            {
                Active();
                mutation = await _storage.AcquireMutationAsync(cancellation).ConfigureAwait(false);

                await _startup.EnsureAsync(mutation, false, cancellation).ConfigureAwait(false);

                historyPlan = await Task.Run(() => _journals.Session(mutation, CancellationToken.None).PrepareCommit(cancellation), cancellation).ConfigureAwait(false);
                var history = historyPlan.Overview.Entries;
                var before = await GameAsync(cancellation).ConfigureAwait(false);

                if (history.Any(entry => (entry.State != "applied" && entry.State != "undone")))
                    throw new InvalidOperationException(
                        "Recover the interrupted history before saving authored documents.");

                var container = _sourceContainer
                    ?? throw new InvalidOperationException(
                        "Verified source container is missing after the game read.");

                var (plan, dataRecord) = await DataSavePlan.PrepareAsync(DataPlanner, container, key,
                    delete
                        ? null
                        : payloadJson,
                    expectedRevision, _identities, cancellation).ConfigureAwait(false);

                cancellation.ThrowIfCancellationRequested();

                var id = "diff-authored-" + _identities.NewId();
                XmlHistoryStore.Name(id + ".xml");

                return Publish(new PreparedProjectChange(this, mutation, before, ProjectChangeKindEnum.Authored,
                    Array.Empty<HistoryRangeStepDto>(), id, "", plan, unchanged: plan == null, historyKind: "data", documentKey: key, dataRecord: dataRecord, historyPlan: historyPlan));
            }
            catch (Exception error)
            {
                historyPlan?.Dispose();

                await AbandonAsync(mutation, error).ConfigureAwait(false);

                throw;
            }
        }

        public Task<PreparedProjectChange> PrepareHistoryAsync(HistoryDirectionEnum direction, IEnumerable<string> names, CancellationToken cancellation = default)
        {
            if (names == null)
                throw new ArgumentNullException(nameof(names));

            var owned = names.ToArray();

            if (direction != HistoryDirectionEnum.Undo && direction != HistoryDirectionEnum.Redo)
                throw new ArgumentOutOfRangeException(nameof(direction));
            if (owned.Length == 0 || owned.Any(name => name == null) || owned.Distinct(StringComparer.Ordinal).Count() != owned.Length)
                throw new ArgumentException(
                    "Select a nonempty, distinct history range.", nameof(names));

            var admission = _admission.WaitAsync(cancellation);

            return Task.Run(() => PrepareHistoryCoreAsync(direction, owned, cancellation, admission));
        }

        private async Task<PreparedProjectChange> PrepareHistoryCoreAsync(HistoryDirectionEnum direction, string[] selected, CancellationToken cancellation, Task admission)
        {
            var undo = direction == HistoryDirectionEnum.Undo;
            await admission.ConfigureAwait(false);
            IProjectMutation? mutation = null;

            try
            {
                lock (_control)
                {
                    Active();

                    if (_activities != 0)
                        throw new InvalidOperationException(
                            "Stop this game's activities before changing its history.");

                    _historyReserved = true;
                }

                mutation = await _storage.AcquireMutationAsync(cancellation).ConfigureAwait(false);
                var history = await MaintainHistoryAsync(mutation, cancellation).ConfigureAwait(false);
                var expected = HistoryQuery.Range(history, direction, selected[selected.Length - 1]);

                if (expected.SequenceEqual(selected) == false)
                    throw new InvalidOperationException(
                        "History range changed. Review the selection and try again.");

                var before = await GameAsync(cancellation).ConfigureAwait(false);
                var current = before;
                var steps = new List<HistoryRangeStepDto>();
                var byName = history.ToDictionary(entry => entry.Name, StringComparer.Ordinal);

                for (var index = 0; index < selected.Length; index++)
                {
                    var record = await _journals.ReadAsync(mutation, selected[index], cancellation).ConfigureAwait(false)
                        ?? throw new IOException(
                            "History changed during preflight.");

                    if (record.Entry.Fingerprint != byName[selected[index]].Fingerprint)
                        throw new InvalidDataException(
                            "Selected history changed before preflight. Refresh the history and try again.");

                    var after = undo
                        ? record.Change.UndoGame(current)
                        : record.Change.RedoGame(current);

                    current = after;
                    steps.Add(new HistoryRangeStepDto(record.Entry.Name, record.Entry.Fingerprint));
                }

                var kind = undo
                    ? ProjectChangeKindEnum.Undo
                    : ProjectChangeKindEnum.Redo;

                return Publish(new PreparedProjectChange(this, mutation, before, kind, steps));
            }
            catch (Exception error)
            {
                await AbandonAsync(mutation, error).ConfigureAwait(false);

                throw;
            }
        }

        public async Task<ProjectMutationResultDto> ChangeHistoryAsync(HistoryDirectionEnum direction, IEnumerable<string> names, CancellationToken cancellation = default)
        {
            using var prepared = await PrepareHistoryAsync(direction, names, cancellation).ConfigureAwait(false);
            cancellation.ThrowIfCancellationRequested();

            return await prepared.CommitAsync().ConfigureAwait(false);
        }

        public Task CloseAsync()
        {
            PreparedProjectChange? pending;
            Task closing;

            lock (_control)
            {
                _closed = true;
                pending = _prepared;
                _closing ??= DrainAsync();
                closing = _closing;
            }

            pending?.Dispose();

            return closing;
        }

        public void Dispose()
        {
            _ = CloseAsync();
        }

        internal Task<ProjectMutationResultDto> CommitAsync(PreparedProjectChange prepared)
        {
            lock (_control)
            {
                Active();

                if (ReferenceEquals(_prepared, prepared) == false || prepared.Begin() == false)
                    throw new InvalidOperationException(
                        "This preparation is stale, foreign or already used.");

                return Task.Run(() => CommitCoreAsync(prepared));
            }
        }

        private async Task<ProjectMutationResultDto> CommitCoreAsync(PreparedProjectChange prepared)
        {
            using var diagnostic = _diagnostics.Begin(prepared.Kind.ToString(), prepared.DiffId
                ?? "");

            var completed = 0;

            var total = prepared.Kind == ProjectChangeKindEnum.Patch || prepared.Kind == ProjectChangeKindEnum.Authored
                ? 1
                : prepared.Range.Count;

            string? currentName = null;
            var outcome = MutationOutcomeEnum.NotApplied;
            Exception? operationError = null;

            try
            {
                if (prepared.Duplicate)
                {
                    outcome = MutationOutcomeEnum.AlreadyReceived;


                    return new ProjectMutationResultDto(MutationOutcomeEnum.AlreadyReceived, 0, 0, prepared.DuplicateHistoryName);
                }

                // Before was fully validated during preparation. Compare fresh exact bytes instead of parsing it again.
                var current = await _storage.ReadAsync("game.html", CancellationToken.None).ConfigureAwait(false);

                if (current == null || Equal(current, prepared.Before) == false)
                    throw new IOException(
                        "Files changed while preparing the operation; no replacement was admitted.");

                if (prepared.Unchanged)
                {
                    outcome = MutationOutcomeEnum.Unchanged;

                    return new ProjectMutationResultDto(outcome, 0, 0, null);
                }

                if (prepared.Kind == ProjectChangeKindEnum.Patch || prepared.Kind == ProjectChangeKindEnum.Authored)
                {
                    var redoHashes = new List<string>();

                    var existingHistory = prepared.HistoryPlan == null
                        ? await _journals.ListAsync(prepared.Mutation, CancellationToken.None).ConfigureAwait(false)
                        : Array.AsReadOnly(prepared.HistoryPlan.Overview.Entries.TakeWhile(row => row.State == "undone").Select((row, index) =>
                            XmlHistoryMapper.Entry(row, prepared.HistoryPlan.Overview.Entries.Count - index)).ToArray());

                    foreach (var row in existingHistory)
                    {
                        if (row.State != HistoryStateEnum.Undone || row.Kind != "regular")
                            continue;

                        var old = prepared.HistoryPlan == null
                            ? await _journals.ReadAsync(prepared.Mutation, row.Name, CancellationToken.None).ConfigureAwait(false)
                            : new XmlHistoryRecordDto(prepared.HistoryPlan.ReadChange(XmlHistoryStore.Id(row.Name)));

                        if (old == null)
                            throw new IOException(
                                "Redo disappeared before replay protection could be preserved.");

                        redoHashes.Add(ContentIdentity.EditHash(old.SourceText));
                    }

                    if (redoHashes.Count != 0)
                        await _metadata.RecordManyAsync(prepared.Mutation, redoHashes, CancellationToken.None).ConfigureAwait(false);

                    currentName = prepared.DiffId + ".xml";
                    outcome = MutationOutcomeEnum.RecoveryRequired;

                    using var stage = diagnostic.StartStage("publish-xml-history");
                    await _journals.CommitAsync(prepared.Mutation, prepared, CancellationToken.None).ConfigureAwait(false);
                    stage.Complete();

                    _sourceBytes = prepared.Patch!.CopyHtml();
                    _sourceContainer = prepared.Patch.Container;
                    completed = 1;
                    outcome = MutationOutcomeEnum.Committed;

                    if (prepared.Kind == ProjectChangeKindEnum.Patch)
                        await _metadata.RecordAsync(prepared.Mutation, ContentIdentity.EditHash(prepared.Body!), CancellationToken.None).ConfigureAwait(false);


                    if (prepared.HistoryPlan == null)
                        await MaintainHistoryAsync(prepared.Mutation, CancellationToken.None).ConfigureAwait(false);
                }
                else
                {
                    foreach (var step in prepared.Range)
                    {
                        currentName = step.Name;

                        var record = await _journals.ReadAsync(prepared.Mutation, step.Name, CancellationToken.None).ConfigureAwait(false)
                            ?? throw new IOException(
                                "History record disappeared during execution.");

                        if (record.Entry.Fingerprint != step.Fingerprint)
                            throw new IOException(
                                "History record changed during the operation.");

                        outcome = MutationOutcomeEnum.RecoveryRequired;
                        await ChangeStepAsync(prepared.Mutation, record, prepared.Kind == ProjectChangeKindEnum.Undo, diagnostic).ConfigureAwait(false);
                        completed++;
                        outcome = MutationOutcomeEnum.PartiallyCommitted;
                    }
                }

                outcome = MutationOutcomeEnum.Committed;

                return new ProjectMutationResultDto(outcome, completed, total, currentName);
            }
            catch (Exception error)
            {
                if (outcome == MutationOutcomeEnum.RecoveryRequired && currentName != null)
                {
                    try
                    {
                        if (await _journals.ConfirmAsync(prepared.Mutation, currentName, prepared.Kind).ConfigureAwait(false))
                        {
                            completed++;

                            outcome = completed == total
                                ? MutationOutcomeEnum.CommittedWithWarning
                                : MutationOutcomeEnum.PartiallyCommitted;
                        }
                    }
                    catch (Exception verificationError)
                    {
                        error = new AggregateException(error, verificationError);
                    }
                }

                operationError = error;

                if (outcome == MutationOutcomeEnum.Committed || outcome == MutationOutcomeEnum.AlreadyReceived)
                    outcome = MutationOutcomeEnum.CommittedWithWarning;

                if (prepared.Kind == ProjectChangeKindEnum.Authored
                    && outcome is MutationOutcomeEnum.RecoveryRequired or MutationOutcomeEnum.CommittedWithWarning)
                {
                    lock (_control)
                    {
                        _publicationFailure = error;
                        _pendingAuthoredHistory = currentName;
                    }
                }

                throw new ProjectMutationException(new ProjectMutationResultDto(outcome, completed, total, currentName), error);
            }
            finally
            {
                try
                {
                    await prepared.FinishAsync().ConfigureAwait(false);
                }
                catch (Exception releaseError)
                {
                    if (prepared.Kind == ProjectChangeKindEnum.Authored)
                    {
                        lock (_control)
                        {
                            _publicationFailure = releaseError;
                            _pendingAuthoredHistory = currentName;
                        }
                    }

                    if (outcome == MutationOutcomeEnum.Committed || outcome == MutationOutcomeEnum.AlreadyReceived)
                        outcome = MutationOutcomeEnum.CommittedWithWarning;

                    Exception failure = operationError == null
                        ? releaseError
                        : new AggregateException(operationError, releaseError);

                    throw new ProjectMutationException(new ProjectMutationResultDto(outcome, completed, total, currentName), failure);
                }
                finally
                {
                    diagnostic.Finish(outcome.ToString());
                }
            }
        }

        internal void Release(PreparedProjectChange prepared)
        {
            lock (_control)
            {
                if (ReferenceEquals(_prepared, prepared) == false)
                    return;

                _prepared = null;
                _historyReserved = false;
            }

            _admission.Release();
        }

        private async Task<IReadOnlyList<HistoryEntryDto>> MaintainHistoryAsync(IProjectMutation mutation, CancellationToken cancellation)
        {
            await _startup.EnsureAsync(mutation, false, cancellation).ConfigureAwait(false);

            return await _journals.ListAsync(mutation, cancellation).ConfigureAwait(false);
        }

        private async Task ChangeStepAsync(IProjectMutation mutation, XmlHistoryRecordDto record, bool undo, OperationScope diagnostic)
        {
            using var stage = diagnostic.StartStage(undo
                ? "vcdiff-undo"
                : "vcdiff-redo");

            await _journals.ChangeStepAsync(mutation, record.Entry.Name, undo, CancellationToken.None).ConfigureAwait(false);
            stage.Complete();
        }







        private PreparedProjectChange Publish(PreparedProjectChange prepared)
        {
            lock (_control)
            {
                Active();
                _prepared = prepared;
            }

            return prepared;
        }

        private async Task<byte[]> GameAsync(CancellationToken cancellation)
        {
            var bytes = await _storage.ReadAsync("game.html", cancellation).ConfigureAwait(false)
                ?? throw new FileNotFoundException(
                    "The standalone game.html is missing.");

            if (_sourceBytes != null && bytes.SequenceEqual(_sourceBytes) && _sourceContainer != null)
                return bytes;

            var catalog = await Task.Run(() => ContainerCodec.Read(Decode(bytes)), cancellation).ConfigureAwait(false);

            if (catalog.GameUid != _gameUid)
                throw new InvalidOperationException(
                    "This project session's game identity changed.");

            _sourceBytes = bytes.ToArray();
            _sourceContainer = catalog;

            return bytes;
        }

        private async Task DrainAsync()
        {
            await _admission.WaitAsync().ConfigureAwait(false);
            _sourceBytes = null;
            _sourceContainer = null;
            _admission.Release();
        }

        private async Task AbandonAsync(IProjectMutation? mutation, Exception original)
        {
            try
            {
                if (mutation != null)
                {
                    mutation.Dispose();

                    await mutation.Completion.ConfigureAwait(false);
                }
            }
            catch (Exception cleanup)
            {
                throw new AggregateException(original, cleanup);
            }
            finally
            {
                lock (_control)
                    _historyReserved = false;

                _admission.Release();
            }
        }

        private void Active()
        {
            lock (_control)
            {
                if (_closed)
                    throw new ObjectDisposedException(nameof(ProjectSession));
                if (_publicationFailure != null)
                    throw new InvalidOperationException(
                        "Data save could not finish. Reopen the project to recover before continuing.", _publicationFailure);
            }
        }



        private static bool Equal(byte[] left, byte[] right)
            => left.SequenceEqual(right);

        private static string Decode(byte[] bytes)
            => new UTF8Encoding(false, true).GetString(bytes);
    }
}
