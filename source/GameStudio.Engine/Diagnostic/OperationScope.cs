using System;
using System.Diagnostics;
using System.Threading;

namespace GameStudio.Engine
{
    /// <summary>Tracks the stages and completion of one measured Engine operation.</summary>
    public sealed class OperationScope : IDisposable
    {
        private readonly OperationDiagnostics _owner;
        private readonly Stopwatch _clock = Stopwatch.StartNew();
        private int _step;

        internal string Id { get; } = Guid.NewGuid().ToString("N");
        internal string Kind { get; }
        internal string Reference { get; }
        internal int Events { get; set; }
        internal int Suppressed { get; set; }
        internal long Elapsed
            => _clock.ElapsedMilliseconds;

        internal OperationScope(OperationDiagnostics owner, string kind, string reference)
        {
            _owner = owner
                ?? throw new ArgumentNullException(nameof(owner));

            Kind = kind
                ?? throw new ArgumentNullException(nameof(kind));

            Reference = reference
                ?? throw new ArgumentNullException(nameof(reference));
        }

        public OperationStage StartStage(string name, TimeSpan? waitingAfter = null)
        {
            if (name == null)
                throw new ArgumentNullException(nameof(name));
            if (OperationDiagnostics.Safe(name) == false)
                throw new ArgumentException(
                    "A bounded diagnostic stage name is required.", nameof(name));

            return new OperationStage(this, name, Interlocked.Increment(ref _step), waitingAfter
                ?? TimeSpan.FromSeconds(10));
        }

        public void Finish(string outcome)
        {
            if (outcome == null)
                throw new ArgumentNullException(nameof(outcome));
            if (OperationDiagnostics.Safe(outcome) == false)
                throw new ArgumentException(
                    "A bounded diagnostic outcome is required.", nameof(outcome));

            _owner.Finish(this, outcome);
        }

        public void Dispose()
            => Finish("abandoned");

        internal void Emit(string stage, string eventName, long started, int step)
            => _owner.Emit(this, stage, eventName, started, step);
    }
}
