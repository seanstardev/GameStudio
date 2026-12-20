using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace GameStudio.App
{
    /// <summary>Tracks clipboard changes against the current set of pending requests.</summary>
    internal sealed class DiffClipboardMonitor : IDisposable
    {
        private readonly IClipboardTextSource _source;
        private readonly object _gate = new();
        private readonly AutoResetEvent _wake;
        private readonly TaskCompletionSource _completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private DiffClipboardRequestDto[] _requests = Array.Empty<DiffClipboardRequestDto>();
        private Dictionary<DiffClipboardRequestDto, uint> _sequences = new();
        private Thread? _worker;
        private int _generation;
        private bool _closed;

        public event Action<IReadOnlyList<DiffClipboardMatchDto>>? CandidatesReadyEvt;
        public event Action<string>? FailedEvt;
        public event Action<Exception>? DiagnosticErrorEvt;
        public Task Completion
            => _completion.Task;

        public DiffClipboardMonitor(IClipboardTextSource source)
        {
            ArgumentNullException.ThrowIfNull(source);
            _source = source;
            _wake = new AutoResetEvent(false);
        }

        public void SetRequests(IReadOnlyList<DiffClipboardRequestDto> requests)
        {
            ArgumentNullException.ThrowIfNull(requests);
            var owned = requests.ToArray();
            if (owned.Any(item => item == null))
                throw new ArgumentException(
                    "Clipboard requests cannot contain null.", nameof(requests));

            lock (_gate)
            {
                if (_closed || _requests.SequenceEqual(owned))
                    return;

                // Sequence reads do not open or render clipboard contents. Baseline only
                // new activities; refreshing another listener must not replay old copies.
                var sequence = _source.Sequence;

                _sequences = owned.Distinct().ToDictionary(request => request,
                    request => _sequences.TryGetValue(request, out var previous)
                        ? previous
                        : sequence);

                _requests = owned;
                _generation++;
                if (owned.Length > 0 && _worker == null)
                {
                    _worker = new Thread(Run) { IsBackground = true, Name = "SCG clipboard diff reader" };
                    _worker.Start();
                }

                _wake.Set();
            }
        }

        public bool IsCurrent(int generation)
        {
            lock (_gate)
                return _closed == false && _generation == generation;
        }

        private void Run()
        {
            var lastGeneration = -1;
            uint lastSequence = 0;

            try
            {
                while (true)
                {
                    DiffClipboardRequestDto[] requests;
                    int generation;

                    lock (_gate)
                    {
                        if (_closed)
                            return;

                        requests = _requests;
                        generation = _generation;
                    }

                    if (requests.Length == 0)
                    {
                        _wake.WaitOne();
                        continue;
                    }

                    var sequence = _source.Sequence;
                    if (sequence == 0 || (sequence == lastSequence && generation == lastGeneration))
                    {
                        _wake.WaitOne(500);
                        continue;
                    }

                    lock (_gate)
                    {
                        if (_closed || _generation != generation)
                            continue;

                        requests = requests.Where(request => _sequences[request] != sequence).ToArray();
                    }

                    if (requests.Length == 0)
                    {
                        _wake.WaitOne(500);
                        continue;
                    }

                    var read = _source.Read();
                    if (read.Status == ClipboardTextReadStatusEnum.Busy)
                    {
                        _wake.WaitOne(500);
                        continue;
                    }

                    lastGeneration = generation;
                    lastSequence = read.Sequence;

                    lock (_gate)
                    {
                        if (_closed || _generation != generation)
                            continue;

                        requests = requests.Where(request => _sequences[request] != read.Sequence).ToArray();
                        foreach (var request in requests)
                            _sequences[request] = read.Sequence;
                    }

                    if (read.Status == ClipboardTextReadStatusEnum.Read && read.Text != null)
                    {
                        var matches = DiffClipboardParser.Read(read.Text, requests, generation);
                        if (matches.Count > 0 && IsCurrent(generation))
                            CandidatesReadyEvt?.Invoke(matches);
                    }

                    _wake.WaitOne(500);
                }
            }
            catch (Exception error)
            {
                DiagnosticErrorEvt?.Invoke(error);
                // Infrastructure faults remain visible to the owner without clipboard contents.
                FailedEvt?.Invoke(error.GetType().Name);
            }
            finally
            {
                lock (_gate)
                {
                    _closed = true;
                    _requests = Array.Empty<DiffClipboardRequestDto>();
                    _sequences.Clear();
                    CandidatesReadyEvt = null;
                    FailedEvt = null;
                    DiagnosticErrorEvt = null;
                    _wake.Dispose();
                }

                _completion.TrySetResult();
            }
        }

        public void Dispose()
        {
            lock (_gate)
            {
                if (_closed)
                    return;

                _closed = true;
                _requests = Array.Empty<DiffClipboardRequestDto>();
                _sequences.Clear();
                CandidatesReadyEvt = null;
                FailedEvt = null;
                DiagnosticErrorEvt = null;
                if (_worker == null)
                {
                    _wake.Dispose();
                    _completion.TrySetResult();
                }
                else
                    _wake.Set();
            }

            // GetClipboardData can wait on another application's delayed renderer.
            // The background worker retains cleanup; closing never joins it on the UI.
        }
    }
}
