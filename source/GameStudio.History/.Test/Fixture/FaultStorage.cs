using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;

namespace GameStudio.History.Test
{
    internal sealed class FaultStorage : IHistoryStorage
    {
        private readonly IHistoryStorage _inner;
        internal Action<string>? BeforeRead { get; set; }
        internal Func<Stream>? GameRead { get; set; }
        internal int StopAfter { get; set; }
        internal int Writes { get; private set; }
        internal bool BeforeWrite { get; set; }

        internal FaultStorage(IHistoryStorage inner)
        {
            _inner = inner
                ?? throw new ArgumentNullException(nameof(inner));
        }

        public IHistoryLease Acquire(CancellationToken cancellation = default)
            => new FaultLease(_inner.Acquire(cancellation), this);

        internal void Write(Action action)
        {
            Writes++;

            if (BeforeWrite && Writes == StopAfter)
                throw new IOException(
                    "Injected before write.");

            action();

            if (BeforeWrite == false && Writes == StopAfter)
                throw new IOException(
                    "Injected after durable write.");
        }

        private sealed class FaultLease : IHistoryLease
        {
            private readonly IHistoryLease _inner;
            private readonly FaultStorage _owner;

            internal FaultLease(IHistoryLease inner, FaultStorage owner)
            {
                _inner = inner
                    ?? throw new ArgumentNullException(nameof(inner));

                _owner = owner
                    ?? throw new ArgumentNullException(nameof(owner));
            }

            public string GameId
                => _inner.GameId;

            public Stream? OpenRead(string path)
            {
                _owner.BeforeRead?.Invoke(path);

                return path == "game.html" && _owner.GameRead != null
                    ? _owner.GameRead()
                    : _inner.OpenRead(path);
            }

            public IReadOnlyList<string> ListChanges()
            {
                _owner.BeforeRead?.Invoke("list");

                return _inner.ListChanges();
            }

            public void Replace(string path, byte[] bytes, string? expectedSha256)
                => _owner.Write(() => _inner.Replace(path, bytes, expectedSha256));

            public void Delete(string path, string expectedSha256)
                => _owner.Write(() => _inner.Delete(path, expectedSha256));

            public void Dispose()
                => _inner.Dispose();
        }
    }
}
