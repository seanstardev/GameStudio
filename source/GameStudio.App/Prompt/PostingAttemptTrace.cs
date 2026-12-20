using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text.Json;
using Avalonia.Threading;

namespace GameStudio.App
{
    /// <summary>Records timing milestones for one attempt to post a request to an agent.</summary>
    internal sealed class PostingAttemptTrace : IDisposable
    {
        private sealed record StageDto(string Name, double ElapsedMilliseconds, double StageMilliseconds);
        private readonly AppLog _log;
        private readonly string _operation;
        private readonly string _id = Guid.NewGuid().ToString("N");
        private readonly Stopwatch _clock = Stopwatch.StartNew();
        private readonly List<StageDto> _stages = new();
        private readonly DispatcherTimer _heartbeat = new(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(32) };
        private double _lastTick;
        private double _lastStage;
        private double _maximumGap;
        private int _ticks;
        private bool _disposed;

        public PostingAttemptTrace(AppLog log, string operation)
        {
            _log = log
                ?? throw new ArgumentNullException(nameof(log));

            ArgumentException.ThrowIfNullOrWhiteSpace(operation);
            _operation = operation;
            _heartbeat.Tick += OnHeartbeat;
            _heartbeat.Start();
            Mark("started");
        }

        public void Mark(string stage)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(stage);
            if (_disposed || _stages.Count >= 32)
                return;

            var elapsed = _clock.Elapsed.TotalMilliseconds;
            _stages.Add(new StageDto(stage, elapsed, elapsed - _lastStage));
            _lastStage = elapsed;
        }

        private void OnHeartbeat(object? sender, EventArgs args)
        {
            var elapsed = _clock.Elapsed.TotalMilliseconds;
            _maximumGap = Math.Max(_maximumGap, elapsed - _lastTick);
            _lastTick = elapsed;
            _ticks++;
        }

        public void Dispose()
        {
            if (_disposed)
                return;

            Mark("completed");
            _disposed = true;
            _heartbeat.Stop();
            _heartbeat.Tick -= OnHeartbeat;
            var total = _clock.Elapsed.TotalMilliseconds;
            var maximumGap = Math.Max(_maximumGap, total - _lastTick);

            var metadata = JsonSerializer.Serialize(new
            {
                attemptId = _id, operation = _operation, capturedAtUtc = DateTimeOffset.UtcNow,
                totalMilliseconds = total, maximumUiHeartbeatGapMilliseconds = maximumGap,
                heartbeatIntervalMilliseconds = 32, heartbeatTicks = _ticks, stages = _stages
            });

            _ = _log.RecordAsync("posting-timing", metadata);
        }
    }
}
