using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;

namespace GameStudio.History.Test
{
    internal static class IndexReadChecks
    {
        internal static void Run(string root)
        {
            var path = Path.Combine(root, "single-index-capture");
            var initial = Fixtures.Text("initial game");
            var after = Fixtures.Text("changed game");
            var disk = HistoryFileStorage.Create(path, initial, "test-game");
            var counter = new CountingStorage(disk);
            var session = new HistorySession(counter);

            session.Initialize("test-game");
            session.Commit(Fixtures.Change("diff-index", null, initial, after), DateTimeOffset.UtcNow);
            counter.Reads.Clear();
            var overview = session.ReadOverview();

            TestAssert.True(overview.Position.CursorId == "diff-index" && overview.Entries.Single().Id == "diff-index",
                "Overview position and rows must share one verified capture.");
            TestAssert.True(counter.Reads.Count(name => name == "state/base.html") == 1
                && counter.Reads.Count(name => name == "state/applied/diff-index.xml") == 1,
                "An index check must read each baseline and metadata resource only once.");

            var record = Path.Combine(path, "state/applied/diff-index.xml");
            var original = File.ReadAllBytes(record);
            var modified = File.GetLastWriteTimeUtc(record);
            var text = File.ReadAllText(record);

            File.WriteAllText(record, text.Replace("test-game", "evil-game"));
            File.SetLastWriteTimeUtc(record, modified);

            TestAssert.True(new FileInfo(record).Length == original.Length, "Tamper fixture must preserve record length.");
            TestAssert.Reject(() => session.ReadOverview());
            TestAssert.Reject(() => session.Commit(Fixtures.Change("diff-next", "diff-index", after, initial), DateTimeOffset.UtcNow));
            TestAssert.Bytes(after, File.ReadAllBytes(Path.Combine(path, "game.html")));

            File.WriteAllBytes(record, original);
            TestAssert.True(session.ReadOverview().Position.CursorId == "diff-index", "Fresh reads must see repaired content.");

            var baseline = Path.Combine(path, "state/base.html");
            var baselineModified = File.GetLastWriteTimeUtc(baseline);

            File.WriteAllBytes(baseline, Fixtures.Text("Initial game"));
            File.SetLastWriteTimeUtc(baseline, baselineModified);

            TestAssert.Reject(() => session.ReadOverview());
            TestAssert.Bytes(after, File.ReadAllBytes(Path.Combine(path, "game.html")));

            foreach (var damage in new[] { "mutate", "truncate", "append" })
                FinalPayloadVerification(root, damage);
        }

        private static void FinalPayloadVerification(string root, string damage)
        {
            var path = Path.Combine(root, "final-payload-verification-" + damage);
            var before = Fixtures.Text("before payload verification");
            var after = Fixtures.Text("after payload verification");
            var storage = new CountingStorage(HistoryFileStorage.Create(path, before, "test-game"));
            var recordWrites = 0;

            storage.AfterReplace = name =>
            {
                if (name != "state/applied/diff-payload.xml" || ++recordWrites != 2)
                    return;

                var recordPath = Path.Combine(path, name.Replace('/', Path.DirectorySeparatorChar));
                var text = File.ReadAllText(recordPath);

                if (damage == "truncate")
                {
                    File.WriteAllText(recordPath, text.Substring(0, text.Length - 1));

                    return;
                }
                if (damage == "append")
                {
                    File.WriteAllText(recordPath, text + " ");

                    return;
                }

                var payloadStart = text.IndexOf('>', text.IndexOf("<OriginalPatch", StringComparison.Ordinal)) + 1;
                var chars = text.ToCharArray();
                var changedOffset = payloadStart + 170000;

                chars[changedOffset] = chars[changedOffset] == 'A'
                    ? 'B'
                    : 'A';

                File.WriteAllText(recordPath, new string(chars));
            };

            var session = new HistorySession(storage);
            var original = Fixtures.Change("diff-payload", null, before, after);

            var large = new HistoryChangeDto(original.Metadata, Fixtures.Text(new string('x', 200000)), original.Undo, original.Redo);

            session.Initialize("test-game");
            TestAssert.Reject(() => session.Commit(large, DateTimeOffset.UtcNow));
            TestAssert.True(recordWrites == 2 && File.Exists(Path.Combine(path, "state/transition.xml")),
                "Final payload corruption must retain recovery evidence even when metadata is unchanged.");
            TestAssert.Reject(() => session.Recover());
            TestAssert.Bytes(after, File.ReadAllBytes(Path.Combine(path, "game.html")));
        }

        private sealed class CountingStorage : IHistoryStorage
        {
            private readonly IHistoryStorage _inner;
            internal List<string> Reads { get; } = new();
            internal Action<string>? AfterReplace { get; set; }

            internal CountingStorage(IHistoryStorage inner)
            {
                _inner = inner
                    ?? throw new ArgumentNullException(nameof(inner));
            }

            public IHistoryLease Acquire(CancellationToken cancellation = default)
                => new Lease(_inner.Acquire(cancellation), this);

            private sealed class Lease : IHistoryLease
            {
                private readonly IHistoryLease _inner;
                private readonly CountingStorage _owner;

                internal Lease(IHistoryLease inner, CountingStorage owner)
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
                    _owner.Reads.Add(path);

                    return _inner.OpenRead(path);
                }

                public IReadOnlyList<string> ListChanges()
                    => _inner.ListChanges();

                public void Replace(string path, byte[] bytes, string? expectedSha256)
                {
                    _inner.Replace(path, bytes, expectedSha256);
                    _owner.AfterReplace?.Invoke(path);
                }

                public void Delete(string path, string expectedSha256)
                    => _inner.Delete(path, expectedSha256);

                public void Dispose()
                    => _inner.Dispose();
            }
        }
    }
}
