using System;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace GameStudio.App
{
    /// <summary>Tracks listener state and read timings until monitoring stops.</summary>
    internal sealed class DiffWatchProgress
    {
        private readonly AppLog _log;
        private readonly string _watchId;
        private readonly string _activityId;
        private readonly string _binding;
        private readonly string _project;
        private readonly string _provider;
        private readonly TimeProvider _clock;
        private readonly TimeSpan _interval;
        private readonly object _gate = new();
        private readonly CancellationTokenSource _stop = new();
        private readonly Task _worker;
        private Task? _completion;
        private string _phase = "Waiting";
        private string _stage = "starting";
        private long _started;
        private long _completed;
        private long? _pending;
        private DateTimeOffset? _pendingSince;
        private long _pendingTimestamp;
        private DateTimeOffset? _completedAt;
        private string? _result;
        private int? _candidates;
        private string? _errorType;
        private string? _sourceReadId;
        private string? _scanMetadata;
        private bool _finished;
        private DateTimeOffset _unavailableUntil;
        private DateTimeOffset? _outageSince;

        public DiffWatchProgress(AppLog log, string watchId, string activityId, string binding,
            string project, string provider, TimeProvider? clock = null, TimeSpan? interval = null)
        {
            ArgumentNullException.ThrowIfNull(log);
            ArgumentException.ThrowIfNullOrWhiteSpace(activityId);
            ArgumentException.ThrowIfNullOrWhiteSpace(binding);
            ArgumentNullException.ThrowIfNull(project);
            ArgumentNullException.ThrowIfNull(provider);
            if (Guid.TryParseExact(watchId, "N", out _) == false)
                throw new ArgumentException(
                    "A watch identity is required.", nameof(watchId));

            _log = log;
            _watchId = watchId;
            _activityId = activityId;
            _binding = binding;
            _project = project;
            _provider = provider;

            _clock = clock
                ?? TimeProvider.System;

            _interval = interval
                ?? TimeSpan.FromSeconds(30);

            if (_interval <= TimeSpan.Zero)
                throw new ArgumentOutOfRangeException(nameof(interval));

            _worker = Task.Run(RunAsync);
        }

        public void SetState(string phase, string stage)
        {
            lock (_gate)
            {
                _phase = phase;
                _stage = stage;
            }
        }

        public long BeginRead()
        {
            lock (_gate)
            {
                _pending = ++_started;
                _pendingSince = _clock.GetUtcNow();
                _pendingTimestamp = _clock.GetTimestamp();

                return _started;
            }
        }

        public void EndRead(long number, string result, int? candidates, string? sourceReadId,
            string? metadata, string? errorType = null)
        {
            lock (_gate)
            {
                if (_finished || _pending != number)
                    return;

                _completed++;
                _pending = null;
                _pendingSince = null;
                _completedAt = _clock.GetUtcNow();
                _result = result;
                _candidates = candidates;
                _sourceReadId = sourceReadId;
                _scanMetadata = metadata;
                _errorType = errorType;
            }
        }

        public Task StopAsync()
        {
            lock (_gate)
            {
                _finished = true;

                return _completion ??= Task.Run(StopCoreAsync);
            }
        }

        private async Task RunAsync()
        {
            try
            {
                while (true)
                {
                    WriteSnapshot();

                    await Task.Delay(_interval, _clock, _stop.Token);
                }
            }
            catch (OperationCanceledException) when (_stop.IsCancellationRequested)
            {
                WriteSnapshot(true);
            }
        }

        private async Task StopCoreAsync()
        {
            try
            {
                await _stop.CancelAsync();

                await _worker;
            }
            catch (Exception error)
            {
                _log.TryWrite("diff-watch-progress-failure", error.GetType().Name, _binding, _provider, _project);
            }
            finally
            {
                _stop.Dispose();
            }
        }

        private void WriteSnapshot(bool final = false)
        {
            var now = _clock.GetUtcNow();
            if (final == false && now < _unavailableUntil)
                return;

            object snapshot;
            string? metadata;

            lock (_gate)
            {
                metadata = _scanMetadata;

                snapshot = new
                {
                    watch = _watchId, activity = _activityId, binding = _binding, project = _project, provider = _provider,
                    capturedAtUtc = now, phase = _phase, stage = _stage, finished = _finished,
                    readsStarted = _started, readsCompleted = _completed, pendingRead = _pending,
                    pendingSinceUtc = _pendingSince,
                    pendingMilliseconds = _pending.HasValue
                        ? (double?)_clock.GetElapsedTime(_pendingTimestamp).TotalMilliseconds
                        : null,
                    lastCompletedAtUtc = _completedAt, lastResult = _result, lastCandidateCount = _candidates,
                    lastSourceReadId = _sourceReadId, lastErrorType = _errorType, loggingOutageSinceUtc = _outageSince
                };
            }

            JsonElement? scan = null;

            if (metadata != null)
            {
                try
                {
                    using var document = JsonDocument.Parse(metadata);
                    scan = document.RootElement.Clone();
                }
                catch (JsonException)
                {
                    // A diagnostics-only fixture/source cannot break activity processing.
                }
            }

            var text = JsonSerializer.Serialize(new { category = "diff-watch-progress", progress = snapshot, lastCompletedScan = scan });
            var file = _log.TryWriteProgress(_watchId, text);
            if (file == null)
            {
                _outageSince ??= now;
                _unavailableUntil = now.AddMinutes(1);
            }
            else
                _outageSince = null;
        }
    }
}
