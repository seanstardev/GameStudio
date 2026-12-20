using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Threading.Tasks;

namespace GameStudio.App
{
    /// <summary>Records observations and failures from automatic response discovery.</summary>
    internal sealed class DiffWatchLog
    {
        public string WatchId { get; } = Guid.NewGuid().ToString("N");
        private readonly AppLog _log;
        private readonly HashSet<string> _reportedErrors = new(StringComparer.Ordinal);
        private readonly HashSet<string> _reportedIgnored = new(StringComparer.Ordinal);
        private bool _ignoredLimitNoted;
        private readonly string _id;
        private readonly string _provider;
        private readonly string _project;
        private readonly TimeProvider _clock;
        private string? _lastSignature;
        private DateTimeOffset _unavailableUntil;
        private DateTimeOffset? _outageSince;
        private int _scanEntries;
        private int _detailEntries;
        private bool _limitNoted;
        private int _terminalEntries;

        public DiffWatchLog(AppLog log, string id, string provider, string project, TimeProvider? clock = null)
        {
            ArgumentNullException.ThrowIfNull(log);
            ArgumentException.ThrowIfNullOrWhiteSpace(id);
            ArgumentException.ThrowIfNullOrWhiteSpace(provider);
            ArgumentNullException.ThrowIfNull(project);
            _log = log;
            _id = id;
            _provider = provider;
            _project = project;

            _clock = clock
                ?? TimeProvider.System;
        }

        // Actual failures bypass scan/detail sampling and have no per-entry text truncation.
        public async Task RecordFailureAsync(FailureReportDto failure, string? readId = null, string? activityId = null)
        {
            ArgumentNullException.ThrowIfNull(failure);
            if (_reportedErrors.Contains(failure.Id))
                return;

            var file = await Task.Run(() => _log.TryWriteFailure(failure, WatchId, readId, activityId, _id, _provider, _project));
            if (file != null)
                _reportedErrors.Add(failure.Id);
        }

        public async Task RecordAsync(string stage, string metadata, string? signature = null, bool terminal = false)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(stage);
            ArgumentException.ThrowIfNullOrWhiteSpace(metadata);

            var key = stage + "|" + (signature
                ?? metadata);

            if (key == _lastSignature || _clock.GetUtcNow() < _unavailableUntil)
                return;
            if (terminal)
            {
                if (_terminalEntries++ >= 2)
                    return;
            }
            else
            {
                var overBudget = stage == "scan"
                    ? _scanEntries++ >= 32
                    : _detailEntries++ >= 32;

                if (overBudget)
                {
                    if (_limitNoted)
                        return;
                    _limitNoted = true;
                    stage = "trace-limit";
                    metadata = "This diagnostic budget is exhausted. Scan and candidate-detail budgets are separate; final outcome is still recorded.";
                }
            }

            var recovery = _outageSince is { } since
                ? "Logging outage: " + since.ToString("O") + " to " + _clock.GetUtcNow().ToString("O") + "\n"
                : "";

            var text = "Watch: " + WatchId + "\n" + recovery + stage + "\n" + metadata[..Math.Min(metadata.Length, 3000)];
            var file = await Task.Run(() => _log.TryWrite("diff-watch", text, _id, _provider, _project));
            if (file == null)
            {
                _outageSince ??= _clock.GetUtcNow();
                _unavailableUntil = _clock.GetUtcNow().AddMinutes(1);
            }
            else
            {
                _outageSince = null;
                _lastSignature = key;
            }
        }

        public async Task RecordIgnoredDownloadAsync(IgnoredDiffDownloadDto report, string? readId, string activityId)
        {
            ArgumentNullException.ThrowIfNull(report);
            ArgumentException.ThrowIfNullOrWhiteSpace(activityId);
            if (_reportedIgnored.Contains(report.Id) || _ignoredLimitNoted)
                return;

            var limit = _reportedIgnored.Count >= 32;

            var file = await Task.Run(() => _log.TryWriteIgnoredDownload(JsonSerializer.Serialize(new
            {
                format = "gamestudio.ignored-download/v1", capturedAtUtc = _clock.GetUtcNow(),
                watchId = WatchId, readId, activityId,
                capture = limit
                    ? "omitted: 32 distinct ignored downloads already recorded for this watch"
                    : "bounded diagnostic preview; not a patch validation failure",
                evidence = limit
                    ? null
                    : report
            }), _id, _provider, _project));

            if (file == null)
                return;
            if (limit)
                _ignoredLimitNoted = true;
            else
                _reportedIgnored.Add(report.Id);
        }
    }
}
