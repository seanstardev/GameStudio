using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Xml.Linq;

namespace GameStudio.History
{
    // A step pins only the files it uses. Restart recovery independently checks the full target chain.
    /// <summary>Publishes journal folder changes and resolves interrupted publications.</summary>
    internal static class FolderTransaction
    {
        internal static FolderPublicationProofDto Publish(IHistoryLease lease, WorkspaceStateDto next, HistoryChangeDto change, string operation,
            DateTimeOffset time, byte[] expectedRecord, bool complete, IReadOnlyDictionary<string, HistoryMetadataDto> capturedRecords,
            Dictionary<string, byte[]> sourcePayloads)
        {
            var sources = SourceHashes(sourcePayloads);
            var id = change.Metadata.Id;
            var applied = HistoryPath.Change(id);
            var undone = "state/redo/" + id + ".xml";

            var origin = operation == "redo"
                ? undone
                : applied;

            var destination = operation == "undo"
                ? undone
                : applied;

            if (sources.TryGetValue(origin, out var expected) == false || expected != HistoryIdentity.Sha256(expectedRecord))
                throw new InvalidDataException(
                    "History record changed before folder publication.");

            // Commits just serialized the verified change. Moves must still match their earlier range preflight.
            if (operation != "commit")
            {
                using var expectedInput = new MemoryStream(expectedRecord, false);
                if (HistoryXml.Write(HistoryXml.Read(expectedInput)).SequenceEqual(HistoryXml.Write(change)) == false)
                    throw new InvalidDataException(
                        "Preflight history and current record no longer agree.");
            }

            var finalChange = change.WithStatus(operation, time);
            var final = HistoryXml.Write(finalChange);
            var finalHash = HistoryIdentity.Sha256(final);
            var targetPayloads = new Dictionary<string, byte[]>(sourcePayloads, StringComparer.Ordinal);
            var targets = new Dictionary<string, string>(sources, StringComparer.Ordinal);
            var targetRows = capturedRecords.ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal);

            foreach (var path in sources.Keys)
            {
                if (path == origin || (operation == "commit" && path.StartsWith("state/redo/", StringComparison.Ordinal)))
                {
                    targetPayloads.Remove(path);
                    targets.Remove(path);
                    targetRows.Remove(path);
                }
            }

            targets.Add(destination, finalHash);
            targetPayloads.Add(destination, final);
            targetRows.Add(destination, finalChange.Metadata);

            var targetSnapshot = HistoryIndex.Read(lease, capturedRecords: targetRows, capturedBaseHash: next.BaseSha256);

            var before = operation == "undo"
                ? change.Metadata.After.Sha256
                : change.Metadata.Before.Sha256;

            var after = operation == "undo"
                ? change.Metadata.Before.Sha256
                : change.Metadata.After.Sha256;

            if (HistoryIdentity.Sha256(SessionXml.Required(lease, "game.html", HistoryLimits.ImageBytes)) != before
                || targetSnapshot.CurrentSha256 != after || targetSnapshot.State.CursorId != next.CursorId || targetSnapshot.State.TipId != next.TipId)
                throw new InvalidDataException(
                    "The game or current history position changed before publication.");

            var pending = new XElement("HistoryStep", new XAttribute("schemaVersion", "1"),
                new XAttribute("operation", operation), new XAttribute("before", before), new XAttribute("after", after),
                new XElement("NextState", Convert.ToBase64String(SessionXml.State(next))),
                Files("Sources", sources), Files("Targets", targets),
                new XAttribute("id", id), new XAttribute("stageHash", finalHash));

            pending.Add(new XAttribute("integrity", HistoryIdentity.Sha256(SessionXml.Bytes(pending))));
            var manifest = SessionXml.FormattedBytes(pending);
            var proof = new FolderPublicationProofDto(manifest, targetPayloads, targets, targetSnapshot, finalChange);
            string? oldHash = null;
            using (var oldStage = lease.OpenRead("state/stage.xml"))
            {
                if (oldStage != null)
                {
                    oldStage.Dispose();
                    oldHash = HistoryIdentity.Sha256(SessionXml.Required(lease, "state/stage.xml"));
                }
            }

            lease.Replace("state/stage.xml", final.ToArray(), oldHash);
            lease.Replace("state/transition.xml", manifest, null);
            Recover(lease, validateOnly: complete == false, proof: proof);

            return proof;
        }

