using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using GameStudio.History;
using static GameStudio.Engine.CheckpointHistory;

namespace GameStudio.Engine
{
    // Borrows the mutation for one inspection or resolution. CheckpointStore drains it.
    /// <summary>Inspects a game against local recovery evidence and resolves the selected action.</summary>
    internal sealed class GameRecoveryOperation
    {
        private readonly string _root;
        private readonly FileProjectStorage _storage;
        private readonly IProjectMutation _mutation;

        internal GameRecoveryOperation(string root, FileProjectStorage storage, IProjectMutation mutation)
        {
            _root = root
                ?? throw new ArgumentNullException(nameof(root));

            _storage = storage
                ?? throw new ArgumentNullException(nameof(storage));

            _mutation = mutation
                ?? throw new ArgumentNullException(nameof(mutation));
        }

        /// <summary>Rechecks the reviewed evidence before adopting the disk version or restoring the last local game.</summary>
        internal void Resolve(GameRecoveryDto decision, bool adopt, Action<string>? write, CancellationToken cancellation)
        {
            var transaction = new CheckpointTransaction(_root, write);
            Ready(transaction);
            // The file or its history may have changed while the user reviewed the recovery choices.
            var current = Inspect(true, cancellation);
            if (decision.Kind != current.Kind || decision.Evidence != current.Evidence || current.Local == null)
                throw new IOException("The game or History changed during review. Review it again.");

            var changes = new Dictionary<string, byte[]?>();
            if (adopt)
            {
                var history = HistoryFiles(transaction, true);
                PreserveCreation(transaction, history, changes);
                foreach (var file in history)
                    changes[file.Key] = null;
                changes["state/base.html"] = GameArchive.Pack(current.Disk!);
            }
            else
            {
                changes["game.html"] = current.Local;
            }

            cancellation.ThrowIfCancellationRequested();
            transaction.Publish(changes, new DirectoryInfo(_root).Name, HashOrAbsent(current.Disk),
                () => CheckEvidence(transaction, current));
            transaction.Complete();

            if (Inspect(false, CancellationToken.None).Kind != GameRecoveryKindEnum.Healthy)
                throw new IOException("The repaired game could not be verified. Review it again.");
        }

        // Clearing an applied first agent change must not send a created game back to its initial brief.
        private static void PreserveCreation(CheckpointTransaction transaction, Dictionary<string, byte[]> history,
            Dictionary<string, byte[]?> changes)
        {
            const string path = "studio/studio-state.xml";
            var bytes = transaction.Read(path);
            if (bytes == null)
                return;

            var studio = CheckpointTransaction.Xml(bytes);
            var creation = ProjectCreationDto.Read(studio.Element("Creation"));
            if (creation == null || creation.BaselineCreated)
                return;

            if (history.Any(file => file.Key.StartsWith("state/applied/", StringComparison.Ordinal)
                && HistoryXml.ReadMetadata(new MemoryStream(file.Value, false)).Kind == "regular"))
            {
                studio.Element("Creation")!.ReplaceWith(new ProjectCreationDto(creation.Origin, creation.StartingPointResourceId, true).ToXml());
                changes[path] = CheckpointTransaction.FormattedBytes(studio);
            }
        }

        internal GameRecoveryDto Inspect(bool review, CancellationToken cancellation)
        {
            var transaction = new CheckpointTransaction(_root);
            byte[]? disk = ReadDisk(transaction);

            try
            {
                var packed = transaction.Read("state/base.html");
                if (packed == null)
                {
                    Ready(transaction);
                    if (Directory.Exists(transaction.PathFor("state")) || disk == null)
                        return new GameRecoveryDto(_root, GameRecoveryKindEnum.Unverified, disk);

                    WorkspaceRules.ValidateGame(disk, cancellation);
                    return new GameRecoveryDto(_root, GameRecoveryKindEnum.Healthy);
                }

                var baseline = GameArchive.Expand(packed);
                var id = WorkspaceRules.ValidateGame(baseline, cancellation).GameUid;
                var session = new HistorySession(new EngineHistoryStorage(_storage, _mutation, cancellation, id));
                if (transaction.Read("state/transition.xml") != null || transaction.Read("state/stage.xml") != null)
                {
                    session.Recover(cancellation);
                    disk = ReadDisk(transaction);
                }
                Ready(transaction);
                var cursor = session.ReadRecoveryPosition(cancellation);
                var expected = cursor.CurrentSha256;
                if (HashOrAbsent(disk) == expected)
                    return new GameRecoveryDto(_root, GameRecoveryKindEnum.Healthy);

                var kind = Classify(disk, id, cancellation);
                if (review == false)
                    return new GameRecoveryDto(_root, kind);

                var files = HistoryFiles(transaction, true);

                var applied = files.Where(file => file.Key.StartsWith("state/applied/", StringComparison.Ordinal))
                    .ToDictionary(file => file.Key, file => file.Value);

                var local = ReplayChain(baseline, applied, id);
                if (ContentIdentity.Hash(local) != expected || WorkspaceRules.ValidateGame(local, cancellation).GameUid != id)
                    return new GameRecoveryDto(_root, GameRecoveryKindEnum.Unverified, disk);

                var redo = files.Where(file => file.Key.StartsWith("state/redo/", StringComparison.Ordinal))
                    .ToDictionary(file => file.Key, file => file.Value);

                ReplayChain(local, redo, id, cursor.CursorId, "undone");

                return new GameRecoveryDto(_root, kind, disk, local, Evidence(disk, packed, files, transaction));
            }
            catch (Exception error) when (error is not OperationCanceledException and not OutOfMemoryException)
            {
                return new GameRecoveryDto(_root, error is IOException or UnauthorizedAccessException
                    ? GameRecoveryKindEnum.Unavailable
                    : GameRecoveryKindEnum.Unverified, disk);
            }
        }

        private static GameRecoveryKindEnum Classify(byte[]? disk, string id, CancellationToken cancellation)
        {
            if (disk == null)
                return GameRecoveryKindEnum.Missing;

            try
            {
                return WorkspaceRules.ValidateGame(disk, cancellation).GameUid == id
                    ? GameRecoveryKindEnum.Changed
                    : GameRecoveryKindEnum.Different;
            }
            catch (Exception error) when (error is InvalidDataException or ArgumentException or System.Text.Json.JsonException or FormatException)
            {
                return GameRecoveryKindEnum.Invalid;
            }
        }

        private static byte[]? ReadDisk(CheckpointTransaction transaction)
        {
            var path = transaction.PathFor("game.html");

            try
            {
                File.GetAttributes(path);
            }
            catch (FileNotFoundException)
            {
                return null;
            }

            return Required(transaction, "game.html");
        }

        private static string HashOrAbsent(byte[]? bytes)
            => bytes == null
                ? "absent"
                : ContentIdentity.Hash(bytes);

        private static string Evidence(byte[]? disk, byte[] packed, Dictionary<string, byte[]> files, CheckpointTransaction transaction)
            => HashOrAbsent(disk) + ContentIdentity.Hash(packed) + HashOrAbsent(transaction.Read("studio/studio-state.xml"))
                 + string.Concat(files.OrderBy(file => file.Key, StringComparer.Ordinal)
                .Select(file => file.Key + ":" + ContentIdentity.Hash(file.Value)));

        private static void CheckEvidence(CheckpointTransaction transaction, GameRecoveryDto decision)
        {
            Ready(transaction);
            if (Evidence(ReadDisk(transaction), Required(transaction, "state/base.html"), HistoryFiles(transaction, true), transaction) != decision.Evidence)
                throw new IOException("The game or History changed. Review it again.");
        }
    }
}
