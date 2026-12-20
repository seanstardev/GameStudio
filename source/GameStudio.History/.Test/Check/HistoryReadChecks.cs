using System;
using System.IO;

namespace GameStudio.History.Test
{
    internal static class HistoryReadChecks
    {
        internal static void Run(string root)
        {
            var before = Fixtures.Text("original game");

            foreach (var seekable in new[] { true, false })
            {
                var directory = Path.Combine(root, "stream-reads-" + seekable);
                var storage = HistoryFileStorage.Create(directory, before, "test-game");
                new HistorySession(storage).Initialize("test-game");
                var wrapper = Wrapped(storage, before, seekable, before.Length);
                using var plan = new HistorySession(wrapper).PrepareCommit();
                var after = Fixtures.Text("changed game");
                plan.Stage(Fixtures.Change("diff-read", null, before, after), DateTimeOffset.UtcNow);
                wrapper.GameRead = null;
                plan.Complete();
                TestAssert.Bytes(after, File.ReadAllBytes(Path.Combine(directory, "game.html")));
            }

            foreach (var length in new[] { 0, before.Length - 1, before.Length + 1, HistoryLimits.ImageBytes + 1 })
            {
                var directory = Path.Combine(root, "bad-length-" + length);
                var storage = HistoryFileStorage.Create(directory, before, "test-game");
                new HistorySession(storage).Initialize("test-game");
                var session = new HistorySession(Wrapped(storage, before, true, length));
                TestAssert.Reject(() => session.PrepareCommit().Dispose());
            }

            foreach (var staged in new[] { false, true })
                RejectAlteredRecord(root, before, staged);

            foreach (var file in new[] { "stage.xml", "transition.xml" })
                RejectAlteredPublication(root, before, file);
        }

        private static FaultStorage Wrapped(IHistoryStorage storage, byte[] before, bool seekable, int length)
        {
            var wrapper = new FaultStorage(storage)
            {
                GameRead = () => new ShortReadStream(before, seekable, length)
            };

            return wrapper;
        }

        private static void RejectAlteredRecord(string root, byte[] before, bool staged)
        {
            var directory = Path.Combine(root, "altered-record-" + staged);
            var storage = HistoryFileStorage.Create(directory, before, "test-game");
            var session = new HistorySession(storage);
            session.Initialize("test-game");
            var middle = Fixtures.Text("first change");
            session.Commit(Fixtures.Change("diff-first", null, before, middle), DateTimeOffset.UtcNow);
            using var plan = session.PrepareCommit();
            var change = Fixtures.Change("diff-next", "diff-first", middle, before);
            if (staged)
                plan.Stage(change, DateTimeOffset.UtcNow);

            var path = Path.Combine(directory, "state/applied/diff-first.xml");
            var timestamp = File.GetLastWriteTimeUtc(path);
            var bytes = File.ReadAllBytes(path);
            bytes[bytes.Length - 1] ^= 1;
            File.WriteAllBytes(path, bytes);
            File.SetLastWriteTimeUtc(path, timestamp);

            if (staged)
                TestAssert.Reject(plan.Complete);
            else
                TestAssert.Reject(() => plan.Stage(change, DateTimeOffset.UtcNow));

            TestAssert.Bytes(middle, File.ReadAllBytes(Path.Combine(directory, "game.html")));
            TestAssert.Bytes(bytes, File.ReadAllBytes(path));
            TestAssert.True(File.Exists(Path.Combine(directory, "state/transition.xml")) == staged,
                "Only a previously admitted save must retain pending recovery evidence.");
        }

        private static void RejectAlteredPublication(string root, byte[] before, string file)
        {
            var directory = Path.Combine(root, "altered-" + file);
            var storage = HistoryFileStorage.Create(directory, before, "test-game");
            var session = new HistorySession(storage);
            session.Initialize("test-game");
            var after = Fixtures.Text("changed game");
            var path = Path.Combine(directory, "state", file);
            var game = Path.Combine(directory, "game.html");
            byte[] bytes;

            using (var plan = session.PrepareCommit())
            {
                plan.Stage(Fixtures.Change("diff-stage", null, before, after), DateTimeOffset.UtcNow);
                bytes = File.ReadAllBytes(path);
                bytes[bytes.Length / 2] ^= 1;
                File.WriteAllBytes(path, bytes);
                TestAssert.Reject(plan.Complete);
                TestAssert.Bytes(before, File.ReadAllBytes(game));
            }

            var reopened = new HistorySession(storage);
            TestAssert.Reject(() => reopened.Recover());
            TestAssert.Bytes(before, File.ReadAllBytes(game));
            bytes[bytes.Length / 2] ^= 1;
            File.WriteAllBytes(path, bytes);
            TestAssert.True(reopened.Recover(), "A repaired transition must recover without an in-memory proof.");
            TestAssert.Bytes(after, File.ReadAllBytes(game));
            reopened.UndoThrough("diff-stage", DateTimeOffset.UtcNow);
            TestAssert.Bytes(before, File.ReadAllBytes(game));
            reopened.RedoThrough("diff-stage", DateTimeOffset.UtcNow);
            TestAssert.Bytes(after, File.ReadAllBytes(game));
        }

        private sealed class ShortReadStream : MemoryStream
        {
            private readonly bool _seekable;
            private readonly int _length;

            internal ShortReadStream(byte[] bytes, bool seekable, int length) : base(bytes, false)
            {
                _seekable = seekable;
                _length = length;
            }

            public override bool CanSeek
                => _seekable;

            public override long Length
                => _seekable
                    ? _length
                    : throw new NotSupportedException();

            public override int Read(byte[] buffer, int offset, int count)
                => base.Read(buffer, offset, Math.Min(count, 2));
        }
    }
}