        internal static bool Recover(IHistoryLease lease, bool validateOnly = false, FolderPublicationProofDto? proof = null)
        {
            var bytes = SessionXml.Required(lease, "state/transition.xml", HistoryLimits.MetadataBytes);
            var pending = ReadPending(bytes);
            var step = pending.Name == "HistoryStep";

            var elementName = step
                ? "HistoryStep"
                : "FolderPending";

            HistoryXml.Shape(pending, elementName, "schemaVersion operation before after id stageHash", "NextState Sources Targets");
            SessionXml.Version(pending);
            var operation = HistoryXml.Attr(pending, "operation");
            if (operation != "commit" && operation != "undo" && operation != "redo")
                throw new InvalidDataException(
                    "Invalid folder history operation.");

            var sources = ReadFiles(HistoryXml.Child(pending, "Sources"));
            var targets = ReadFiles(HistoryXml.Child(pending, "Targets"));

            var currentPayloads = proof == null
                ? ReadAll(lease)
                : ReadForProof(lease, proof, sources, targets);

            var current = Hashes(currentPayloads, proof);
            if (step && proof == null)
            {
                // Unrelated files are witnesses on restart only. Never delete or relocate them.
                foreach (var pair in current)
                {
                    if (sources.ContainsKey(pair.Key) || targets.ContainsKey(pair.Key))
                        continue;

                    sources.Add(pair.Key, pair.Value);
                    targets.Add(pair.Key, pair.Value);
                }
            }

            var next = SessionXml.State(Convert.FromBase64String(HistoryXml.Child(pending, "NextState").Value));
            var id = (string?)pending.Attribute("id");
            var stageHash = (string?)pending.Attribute("stageHash");
            var payloads = new Dictionary<string, byte[]>(StringComparer.Ordinal);

            // Reject altered/new files before touching the game or completing any folder move.
            foreach (var file in current)
            {
                if ((sources.TryGetValue(file.Key, out var old) == false || old != file.Value)
                    && (targets.TryGetValue(file.Key, out var desired) == false || desired != file.Value))
                    throw new InvalidDataException("History changed outside the pending folder operation: " + file.Key);
            }

            foreach (var source in sources)
            {
                if (current.TryGetValue(source.Key, out var present) && present == source.Value)
                    continue;

                var name = Path.GetFileName(source.Key);
                // An obsolete Redo source may already have been deleted by this admitted operation.
                if (targets.Keys.Any(path => Path.GetFileName(path) == name) == false)
                    continue;

                var available = current.FirstOrDefault(file => Path.GetFileName(file.Key) == name && file.Value == source.Value);
                if (available.Key == null && (id == null || name != id + ".xml"
                    || current.Any(file => Path.GetFileName(file.Key) == name && file.Value == stageHash) == false))
                    throw new InvalidDataException("A pending history source disappeared: " + source.Key);
            }

            foreach (var target in targets)
            {
                // The exact destination has already been verified. Search alternate locations only for transitions.
                if (current.TryGetValue(target.Key, out var present) && present == target.Value)
                {
                    payloads.Add(target.Key, currentPayloads[target.Key]);
                    continue;
                }

                var available = current.FirstOrDefault(file => Path.GetFileName(file.Key) == Path.GetFileName(target.Key) && file.Value == target.Value);
                byte[] value;
                if (available.Key != null)
                    value = currentPayloads[available.Key];
                else if (stageHash == target.Value && Path.GetFileName(target.Key) == id + ".xml")
                    value = SessionXml.Required(lease, "state/stage.xml");
                else
                {
                    var source = sources.Single(file => Path.GetFileName(file.Key) == Path.GetFileName(target.Key));
                    var location = current.Single(file => Path.GetFileName(file.Key) == Path.GetFileName(target.Key) && file.Value == source.Value);
                    value = currentPayloads[location.Key];
                }

                if (PayloadHash(proof, target.Key, value) != target.Value)
                    throw new InvalidDataException(
                        "Pending history payload no longer matches its pinned hash.");

                payloads.Add(target.Key, value);
            }

            using var planned = new PlannedHistoryLease(lease, payloads);
            proof?.Verify(bytes, payloads);

            var expectedSnapshot = proof?.Snapshot
                ?? HistoryIndex.Read(planned);

            if (proof != null && HistoryIdentity.Sha256(SessionXml.Required(lease, "state/base.html", HistoryLimits.ImageBytes))
                != expectedSnapshot.State.BaseSha256)
                throw new InvalidDataException(
                    "History baseline changed after save preparation.");
            if (expectedSnapshot.State.GameId != next.GameId || expectedSnapshot.State.TipId != next.TipId
                || expectedSnapshot.State.CursorId != next.CursorId
                || expectedSnapshot.CurrentSha256 != HistoryXml.Attr(pending, "after"))
                throw new InvalidDataException(
                    "Pending target layout and selected history disagree.");

            var image = SessionXml.Required(lease, "game.html", HistoryLimits.ImageBytes);
            var hash = HistoryIdentity.Sha256(image);
            var before = HistoryXml.Attr(pending, "before");
            var after = HistoryXml.Attr(pending, "after");
            if (hash != before && hash != after)
                throw new InvalidDataException(
                    "Game matches neither side of the pending folder operation; nothing was overwritten.");

            if (id != null)
            {
                var changed = payloads.Single(file => Path.GetFileName(file.Key) == id + ".xml");
                using var input = new MemoryStream(changed.Value, false);

                var record = proof?.Change
                    ?? HistoryXml.Read(input);

                if (record.Metadata.Id != id || record.Metadata.GameId != next.GameId
                    || record.Metadata.State != (operation == "undo"
                        ? "undone"
                        : "applied")
                    || record.Metadata.Before.Sha256 != (operation == "undo"
                        ? after
                        : before)
                    || record.Metadata.After.Sha256 != (operation == "undo"
                        ? before
                        : after))
                    throw new InvalidDataException(
                        "Pending game transition and record disagree.");

                if (hash == before)
                {
                    var result = operation == "undo"
                        ? record.UndoGame(image)
                        : record.RedoGame(image);

                    if (validateOnly)
                        return true;

                    lease.Replace("game.html", result, hash);
                }
                else if (operation == "undo")
                    record.RedoGame(image);
                else
                    record.UndoGame(image);
            }
            else if (before != after)
                throw new InvalidDataException(
                    "A folder-only operation cannot change the game image.");

            if (validateOnly)
                return true;

            // Copy/verify every destination before deleting any source. Recovery tolerates these exact duplicate copies.
            foreach (var target in targets)
            {
                if (current.TryGetValue(target.Key, out var actual) && actual == target.Value)
                    continue;

                lease.Replace(target.Key, payloads[target.Key], current.TryGetValue(target.Key, out actual)
                    ? actual
                    : null);
            }

            foreach (var source in current)
            {
                if (targets.ContainsKey(source.Key) == false)
                    lease.Delete(source.Key, source.Value);
            }

            // The graph was verified from payloads above. Exact fresh destination bytes prove that same graph is now on disk.
            var finalPaths = proof == null
                ? lease.ListChanges()
                : Present(lease, sources, targets);

            if (finalPaths.Count != targets.Count || finalPaths.Any(path => targets.ContainsKey(path) == false)
                || PayloadsMatch(lease, payloads) == false
                || HistoryIdentity.Sha256(SessionXml.Required(lease, "state/base.html", HistoryLimits.ImageBytes)) != expectedSnapshot.State.BaseSha256
                || HistoryIdentity.Sha256(SessionXml.Required(lease, "game.html", HistoryLimits.ImageBytes)) != after)
                throw new InvalidDataException(
                    "Completed folder history does not match its verified target.");

            using (var stage = lease.OpenRead("state/stage.xml"))
            {
                if (stage != null && stageHash != null)
                {
                    stage.Dispose();
                    lease.Delete("state/stage.xml", stageHash);
                }
            }

            lease.Delete("state/transition.xml", HistoryIdentity.Sha256(bytes));

            return true;
        }

