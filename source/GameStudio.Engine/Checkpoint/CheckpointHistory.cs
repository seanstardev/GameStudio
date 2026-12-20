using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using GameStudio.History;

namespace GameStudio.Engine
{
    /// <summary>Verifies the archived change chain and reconstructs the expected game for checkpoint validation.</summary>
    internal static class CheckpointHistory
    {
        internal static void Ready(CheckpointTransaction transaction)
        {
            foreach (var file in new[] { "state/transition.xml", "state/stage.xml", ".checkpoint-operation/transaction.xml" })
                if (transaction.Read(file) != null)
                    throw new InvalidOperationException(
                        "Finish recovery before creating or restoring a checkpoint.");
        }

        internal static Dictionary<string, byte[]> HistoryFiles(CheckpointTransaction transaction, bool redo)
        {
            var result = new Dictionary<string, byte[]>(StringComparer.Ordinal);
            foreach (var directory in redo
                ? new[] { "state/applied", "state/redo" }
                : new[] { "state/applied" })
            {
                var path = transaction.PathFor(directory);
                if (Directory.Exists(path))
                    foreach (var file in Directory.GetFiles(path, "*.xml"))
                        result.Add(directory + "/" + Path.GetFileName(file), Required(transaction, directory + "/" + Path.GetFileName(file)));
            }
            return result;
        }

        internal static Dictionary<string, byte[]> VerifyHistory(CheckpointTransaction transaction, byte[] game)
        {
            var files = HistoryFiles(transaction, false);
            VerifyChain(GameArchive.Expand(Required(transaction, "state/base.html")), files, game);

            return files;
        }

        internal static void VerifyChain(byte[] baseline, IReadOnlyDictionary<string, byte[]> files, byte[] game)
        {
            var gameId = ContainerCodec.Read(Encoding.UTF8.GetString(game)).GameUid;
            if (ContainerCodec.Read(Encoding.UTF8.GetString(baseline)).GameUid != gameId)
                throw new InvalidDataException(
                    "Checkpoint baseline belongs to another game.");

            if (ReplayChain(baseline, files, gameId).SequenceEqual(game) == false)
                throw new InvalidDataException(
                    "The saved game does not match its verified history.");
        }

        internal static byte[] ReplayChain(byte[] baseline, IReadOnlyDictionary<string, byte[]> files, string gameId,
            string? parent = null, string status = "applied")
        {
            var records = files.ToDictionary(file => file.Key, file => HistoryXml.Read(new MemoryStream(file.Value, false)));
            var image = baseline;

            // One reverse check can overlap the next forward step. Large images retain
            // the serial path, bounding the extra retained images on modest machines.
            var parallelReverse = Environment.ProcessorCount > 1 && records.Values.All(record =>
                Math.Max(record.Metadata.Before.Bytes, record.Metadata.After.Bytes) <= 8 * 1024 * 1024);

            Task? reverse = null;

            try
            {
                while (records.Count != 0)
                {
                    var next = records.Where(file => file.Value.Metadata.ParentId == parent).ToArray();
                    if (next.Length != 1)
                        throw new InvalidDataException(
                            "Checkpoint refuses disconnected or ambiguous applied history.");
                    var change = next[0];
                    if (change.Value.Metadata.State != status || change.Value.Metadata.GameId != gameId
                        || Path.GetFileName(change.Key) != change.Value.Metadata.Id + ".xml")
                        throw new InvalidDataException(
                            "Checkpoint history identity/status mismatch.");
                    var before = image;
                    var after = change.Value.RedoGame(before);
                    reverse?.GetAwaiter().GetResult();
                    reverse = null;
                    if (parallelReverse)
                        reverse = Task.Run(() => VerifyReverse(change.Value, before, after));
                    else
                        VerifyReverse(change.Value, before, after);
                    image = after;
                    parent = change.Value.Metadata.Id;
                    records.Remove(change.Key);
                }
                return image;
            }
            finally
            {
                // No publication or lease release can overtake the final reverse proof,
                // including when a later forward decode fails.
                reverse?.GetAwaiter().GetResult();
            }
        }

        private static void VerifyReverse(HistoryChangeDto change, byte[] before, byte[] after)
        {
            if (change.UndoGame(after).SequenceEqual(before) == false)
                throw new InvalidDataException(
                    "Checkpoint reverse history does not restore its exact parent.");
        }

        internal static byte[] Required(CheckpointTransaction transaction, string path)
            => transaction.Read(path)
                ?? throw new FileNotFoundException("Checkpoint file is missing: " + path);
    }
}
