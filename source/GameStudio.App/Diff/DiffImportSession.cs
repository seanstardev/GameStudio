using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using GameStudio.Core.Response;
using GameStudio.Engine;

namespace GameStudio.App
{
    /// <summary>Collects and validates candidate responses and waits for an explicit decision before applying a change.</summary>
    internal sealed class DiffImportSession : IDisposable
    {
        private sealed record CandidateFaultDto(string Hash, string Route, DiffValidationDto Assessment,
            bool Repeated, int AcquisitionCandidate, int BodyInCandidate, RejectedPatchEvidenceDto Evidence);

        private readonly IDiffResponseSource _source;
        private readonly IDiffCandidateValidator _validator;
        private readonly ProjectFilesProxy _files;
        private readonly AppLog _log;
        private readonly string _provider;
        private readonly RejectedFaultNoticeModel _faultNotices;
        private readonly SemaphoreSlim _applicationGate;
        private readonly CancellationTokenSource _cancellation = new();
        private readonly object _commitGate = new();
        private bool _started;
        private bool _disposed;
        private bool _committing;
        private bool _cancelRequested;
        private Task _cancelCallbacks = Task.CompletedTask;
        private TaskCompletionSource<bool>? _approval;
        private string? _selectedBody;
        private bool _applyRequested;
        private bool _discarding;
        private bool _applyRejected;

        private readonly Channel<IReadOnlyList<string>> _clipboard = Channel.CreateBounded<IReadOnlyList<string>>(
            new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropOldest, SingleReader = true });

        private Task<IReadOnlyList<string>>? _pageRead;
        private Task<bool>? _clipboardReady;
        private Task _readCleanup = Task.CompletedTask;
        private string? _diffId;
        private DiffImportPhaseEnum? _phase;
        private string? _message;
        private readonly HashSet<string> _attempted = new(StringComparer.Ordinal);
        private string? _lastOperationFailure;
        private readonly Dictionary<string, DiffValidationDto> _rejected = new(StringComparer.Ordinal);
        private readonly HashSet<string> _recordedSuppressions = new(StringComparer.Ordinal);
        private bool _copiedThisRead;
        private readonly Dictionary<string, string> _candidateRoutes = new(StringComparer.Ordinal);
        private readonly HashSet<string> _instructionExamples = new(StringComparer.Ordinal);
        private readonly HashSet<string> _ignoredInstructionExamples = new(StringComparer.Ordinal);
        private DiffReadContextDto? _readContext;
        private DiffWatchProgress? _progress;
        private RejectedPatchEvidenceDto? _activePatchEvidence;

        public event Action<DiffImportPhaseEnum, string>? ChangedEvt;
        public HistoryAgentDto? Agent { get; init; }
        public string TaskDescription { get; init; } = "";
        public PendingUpdateDto? Pending { get; private set; }
        public UpdatePreviewDto? Preview { get; set; }
        public Func<string, bool>? AlreadyOffered { get; init; }
        public bool CanApply
            => Pending != null && _attempted.Contains(Pending.Hash) == false;
        public bool IsListening
            => IsBusy && _phase != DiffImportPhaseEnum.Ready && _applyRequested == false && _selectedBody == null;

        public bool RequestApply()
        {
            if (_phase is not (DiffImportPhaseEnum.Ready or DiffImportPhaseEnum.Blocked) || _approval == null || _applyRequested || _discarding || CanApply == false)
                return false;
            _applyRequested = true;
            SetState(DiffImportPhaseEnum.Processing, "Queued for application…");

            return _approval.TrySetResult(true);
        }

        public bool BeginDiscard()
        {
            if (_phase is not (DiffImportPhaseEnum.Ready or DiffImportPhaseEnum.Blocked) || _applyRequested || _discarding)
                return false;
            _discarding = true;
            SetState(DiffImportPhaseEnum.Processing, "Discarding ready update…");

            return true;
        }

        public bool IsBusy { get; private set; }
        public bool AwaitsCaptureFrom(IDiffResponseSource page)
            => ReferenceEquals(page, _source) && AcceptsClipboard;

        public bool AcceptsClipboard
            => _disposed == false && IsListening && _phase is DiffImportPhaseEnum.Waiting or DiffImportPhaseEnum.Rejected;

        public Task ReadCleanup
            => _readCleanup;

