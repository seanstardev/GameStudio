using System;
using System.Threading;

namespace GameStudio.Engine
{
    /// <summary>Measures one stage within an operation and reports its completion to the owning scope.</summary>
    public sealed class OperationStage : IDisposable
    {
        private readonly OperationScope _scope;
        private readonly string _name;
        private readonly int _step;
        private readonly long _started;
        private readonly Timer _timer;
        private readonly object _gate = new();
        private bool _finished;

        internal OperationStage(OperationScope scope, string name, int step, TimeSpan waitingAfter)
        {
            _scope = scope
                ?? throw new ArgumentNullException(nameof(scope));

            _name = name
                ?? throw new ArgumentNullException(nameof(name));

            if (waitingAfter <= TimeSpan.Zero || waitingAfter.TotalMilliseconds > int.MaxValue)
                throw new ArgumentOutOfRangeException(nameof(waitingAfter));

            _step = step;
            _started = scope.Elapsed;
            scope.Emit(name, "started", _started, step);
            _timer = new Timer(Waiting, null, waitingAfter, Timeout.InfiniteTimeSpan);
        }

        public void Complete()
            => Finish("completed");

        public void Dispose()
            => Finish("failed");

        private void Finish(string result)
        {
            lock (_gate)
            {
                if (_finished)
                    return;

                _finished = true;
                _timer.Dispose();
                _scope.Emit(_name, result, _started, _step);
            }
        }

        private void Waiting(object? state)
        {
            lock (_gate)
            {
                if (_finished == false)
                    _scope.Emit(_name, "still-waiting", _started, _step);
            }
        }
    }
}