        private static Dictionary<string, string> Capture(IHistoryLease lease)
            => Hashes(ReadAll(lease));

        private static bool PayloadsMatch(IHistoryLease lease, IReadOnlyDictionary<string, byte[]> payloads)
        {
            var buffer = new byte[81920];

            return payloads.All(pair => SessionXml.Matches(lease, pair.Key, pair.Value, buffer));
        }

        private static Dictionary<string, byte[]> ReadForProof(IHistoryLease lease, FolderPublicationProofDto proof,
            IReadOnlyDictionary<string, string> sources, IReadOnlyDictionary<string, string> targets)
        {
            var buffer = new byte[81920];
            var records = new Dictionary<string, byte[]>(StringComparer.Ordinal);
            foreach (var path in Present(lease, sources, targets))
            {
                // A changed or moved record may be on either side of the transition.
                var unchanged = sources.TryGetValue(path, out var before)
                    && targets.TryGetValue(path, out var after) && before == after;

                records.Add(path, unchanged
                    ? proof.ReadUnchanged(lease, path, buffer)
                    : SessionXml.Required(lease, path));
            }

            return records;
        }

        private static IReadOnlyList<string> Present(IHistoryLease lease, IReadOnlyDictionary<string, string> sources,
            IReadOnlyDictionary<string, string> targets)
        {
            var present = new List<string>();
            foreach (var path in sources.Keys.Union(targets.Keys, StringComparer.Ordinal))
            {
                using var stream = lease.OpenRead(path);
                if (stream != null)
                    present.Add(path);
            }

            return present;
        }