        public DiffImportSession(IDiffResponseSource source, IDiffCandidateValidator validator,
            ProjectFilesProxy files, AppLog log, string provider, SemaphoreSlim applicationGate)
            : this(source, validator, files, log, provider, applicationGate, TimeProvider.System)
        {
        }

        internal DiffImportSession(IDiffResponseSource source, IDiffCandidateValidator validator,
            ProjectFilesProxy files, AppLog log, string provider, SemaphoreSlim applicationGate, TimeProvider clock)
        {
            ArgumentNullException.ThrowIfNull(source);
            ArgumentNullException.ThrowIfNull(validator);
            ArgumentNullException.ThrowIfNull(files);
            ArgumentNullException.ThrowIfNull(log);
            ArgumentException.ThrowIfNullOrWhiteSpace(provider);
            ArgumentNullException.ThrowIfNull(applicationGate);
            _source = source;
            _validator = validator;
            _files = files;
            _log = log;
            _provider = provider;
            _applicationGate = applicationGate;
            _faultNotices = RejectedFaultNoticeModel.ForOpenGame(files, clock);
        }

        public Task RunAsync(ProjectPacketDto packet)
            => RunCoreAsync(packet, null);

        public Task RunValidatedAsync(ProjectPacketDto packet, string body)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(body);

