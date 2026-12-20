using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;

namespace GameStudio.History
{
    /// <summary>Opens filesystem-backed history and grants access through a lease.</summary>
    public sealed class HistoryFileStorage : IHistoryStorage
    {
        private const string Marker = "GameStudio.OffGridHistory/v1";
        private readonly string _root;
        private readonly string _gameId;

        public HistoryFileStorage(string root, string gameId)
        {
            _gameId = HistoryIdentity.Identifier(gameId, nameof(gameId));

            if (root == null)
                throw new ArgumentNullException(nameof(root));

            _root = Path.GetFullPath(HistoryIdentity.Required(root, nameof(root)));
            var marker = Path.Combine(_root, ".offgrid-history");
            HistoryPath.Check(_root, marker);

            if (File.Exists(marker) == false || MarkerMatches(marker) == false)
                throw new InvalidDataException(
                    "This is not an explicitly created off-grid history workspace.");
        }

        public static HistoryFileStorage Create(string root, byte[] game, string gameId)
        {
            if (root == null)
                throw new ArgumentNullException(nameof(root));
            if (game == null)
                throw new ArgumentNullException(nameof(game));
            HistoryIdentity.Identifier(gameId, nameof(gameId));

            if (game.Length > HistoryLimits.ImageBytes)
                throw new ArgumentOutOfRangeException(nameof(game));

            var absolute = Path.GetFullPath(HistoryIdentity.Required(root, nameof(root)));
            HistoryPath.Check(absolute, Path.Combine(absolute, ".offgrid-history"));

            if (Directory.Exists(absolute) && Directory.EnumerateFileSystemEntries(absolute).Any())
                throw new IOException(
                    "Off-grid creation requires a new or empty directory; live projects are forbidden.");

            Directory.CreateDirectory(absolute);
            WriteNew(Path.Combine(absolute, ".offgrid-history"), Encoding.UTF8.GetBytes(Marker));
            WriteNew(Path.Combine(absolute, "game.html"), game);

            return new HistoryFileStorage(absolute, gameId);
        }

        public IHistoryLease Acquire(CancellationToken cancellation = default)
        {
            var target = Path.Combine(_root, ".gamestudio-engine.lock");
            var deadline = System.Diagnostics.Stopwatch.StartNew();

            while (true)
            {
                cancellation.ThrowIfCancellationRequested();
                HistoryPath.Check(_root, target);
                FileStream handle;

                try
                {
                    handle = new FileStream(target, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
                }
                catch (IOException)
                {
                    if (deadline.Elapsed > TimeSpan.FromSeconds(30))
                        throw;

                    if (cancellation.WaitHandle.WaitOne(25))
                        cancellation.ThrowIfCancellationRequested();

                    continue;
                }

                return new HistoryFileLease(_root, handle, _gameId);
            }
        }

        private static bool MarkerMatches(string path)
        {
            var expected = Encoding.UTF8.GetBytes(Marker);
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);

            if (stream.Length != expected.Length)
                return false;

            foreach (var value in expected)
            {
                if (stream.ReadByte() != value)
                    return false;
            }

            return stream.ReadByte() == -1;
        }

        internal static void WriteNew(string path, byte[] bytes)
        {
            using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            stream.Write(bytes, 0, bytes.Length);
            stream.Flush(true);
        }
    }
}
