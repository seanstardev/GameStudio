using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using GameStudio.Engine;

namespace GameStudio.App
{
    // Profiling only: forwards all actual IO and mutation/lifetime checks unchanged.
    internal sealed class SaveStorageProbe : IProjectStorage, IProjectStreamStorage
    {
        private readonly IProjectStorage _storage;
        private readonly Dictionary<string, long> _totals = new(StringComparer.Ordinal);
        private readonly Stopwatch _phaseClock = Stopwatch.StartNew();

        internal SaveStorageProbe(IProjectStorage storage)
        {
            _storage = storage
                ?? throw new ArgumentNullException(nameof(storage));
        }

        internal void Reset()
        {
            _totals.Clear();
            _phaseClock.Restart();
        }

        internal IReadOnlyDictionary<string, long> Snapshot()
            => new ReadOnlyDictionary<string, long>(new Dictionary<string, long>(_totals));

        private void Add(string key, long value)
            => _totals[key] = _totals.GetValueOrDefault(key) + value;

        public async Task<Stream?> OpenReadAsync(string path, CancellationToken cancellation = default)
        {
            if (_storage is not IProjectStreamStorage streaming)
                throw new InvalidOperationException("The profiling adapter requires streaming storage.");

            var clock = Stopwatch.StartNew();
            var input = await streaming.OpenReadAsync(path, cancellation);
            Add("streamOpenCalls", 1);
            Add("streamOpenMilliseconds", clock.ElapsedMilliseconds);

            return input;
        }

        public async Task<byte[]?> ReadAsync(string path, CancellationToken cancellation = default)
        {
            if (path == "game.html" && _totals.ContainsKey("firstGameReadStartedMilliseconds") == false)
                _totals["firstGameReadStartedMilliseconds"] = _phaseClock.ElapsedMilliseconds;
            var clock = Stopwatch.StartNew();
            var bytes = await _storage.ReadAsync(path, cancellation);

            var prefix = path.StartsWith("diffs/", StringComparison.Ordinal)
                ? "journalRead"
                : "otherRead";

            Add(prefix + "Calls", 1);
            Add(prefix + "Bytes", bytes?.Length
                ?? 0);
            Add(prefix + "Milliseconds", clock.ElapsedMilliseconds);

            return bytes;
        }

        public Task<ProjectResourceInfoDto?> InspectAsync(string path, CancellationToken cancellation = default)
            => _storage.InspectAsync(path, cancellation);

        public Task<IReadOnlyList<string>> ListAsync(string directory, CancellationToken cancellation = default)
            => _storage.ListAsync(directory, cancellation);

        public async Task<IProjectMutation> AcquireMutationAsync(CancellationToken cancellation = default)
        {
            var clock = Stopwatch.StartNew();
            var mutation = await _storage.AcquireMutationAsync(cancellation);
            Add("admissionMilliseconds", clock.ElapsedMilliseconds);

            return new Mutation(mutation, this);
        }

        private sealed class Mutation : IProjectMutation
        {
            private readonly IProjectMutation _mutation;
            private readonly SaveStorageProbe _probe;

            internal Mutation(IProjectMutation mutation, SaveStorageProbe probe)
            {
                _mutation = mutation
                    ?? throw new ArgumentNullException(nameof(mutation));

                _probe = probe
                    ?? throw new ArgumentNullException(nameof(probe));
            }

            public Task Completion
                => _mutation.Completion;

            public async Task ReplaceAsync(string path, byte[] content, string? expectedSha256, CancellationToken cancellation = default)
            {
                var clock = Stopwatch.StartNew();
                await _mutation.ReplaceAsync(path, content, expectedSha256, cancellation);
                _probe.Add("replaceMilliseconds", clock.ElapsedMilliseconds);
                _probe.Add("replaceBytes", content.Length);
            }

            public Task DeleteAsync(string path, string expectedSha256, CancellationToken cancellation = default)
                => _mutation.DeleteAsync(path, expectedSha256, cancellation);

            public void Dispose()
                => _mutation.Dispose();
        }
    }
}