            return RunCoreAsync(packet, body);
        }

        private async Task RunCoreAsync(ProjectPacketDto packet, string? validatedBody)
        {
            ArgumentNullException.ThrowIfNull(packet);
            ObjectDisposedException.ThrowIf(_disposed, this);

            if (_started)
                throw new InvalidOperationException(
                    "A diff import session can only be started once.");

            var trace = new DiffWatchLog(_log, packet.DiffId, _provider, packet.ProjectName);
            _selectedBody = validatedBody;
            _started = true;
            _diffId = packet.DiffId;
            IsBusy = true;
            var token = _cancellation.Token;
            string? selectedHash = null;
            SetState(DiffImportPhaseEnum.Waiting, "Waiting for patch edits…");

            var progress = new DiffWatchProgress(_log, trace.WatchId, packet.ActivityId, packet.DiffId, packet.ProjectName, _provider);
            _progress = progress;

            try
            {
                progress.SetState("Waiting", "starting-diagnostics");

                await trace.RecordAsync("started", JsonSerializer.Serialize(new { outgoingFormat = packet.OutgoingFormat, acceptedFormats = new[] { "v4a", "aider", "aider-explicit" } }));

                if (validatedBody == null)
                    await RememberInstructionExamplesAsync(packet, trace, token);

                if (_source is IDiffReadDiagnostics initial && initial.LastDiffRead is { } baseline)
                {
                    using var snapshot = JsonDocument.Parse(baseline.Metadata);

                    var stage = snapshot.RootElement.TryGetProperty("snapshotPhase", out var phase) && phase.GetString() == "initial"
                        ? "initial-snapshot-finished"
                        : "restart-scan";

                    await trace.RecordAsync(stage, baseline.Metadata, baseline.Signature);
                }

                while (true)
                {
                    if (_selectedBody == null)
                        await Task.Delay(TimeSpan.FromSeconds(2), token);

                    var applicationAttempted = false;

                    try
                    {
                        _activePatchEvidence = null;
                        progress.SetState(_phase.GetValueOrDefault().ToString(), "acquiring-response");

                        var candidates = _selectedBody == null
                            ? await ReadCandidatesAsync(packet.DiffId, trace, token)
                            : new[] { _selectedBody };

                        token.ThrowIfCancellationRequested();

                        var read = _readContext?.Diagnostics
                            ?? (_source as IDiffReadDiagnostics)?.LastDiffRead;

                        if (_copiedThisRead == false && read != null)
                        {
                            progress.SetState(_phase.GetValueOrDefault().ToString(), "recording-scan-diagnostics");

                            foreach (var failure in read.ErrorReports)
                                await trace.RecordFailureAsync(failure, _readContext?.ReadId, packet.ActivityId);

                            foreach (var ignored in read.IgnoredDownloads)
                                await trace.RecordIgnoredDownloadAsync(ignored, _readContext?.ReadId, packet.ActivityId);

                            await trace.RecordAsync("scan", read.Metadata, read.Signature);
                        }
                        if (candidates.Count == 0)
                            continue;
                        if (candidates.Count > 16 || candidates.Sum(item => (long)item.Length) > 4194304)
                            throw new InvalidDataException(
                                "Too many patch candidates were found. Ask for one definitive response.");

                        progress.SetState(_phase.GetValueOrDefault().ToString(), "validating-candidates");

                        var json = _selectedBody
                            ?? await ChooseCandidateAsync(packet, candidates, trace, token);

                        token.ThrowIfCancellationRequested();
                        if (json == null)
                        {
                            if (_phase == DiffImportPhaseEnum.Processing)
                                SetState(DiffImportPhaseEnum.Waiting, "Waiting for patch edits…");
                            progress.SetState(_phase.GetValueOrDefault().ToString(), "waiting-for-response");

                            continue;
                        }

                        var selectedEvidence = _activePatchEvidence;

                        var selectedPatches = selectedEvidence == null
                            ? Array.Empty<RejectedPatchEvidenceDto>()
                            : new[] { selectedEvidence };

                        selectedHash = Hash(json);
                        await trace.RecordAsync("selected", JsonSerializer.Serialize(new { sha256 = selectedHash, characters = json.Length }));

                        var task = TaskDescription.Length == 0
                            ? packet.LaunchMessage
                            : TaskDescription;

                        Pending = new PendingUpdateDto(packet.ActivityId, packet.DiffId, json, _provider,
                            task[..Math.Min(32768, task.Length)], Agent, packet.OutgoingFormat, packet.MaxProjectPartBytes, packet.ProjectPartCount, packet.Upload);

                        token.ThrowIfCancellationRequested();
                        _approval = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                        _applyRequested = false;
                        // Once selected, subsequent page or clipboard responses cannot replace this update.
                        _selectedBody = json;

                        var stage = _applyRejected
                            ? DiffImportPhaseEnum.Blocked
                            : DiffImportPhaseEnum.Ready;

                        var notice = _applyRejected
                            ? "Update could not be applied. Review the fault or discard it."
                            : "New update ready. Apply when you are ready.";

                        SetState(stage, notice);
                        await _approval.Task.WaitAsync(token);
                        SetState(DiffImportPhaseEnum.Processing, "Queued for application…");
                        progress.SetState("Processing", "waiting-for-application");
                        await _applicationGate.WaitAsync(token);

                        try
                        {
                            if (await Task.Run(() => _files.WasPatchApplied(selectedHash), token))
                            {
                                SetState(DiffImportPhaseEnum.Succeeded, "This update was already applied.");
                                return;
                            }

                            if (_validator.ValidatesDuringApply == false)
                            {
                                progress.SetState("Processing", "validating-before-apply");

                                var current = await _validator.ValidateDiffAsync("diff-" + selectedHash, json, token);
                                if (current.Valid == false)
                                {
                                    await ReportRejectionAsync(packet, "Patch rejected: " + current.Reason + "\n" + current.Details
                                        + "\nNothing was applied. " + ActivityFeedback.CorrectionRequest, trace, patches: selectedPatches);

                                    continue;
                                }
                            }

                            lock (_commitGate)
                            {
                                if (_cancelRequested)
                                    throw new OperationCanceledException(token);
                                token.ThrowIfCancellationRequested();

                                if (_files.ActiveProjectName != packet.ProjectName)
                                    throw new InvalidOperationException(
                                        "The selected project changed; response rejected.");

                                _committing = true;
                            }

                            SetState(DiffImportPhaseEnum.Applying, "Applying diff and saving history…");
                            _attempted.Add(selectedHash);
                            applicationAttempted = true;
                            var message = await _validator.ApplyAgentDiffAsync("diff-" + selectedHash, json, packet.ProjectName, Agent);

                            try
                            {
                                await Task.Run(() => _files.RecordAppliedPatch(selectedHash));
                            }
                            catch (Exception error)
                            {
                                // The durable history ID is also content-derived. Never misreport a committed save as rejected.
                                await Task.Run(() => _log.TryWriteError("diff-receipt", error, packet.DiffId, _provider, packet.ProjectName));
                            }

                            SetState(DiffImportPhaseEnum.Succeeded, message);
                        }
                        catch (InvalidDataException error) when (error.Data["contentRejected"] is true)
                        {
                            _attempted.Remove(selectedHash);
                            await ReportRejectionAsync(packet, "Patch rejected: " + error.Message
                                + "\nNothing was applied. " + ActivityFeedback.CorrectionRequest, trace, patches: selectedPatches);

                            continue;
                        }
                        finally
                        {
                            _committing = false;
                            _applicationGate.Release();
                        }

                        return;
                    }
                    catch (OperationCanceledException) when (token.IsCancellationRequested)
                    {
                        throw;
                    }
                    catch (Exception error)
                    {
                        var warning = applicationAttempted
                            ? "Application was not confirmed. Check this game's history before restarting; this patch will not be submitted again automatically."
                            : Pending != null
                                ? "Studio could not apply the received update. Review the fault or discard it."
                                : "Studio could not read or validate the response. Listening continues.";

                        await _log.RecordErrorAsync("diff-operation", error, packet.DiffId, _provider, packet.ProjectName, "Watch: " + trace.WatchId);

                        var message = warning + "\n" + error.Message;
                        if (_lastOperationFailure != message)
                        {
                            _lastOperationFailure = message;
                            var activeEvidence = _activePatchEvidence;

                            var captured = activeEvidence == null
                                ? Array.Empty<RejectedPatchEvidenceDto>()
                                : new[] { activeEvidence };

                            await ReportRejectionAsync(packet, message, trace, patches: captured);
                        }
                        if (_selectedBody != null)
                            await Task.Delay(TimeSpan.FromSeconds(2), token);
                    }
                }
            }
            catch (OperationCanceledException) when (_cancellation.IsCancellationRequested)
            {
                if (IsBusy)
                    SetState(DiffImportPhaseEnum.Canceled, "Canceled");
            }
            catch (Exception error)
            {
                if (_cancellation.IsCancellationRequested == false)
                {
                    var detail = error.GetType().Name + ": " + error.Message + "\nWatch: " + trace.WatchId;

                    if (error.Data["diffDiagnostics"] is string diagnostics)
                        detail += "\nParse diagnostics: " + diagnostics;

                    var logFile = await Task.Run(() => _log.TryWriteError("diff-import", error,
                        packet.DiffId, _provider, packet.ProjectName, detail));

                    var suffix = logFile == null
                        ? " (diagnostic log unavailable)"
                        : " · logs/" + Path.GetFileName(logFile);

                    SetState(DiffImportPhaseEnum.Failed, error.Message + suffix);
                }
            }
            finally
            {
                Task callbacks;
                lock (_commitGate)
                    callbacks = _cancelCallbacks;

                try
                {
                    await callbacks;
                }
                catch (Exception callbackError)
                {
                    await _log.RecordErrorAsync("diff-cancel-callback", callbackError, packet.DiffId, _provider, packet.ProjectName);
                }

                try
                {
                    if (validatedBody == null)
                        await _source.StopDiffWatchAsync(packet.DiffId);
                }
                catch (Exception cleanupError)
                {
                    await _log.RecordErrorAsync("diff-watch-cleanup", cleanupError, packet.DiffId, _provider, packet.ProjectName, "Watch: " + trace.WatchId);
                }

                await trace.RecordAsync("finished", JsonSerializer.Serialize(new { phase = _phase?.ToString(), selectedSha256 = selectedHash }), terminal: true);

                await progress.StopAsync();

                _clipboard.Writer.TryComplete();
                while (_clipboard.Reader.TryRead(out _))
                {
                    // Release any unconsumed copied document on terminal completion.
                }

                var pending = _pageRead;
                if (pending == null || pending.IsCompleted)
                {
                    _ = pending?.Exception;
                    _cancellation.Dispose();
                }
                else
                {
                    // A native page read cannot be forcibly canceled. Retain its token
                    // and observe eventual completion without blocking clipboard apply.
                    _readCleanup = pending.ContinueWith(task =>
                    {
                        _ = task.Exception;
                        _cancellation.Dispose();
                    }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
                }
            }
        }

        public bool OfferClipboardCandidates(string diffId, IReadOnlyList<string> candidates)
        {
            ArgumentNullException.ThrowIfNull(diffId);
            ArgumentNullException.ThrowIfNull(candidates);
            if (AcceptsClipboard == false || diffId != _diffId || candidates.Count is 0 or > 16
                || candidates.Any(item => item == null || item.Length > DiffClipboardParser.MaxCandidateCharacters)
                || candidates.Sum(item => (long)item.Length) > DiffClipboardParser.MaxTextCharacters)
            {
                return false;
            }

            return _clipboard.Writer.TryWrite(Array.AsReadOnly(candidates.ToArray()));
        }

        private async Task<IReadOnlyList<string>> ReadCandidatesAsync(string diffId, DiffWatchLog trace, CancellationToken token)
        {
            _clipboard.Reader.TryRead(out var copied);
            if (copied != null)
                _clipboardReady = null;
            else
            {
                _pageRead ??= ReadPageAsync(diffId, token);
                _clipboardReady ??= _clipboard.Reader.WaitToReadAsync(token).AsTask();

                await Task.WhenAny(_pageRead, _clipboardReady);
                token.ThrowIfCancellationRequested();
                if (_clipboard.Reader.TryRead(out copied))
                    _clipboardReady = null;
            }

            IReadOnlyList<string> page = Array.Empty<string>();
            _readContext = null;
            // A clipboard copy and a page scan are separate reads. Preserve a ready page
            // result for the next iteration instead of mixing it into the copy's report.
            if (copied == null && _pageRead is { IsCompleted: true } completed)
            {
                _pageRead = null;

                page = await completed;
                _readContext = (_source as IDiffReadContextSource)?.GetReadContext(diffId);
            }

            token.ThrowIfCancellationRequested();
            if (copied != null)
                await trace.RecordAsync("clipboard-candidates", JsonSerializer.Serialize(new { copies = copied.Count, characters = copied.Sum(item => (long)item.Length) }));

            var clipboard = copied
                ?? Array.Empty<string>();

            _copiedThisRead = copied != null;
            _candidateRoutes.Clear();
            foreach (var value in page)
                _candidateRoutes[value] = _readContext?.Origins.GetValueOrDefault(value)
                    ?? "browser-unspecified";

            foreach (var value in clipboard)
                _candidateRoutes[value] = _candidateRoutes.ContainsKey(value)
                    ? "browser+clipboard"
                    : "clipboard";

            return Array.AsReadOnly(page.Concat(clipboard).Distinct(StringComparer.Ordinal).ToArray());
        }

        private async Task<IReadOnlyList<string>> ReadPageAsync(string diffId, CancellationToken token)
        {
            var number = _progress?.BeginRead()
                ?? 0;

            try
            {
                IReadOnlyList<string> candidates;

                if (_source is IDiffResponseCandidates multiple)
                    candidates = await multiple.ReadDiffCandidatesAsync(diffId, token);
                else
                {
                    var candidate = await _source.ReadDiffAsync(diffId, token);

                    candidates = candidate == null
                        ? Array.Empty<string>()
                        : new[] { candidate };
                }

                var context = (_source as IDiffReadContextSource)?.GetReadContext(diffId);

                var read = context?.Diagnostics
                    ?? (_source as IDiffReadDiagnostics)?.LastDiffRead;

                var result = read?.Status
                    ?? "completed";

                _progress?.EndRead(number, result, candidates.Count, context?.ReadId, read?.Metadata);

                return candidates;
            }
            catch (Exception error)
            {
                var result = error is OperationCanceledException
                    ? "canceled"
                    : "faulted";

                _progress?.EndRead(number, result, null, null, null, error.GetType().Name);

                throw;
            }
        }

        private async Task<string?> ChooseCandidateAsync(
            ProjectPacketDto packet, IReadOnlyList<string> candidates, DiffWatchLog trace, CancellationToken token)
        {
            _activePatchEvidence = null;
            var selectionClock = Stopwatch.StartNew();
            var sourceHash = await Task.Run(() => Convert.ToHexString(SHA256.HashData(_files.CaptureSource().CopyHtml())), token);
            var sourceCaptureMilliseconds = selectionClock.ElapsedMilliseconds;

            var readId = _readContext?.ReadId
                ?? Guid.NewGuid().ToString("N");

            var faults = new List<CandidateFaultDto>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var reportFaults = false;
            var acquisitionCandidate = 0;

            foreach (var candidate in candidates.Distinct(StringComparer.Ordinal))
            {
                token.ThrowIfCancellationRequested();
                acquisitionCandidate++;
                var route = _candidateRoutes.GetValueOrDefault(candidate, "unknown");
                var marked = await Task.Run(() => PatchResponse.Marked(candidate, packet.DiffId), token);

                var patches = marked.Count > 0
                    ? marked
                    : new[] { candidate };

                var bodyInCandidate = 0;
                foreach (var value in patches)
                {
                    _activePatchEvidence = null;
                    bodyInCandidate++;
                    var patch = PatchResponse.Normalize(value);
                    var hash = Hash(patch);
                    var rejectedKey = hash + ":" + sourceHash;
                    var evidence = new RejectedPatchEvidenceDto(hash, sourceHash, route, acquisitionCandidate, bodyInCandidate, candidate, patch, readId);
                    if (seen.Add(hash) == false)
                        continue;
                    if (AlreadyOffered?.Invoke(hash) == true || _attempted.Contains(hash) || await Task.Run(() => _files.WasPatchApplied(hash), token))
                    {
                        await trace.RecordAsync("candidate-already-applied-or-attempted", JsonSerializer.Serialize(new { sha256 = hash, sourceSha256 = sourceHash }));

                        continue;
                    }

                    if (_rejected.TryGetValue(rejectedKey, out var previous))
                    {
                        if (await IgnoreInstructionExampleAsync(patch, hash, rejectedKey, readId, route, acquisitionCandidate, bodyInCandidate, trace))
                            continue;

                        if (await SuppressHistoricalFaultAsync(hash, sourceHash, rejectedKey, readId, route, packet, trace))
                            continue;

                        await trace.RecordAsync("candidate-repeat", JsonSerializer.Serialize(new
                        {
                            readId, sha256 = hash, sourceSha256 = sourceHash, route, clipboardChange = _copiedThisRead,
                            observation = "this-response-version-observed-again", validationReused = true
                        }));

                        reportFaults = true;

                        faults.Add(new CandidateFaultDto(hash, route, previous, true, acquisitionCandidate, bodyInCandidate, evidence));

                        continue;
                    }

                    SetState(DiffImportPhaseEnum.Processing, "Validating patch");
                    _progress?.SetState("Processing", "validating-candidates");
                    _activePatchEvidence = evidence;
                    var validationClock = Stopwatch.StartNew();
                    var assessment = await _validator.ValidateDiffAsync("diff-" + hash, patch, token);

                    await trace.RecordAsync(assessment.Valid
                        ? "candidate-valid"
                        : "candidate-rejected", JsonSerializer.Serialize(new
                    {
                        readId, acquisitionCandidate, bodyInCandidate, sha256 = hash, sourceSha256 = sourceHash, characters = patch.Length,
                        route, sourceCaptureMilliseconds, selectionMilliseconds = selectionClock.ElapsedMilliseconds,
                        validationMilliseconds = validationClock.ElapsedMilliseconds,
                        instructionExample = _instructionExamples.Contains(Hash(InstructionExamples.ComparisonText(patch))), assessment.Reason, assessment.Details
                    }));

                    if (assessment.Valid)
                    {
                        if (AlreadyOffered?.Invoke(hash) == true)
                            continue;
                        _activePatchEvidence = evidence;
                        Preview = assessment.Preview;

                        return patch;
                    }

                    _rejected.Add(rejectedKey, assessment);
                    if (await IgnoreInstructionExampleAsync(patch, hash, rejectedKey, readId, route, acquisitionCandidate, bodyInCandidate, trace))
                        continue;

                    if (await SuppressHistoricalFaultAsync(hash, sourceHash, rejectedKey, readId, route, packet, trace))
                        continue;

                    faults.Add(new CandidateFaultDto(hash, route, assessment, false, acquisitionCandidate, bodyInCandidate, evidence));
                    reportFaults = true;
                }
            }

            if (reportFaults && faults.Count > 0)
                await ReportCandidateFaultsAsync(packet, faults, sourceHash, readId, trace);

            return null;
        }

        private async Task ReportCandidateFaultsAsync(ProjectPacketDto packet,
            IReadOnlyList<CandidateFaultDto> faults, string sourceHash, string readId, DiffWatchLog trace)
        {
            var descriptions = faults.Select((fault, index) =>
            {
                var heading = faults.Count > 1
                    ? "Issue " + (index + 1) + ":\n"
                    : "";

                var repeated = fault.Repeated
                    ? "Identical patch received again. These edits were already rejected against the same game source.\n"
                    : "";

                return heading + repeated + "Response candidate " + fault.AcquisitionCandidate + ", body " + fault.BodyInCandidate
                    + " (" + fault.Hash[..12] + ", " + fault.Route + "):\nPatch rejected: " + fault.Assessment.Reason + "\n" + fault.Assessment.Details;
            });

            var prefix = faults.Count > 1
                ? "Patch rejected: " + CountText.Format(faults.Count, "issue", "issues") + " across "
                    + CountText.Format(faults.Select(fault => fault.Hash).Distinct(StringComparer.Ordinal).Count(), "distinct patch body", "distinct patch bodies") + ".\n\n"
                : "";

            var message = prefix + string.Join("\n\n", descriptions)
                + "\nNothing was applied. " + ActivityFeedback.CorrectionRequest;

            var issues = faults.Select((fault, index) => new
            {
                issue = index + 1, acquisitionCandidate = fault.AcquisitionCandidate,
                bodyInCandidate = fault.BodyInCandidate, sha256 = fault.Hash, route = fault.Route,
                repeated = fault.Repeated, fault.Assessment.Reason, fault.Assessment.Details
            }).ToArray();

            var observation = ReadBrowserObservation();

            await ReportRejectionAsync(packet, message, trace, JsonSerializer.Serialize(new
            {
                decision = faults.All(fault => fault.Repeated)
                    ? "identical-rejected-edits"
                    : "validation-rejected",
                readId, readCapturedAtUtc = _readContext?.CapturedAtUtc,
                contextScopedToRead = _readContext != null, sourceSha256 = sourceHash, issueCount = faults.Count,
                instructionExamplesCompared = _instructionExamples.Count,
                acquiredOrigins = _candidateRoutes.Values.GroupBy(value => value).ToDictionary(group => group.Key, group => group.Count()),
                browserRepeatSignalScope = _readContext?.CandidateObservationAvailable == true
                    ? "candidate-specific"
                    : "legacy read-wide fallback",
                browserRepeatSignal = HasNewPageResponse(), clipboardCopyThisRead = _copiedThisRead,
                lastBrowserObservation = observation, issues
            }), faults.Select(fault => fault.Evidence).ToArray());
        }

        private async Task RememberInstructionExamplesAsync(ProjectPacketDto packet, DiffWatchLog trace, CancellationToken token)
        {
            var examples = await Task.Run(() =>
            {
                string? supplied = null;
                if (string.IsNullOrWhiteSpace(packet.InstructionFile) == false)
                {
                    try
                    {
                        if (new FileInfo(packet.InstructionFile).Length <= DiffClipboardParser.MaxTextCharacters)
                            supplied = File.ReadAllText(packet.InstructionFile);
                    }
                    catch (Exception error) when (error is IOException or UnauthorizedAccessException)
                    {
                        // Embedded maintained templates still provide the standard examples.
                    }
                }

                return InstructionExamples.Read(packet.DiffId, supplied).Select(value => Hash(InstructionExamples.ComparisonText(value))).ToArray();
            }, token);

            foreach (var hash in examples)
                _instructionExamples.Add(hash);

            await trace.RecordAsync("instruction-example-snapshot", JsonSerializer.Serialize(new
            {
                binding = packet.DiffId, examples = _instructionExamples.Count,
                comparison = "known example edit body; rendered empty lines and summary excluded; invalid candidates only"
            }));
        }

        private async Task<bool> IgnoreInstructionExampleAsync(string patch, string hash, string rejectedKey,
            string readId, string route, int acquisitionCandidate, int bodyInCandidate, DiffWatchLog trace)
        {
            if (_instructionExamples.Contains(Hash(InstructionExamples.ComparisonText(patch))) == false)
                return false;
            if (_ignoredInstructionExamples.Add(rejectedKey + "|" + route))
            {
                var metadata = JsonSerializer.Serialize(new
                {
                    readId, route, acquisitionCandidate, bodyInCandidate,
                    sha256 = hash, decision = "ignored-invalid-instruction-example",
                    binding = _diffId, comparison = "known example nonempty lines exactly; rendered empty lines ignored; invalid candidates only",
                    watchId = trace.WatchId, sourceKey = rejectedKey
                });

                await Task.Run(() => _log.TryWrite("diff-example-ignored", metadata,
                    _diffId, _provider, _files.ActiveProjectName));
            }

            return true;
        }

        private async Task<bool> SuppressHistoricalFaultAsync(string hash, string sourceHash,
            string rejectedKey, string readId, string route, ProjectPacketDto packet, DiffWatchLog trace)
        {
            // Content history survives request restarts; source changes still reach canonical validation first.
            var suppression = _faultNotices.SuppressionReason(packet.DiffId + ":" + hash,
                _copiedThisRead && DevelopmentSwitches.SuppressIdenticalRejectedPatchFaults == false);

            if (suppression == null)
                return false;
            if (DevelopmentSwitches.SuppressIdenticalRejectedPatchFaults)
                suppression = "identical-patch-faults-disabled";
            if (_recordedSuppressions.Add(rejectedKey + "|" + route + "|" + suppression))
                await Task.Run(() => _log.TryWrite("diff-repeat-suppressed", JsonSerializer.Serialize(new
                {
                    watchId = trace.WatchId, readId, sha256 = hash, sourceSha256 = sourceHash, route,
                    reason = suppression, clipboardCopyThisRead = _copiedThisRead,
                    validationIdentity = "exact edits plus current source", notificationIdentity = "open game plus binding plus exact edits"
                }), packet.DiffId, _provider, packet.ProjectName));

            return true;
        }

        private IReadOnlyDictionary<string, long>? ReadBrowserObservation()
        {
            var read = _readContext?.Diagnostics
                ?? (_source as IDiffReadDiagnostics)?.LastDiffRead;

            if (read == null || _copiedThisRead)
                return null;

            using var document = JsonDocument.Parse(read.Metadata);
            var observation = new Dictionary<string, long>(StringComparer.Ordinal);
            foreach (var name in new[]
            {
                "artifactNewResponses", "artifactChangedResponses", "downloadNewLinks",
                "candidates", "downloadCandidates", "downloadAttempts", "downloadIgnored"
            })
            {
                if (document.RootElement.TryGetProperty(name, out var value)
                    && value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out var count))
                    observation.Add(name, count);
            }

            return observation;
        }

        private bool HasNewPageResponse()
        {
            var read = _readContext?.Diagnostics
                ?? (_source as IDiffReadDiagnostics)?.LastDiffRead;

            if (read == null || _copiedThisRead)
                return false;

            using var metadata = JsonDocument.Parse(read.Metadata);
            var root = metadata.RootElement;

            return Positive("artifactNewResponses") || Positive("artifactChangedResponses") || Positive("downloadNewLinks");

            bool Positive(string name)
                => root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out var count) && count > 0;
        }

        private async Task ReportRejectionAsync(ProjectPacketDto packet, string message, DiffWatchLog trace, string? decision = null,
            IReadOnlyList<RejectedPatchEvidenceDto>? patches = null)
        {
            if (Pending != null)
                _applyRejected = true;

            _applyRequested = false;

            var captured = patches
                ?? Array.Empty<RejectedPatchEvidenceDto>();

            var logFile = await Task.Run(() => _log.TryWriteRejection(message, decision, trace.WatchId,
                captured, packet.DiffId, _provider, packet.ProjectName, packet.ActivityId, packet.OutgoingFormat));

            var suffix = logFile == null
                ? " (diagnostic log unavailable)"
                : " · logs/" + Path.GetFileName(logFile);

            if (_cancellation.IsCancellationRequested == false)
                foreach (var patch in captured)
                    _faultNotices.RecordPublished(packet.DiffId + ":" + patch.EditSha256);

            SetState(DiffImportPhaseEnum.Rejected, message + suffix);
        }

        // History labels do not identify edits; validation still receives the complete normalized response.
        internal static string Hash(string text)
            => Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(PatchResponse.WithoutSummary(text).TrimEnd('\n')))).ToLowerInvariant();

        public void Cancel()
        {
            lock (_commitGate)
            {
                if (IsBusy == false || _committing || _cancelRequested)
                    return;

                _cancelRequested = true;
                _cancelCallbacks = _cancellation.CancelAsync();
            }

            SetState(DiffImportPhaseEnum.Canceled, "Canceled");
        }

        public void Dispose()
        {
            if (_disposed)
                return;

            Cancel();
            _disposed = true;
            ChangedEvt = null;

            if (_started == false)
                _cancellation.Dispose();
        }

        private void SetState(DiffImportPhaseEnum phase, string message)
        {
            if (_phase == phase && _message == message)
                return;

            _phase = phase;
            _message = message;
            _progress?.SetState(phase.ToString(), phase.ToString());
            IsBusy = phase is DiffImportPhaseEnum.Waiting or DiffImportPhaseEnum.Processing or DiffImportPhaseEnum.Ready or DiffImportPhaseEnum.Blocked or DiffImportPhaseEnum.Applying or DiffImportPhaseEnum.Rejected;
            ChangedEvt?.Invoke(phase, message);
        }
    }
}