        private static Dictionary<string, byte[]> ReadAll(IHistoryLease lease)
            => lease.ListChanges().ToDictionary(path => path, path => SessionXml.Required(lease, path), StringComparer.Ordinal);

        private static Dictionary<string, string> SourceHashes(Dictionary<string, byte[]> records)
        {
            // Only CPU work on private buffers runs concurrently. Keep lease IO and manifest order serial.
            if (records.Count < 4 || Environment.ProcessorCount < 2 || records.Values.Sum(bytes => bytes.LongLength) < 8388608)
                return Hashes(records);

            var rows = records.ToArray();
            var hashes = new string[rows.Length];
            var options = new ParallelOptions { MaxDegreeOfParallelism = Math.Min(Environment.ProcessorCount, 4) };
            Parallel.For(0, rows.Length, options, index => hashes[index] = HistoryIdentity.Sha256(rows[index].Value));

            var result = new Dictionary<string, string>(rows.Length, StringComparer.Ordinal);
            for (var index = 0; index < rows.Length; index++)
                result.Add(rows[index].Key, hashes[index]);

            return result;
        }

        private static Dictionary<string, string> Hashes(IReadOnlyDictionary<string, byte[]> records,
            FolderPublicationProofDto? proof = null)
            => records.ToDictionary(file => file.Key,
                file => PayloadHash(proof, file.Key, file.Value), StringComparer.Ordinal);

        private static string PayloadHash(FolderPublicationProofDto? proof, string path, byte[] bytes)
            => proof?.VerifiedHash(path, bytes)
                ?? HistoryIdentity.Sha256(bytes);

        internal static bool Confirm(IHistoryLease lease, string id, string operation)
        {
            var pending = ReadPending(SessionXml.Required(lease, "state/transition.xml", HistoryLimits.MetadataBytes));
            if ((string?)pending.Attribute("id") != id || (string?)pending.Attribute("operation") != operation)
                return false;

            var targets = ReadFiles(HistoryXml.Child(pending, "Targets"));
            var current = Capture(lease);
            if (pending.Name == "HistoryStep")
            {
                var sources = ReadFiles(HistoryXml.Child(pending, "Sources"));
                foreach (var path in current.Keys.Where(path => !sources.ContainsKey(path) && !targets.ContainsKey(path)).ToArray())
                    current.Remove(path);
            }


            return current.Count == targets.Count && targets.All(file => current.TryGetValue(file.Key, out var hash) && hash == file.Value)
                && HistoryIdentity.Sha256(SessionXml.Required(lease, "game.html", HistoryLimits.ImageBytes)) == (string?)pending.Attribute("after");
        }

        private static XElement Files(string name, Dictionary<string, string> files)
            => new XElement(name, files.OrderBy(file => file.Key, StringComparer.Ordinal).Select(file =>
                new XElement("File", new XAttribute("path", file.Key), new XAttribute("sha256", file.Value))));

        private static XElement ReadPending(byte[] bytes)
        {
            var pending = SessionXml.Read(bytes);
            var hash = HistoryXml.Attr(pending, "integrity");
            pending.Attribute("integrity")!.Remove();
            if (HistoryIdentity.Sha256(SessionXml.Bytes(pending)) != hash)
                throw new InvalidDataException(
                    "Pending folder recovery evidence failed its integrity check.");

            return pending;
        }

        private static Dictionary<string, string> ReadFiles(XElement element)
        {
            HistoryXml.Shape(element, element.Name.LocalName, "", "File", true);
            var result = new Dictionary<string, string>(StringComparer.Ordinal);

            foreach (var file in element.Elements())
            {
                HistoryXml.Shape(file, "File", "path sha256", "");
                var path = HistoryXml.Attr(file, "path");
                HistoryPath.Validate(path);
                if (path.StartsWith("state/applied/", StringComparison.Ordinal) == false
                    && path.StartsWith("state/redo/", StringComparison.Ordinal) == false)
                    throw new InvalidDataException(
                        "Pending record is outside history folders.");

                result.Add(path, new ImageIdentityDto(0, HistoryXml.Attr(file, "sha256")).Sha256);
            }

            return result;
        }
    }
}
