using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace GameStudio.Engine
{
    /// <summary>Collects stage observations for an operation and delivers them to diagnostic consumers.</summary>
    public sealed class OperationDiagnostics
    {
        private readonly object _gate = new();
        private readonly Queue<OperationObservationDto> _pending = new();
        private OperationScope? _active;
        private long _dropped;

        public long DroppedObservations
        {
            get
            {
                lock (_gate)
                    return _dropped;
            }
        }

        public OperationScope Begin(string kind, string reference = "")
        {
            if (kind == null)
                throw new ArgumentNullException(nameof(kind));
            if (reference == null)
                throw new ArgumentNullException(nameof(reference));
            if (Safe(kind) == false)
                throw new ArgumentException(
                    "A bounded diagnostic operation name is required.", nameof(kind));

            lock (_gate)
            {
                if (_active != null)
                    throw new InvalidOperationException(
                        "An operation diagnostic scope is already active.");

                _active = new OperationScope(this, kind, Safe(reference)
                    ? reference
                    : "");

                _active.Emit("operation", "started", 0, 0);

                return _active;
            }
        }

        public IReadOnlyList<OperationObservationDto> Drain()
        {
            lock (_gate)
            {
                var result = _pending.ToArray();
                _pending.Clear();

                return Array.AsReadOnly(result);
            }
        }

        internal void Emit(OperationScope scope, string stage, string eventName, long started, int step)
        {
            lock (_gate)
            {
                if (ReferenceEquals(_active, scope) == false)
                    return;
                if (scope.Events++ >= 512 && stage != "operation")
                {
                    scope.Suppressed++;

                    return;
                }

                if (_pending.Count >= 1024)
                {
                    _pending.Dequeue();
                    _dropped++;
                }

                var elapsed = scope.Elapsed;

                _pending.Enqueue(new OperationObservationDto(scope.Id, scope.Kind, scope.Reference, stage, eventName,
                    DateTimeOffset.UtcNow, elapsed, Math.Max(0, elapsed - started), step, scope.Suppressed));
            }
        }

        internal void Finish(OperationScope scope, string outcome)
        {
            lock (_gate)
            {
                if (ReferenceEquals(_active, scope) == false)
                    return;

                Emit(scope, "operation", outcome, 0, 0);
                _active = null;
            }
        }

        internal static bool Safe(string value)
            => Regex.IsMatch(value, "\\A[A-Za-z0-9_.-]{1,100}\\z", RegexOptions.CultureInvariant);
    }
}
