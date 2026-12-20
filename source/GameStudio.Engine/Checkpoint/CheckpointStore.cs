using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;
using GameStudio.History;
using static GameStudio.Engine.CheckpointHistory;

namespace GameStudio.Engine
{
    // Disk checkpoint operations borrow the same exclusive game-file lease after the live session drains.
    /// <summary>Coordinates checkpoint creation, inspection, restoration and deletion for one game.</summary>
    public sealed class CheckpointStore
    {
        private string _root;
        private readonly Action<string>? _write;
        private readonly OperationDiagnostics _diagnostics = new();

        public IReadOnlyList<OperationObservationDto> DrainDiagnostics()
            => _diagnostics.Drain();

        public CheckpointStore(string projectFolder) : this(projectFolder, null) { }

        internal CheckpointStore(string projectFolder, Action<string>? write)
        {
            _root = Path.GetFullPath(projectFolder
                ?? throw new ArgumentNullException(nameof(projectFolder)));

            _write = write;
            new CheckpointTransaction(_root).PathFor("game.html");
        }

        public string ProjectFolder
            => _root;

        public string DeletionIdentity(string folder)
        {
            ValidateFolder(folder);
            var transaction = new CheckpointTransaction(_root);
            var prefix = "checkpoint/" + folder;
            var target = transaction.PathFor(prefix);
            if (Directory.Exists(target) == false)
                throw new DirectoryNotFoundException(
                    "The selected checkpoint is no longer available.");

            var files = EnumerateFiles(transaction, prefix).Take(10001).OrderBy(path => path, StringComparer.Ordinal).ToArray();
            if (files.Length > 10000)
                throw new InvalidDataException(
                    "The checkpoint contains too many files.");

            var identity = new XElement("CheckpointDeletion", new XAttribute("folder", folder));
            foreach (var file in files)
            {
                var path = transaction.PathFor(file);

                var hash = AtomicFileIO.Hash(path, 224 * 1024 * 1024, CancellationToken.None)
                    ?? throw new IOException(
                        "The checkpoint changed while reading it. Open it again.");

                identity.Add(new XElement("File", new XAttribute("path", file), new XAttribute("sha256", hash)));
            }

            return ContentIdentity.Hash(CheckpointTransaction.Bytes(identity));
        }

        public CheckpointDeletionResultDto Delete(string folder, string expectedIdentity,
            IWorkspaceRecycleBin? recycleBin, bool permanently = false, CancellationToken cancellation = default)
        {
            ValidateFolder(folder);
            if (string.IsNullOrWhiteSpace(expectedIdentity))
                throw new ArgumentException(
                    "A confirmed checkpoint identity is required.", nameof(expectedIdentity));
            if (permanently == false && recycleBin == null)
                throw new ArgumentNullException(nameof(recycleBin));

            using var lease = Lock(cancellation);
            var transaction = new CheckpointTransaction(_root);
            Ready(transaction);
            var target = transaction.PathFor("checkpoint/" + folder);
            if (DeletionIdentity(folder) != expectedIdentity)
                throw new IOException(
                    "The checkpoint changed after confirmation. Select it and confirm deletion again.");
            cancellation.ThrowIfCancellationRequested();

            try
            {
                if (permanently)
                    DeleteCheckpointFolder(transaction, "checkpoint/" + folder);
                else
                    recycleBin!.Recycle(target);
                if (DeletionTargetAbsent(target) == false)
                    throw new IOException(
                        "The operation did not remove the checkpoint folder.");

                return new CheckpointDeletionResultDto(MutationOutcomeEnum.Committed, false, "");
            }
            catch (Exception error)
            {
                if (DeletionTargetAbsent(target))
                    return new CheckpointDeletionResultDto(MutationOutcomeEnum.CommittedWithWarning, false,
                        "The checkpoint folder was removed, but the operation reported: " + error.Message);
                var unchanged = false;

                try { unchanged = DeletionIdentity(folder) == expectedIdentity; }
                catch (Exception) { /* An unverified remaining folder is never offered for automatic retry. */ }

                return new CheckpointDeletionResultDto(unchanged
                    ? MutationOutcomeEnum.NotApplied
                    : MutationOutcomeEnum.RecoveryRequired, permanently == false && unchanged,
                    (permanently
                        ? "Permanent deletion did not complete. Check the remaining checkpoint folder before trying again.\n\n"
                        : "The checkpoint could not be moved to the Recycle Bin or Trash.\n\n")
                    + error.Message);
            }
        }

        private static bool DeletionTargetAbsent(string target)
        {
            try { File.GetAttributes(target); }
            catch (FileNotFoundException) { return true; }
            catch (DirectoryNotFoundException) { return Directory.Exists(Path.GetDirectoryName(target)); }
            catch (Exception) { /* An inaccessible target has an unknown outcome, not a proved removal. */ }

            return false;
        }

        private static void DeleteCheckpointFolder(CheckpointTransaction transaction, string relative)
        {
            var manifest = relative + "/checkpoint.xml";
            foreach (var file in EnumerateFiles(transaction, relative).OrderBy(path => path, StringComparer.Ordinal))
            {
                if (file != manifest)
                    File.Delete(transaction.PathFor(file));
            }
            RemoveDirectories(relative);
            File.Delete(transaction.PathFor(manifest));
            Directory.Delete(transaction.PathFor(relative), false);

            void RemoveDirectories(string parent)
            {
                foreach (var directory in Directory.GetDirectories(transaction.PathFor(parent)))
                {
                    var child = parent + "/" + Path.GetFileName(directory);
                    transaction.PathFor(child);
                    RemoveDirectories(child);
                    Directory.Delete(transaction.PathFor(child), false);
                }
            }
        }

        public IReadOnlyList<CheckpointInfoDto> List()
        {
            var transaction = new CheckpointTransaction(_root);
            var path = transaction.PathFor("checkpoint");
            if (Directory.Exists(path) == false)
                return Array.Empty<CheckpointInfoDto>();

            var entries = Directory.GetDirectories(path).Select(folder => ReadInfo(Path.GetFileName(folder)))
                .OrderByDescending(info => info.Number).ToArray();

            if (entries.Select(info => info.Number).Distinct().Count() != entries.Length)
                throw new InvalidDataException(
                    "Checkpoint numbers are duplicated.");
            return Array.AsReadOnly(entries);
        }

        public byte[] ReadPreview(string folder)
        {
            // A display-only image is not a certificate for the rest of the checkpoint.
            // Executable reads, restoration and new-game creation still verify all files.
            var manifest = Manifest(folder, false);
            var expected = manifest.Element("Files")!.Elements("File").Single(file => (string?)file.Attribute("path") == "snap.png");
            var bytes = Required(new CheckpointTransaction(_root), "checkpoint/" + folder + "/snap.png");
            if (bytes.LongLength != (long)expected.Attribute("bytes")! || ContentIdentity.Hash(bytes) != (string?)expected.Attribute("sha256"))
                throw new InvalidDataException(
                    "Checkpoint snap integrity failed.");

            return bytes;
        }

        public byte[] ReadGame(string folder)
            => GameArchive.Expand(ReadStoredGame(folder));

        // Packaging verifies the bytes on disk, including the checkpoint archive envelope.
        public byte[] ReadStoredGame(string folder)
        {
            var manifest = Manifest(folder, true);
            var expected = manifest.Element("Files")!.Elements("File").Single(file => (string?)file.Attribute("path") == "game.html");
            var bytes = Required(new CheckpointTransaction(_root), "checkpoint/" + folder + "/game.html");
            if (bytes.LongLength != (long)expected.Attribute("bytes")! || ContentIdentity.Hash(bytes) != (string?)expected.Attribute("sha256"))
                throw new InvalidDataException("Checkpoint game integrity failed.");

            return bytes;
        }

        public IReadOnlyList<GameRecordDto> ReadRecords(string folder)
        {
            Manifest(folder, true);
            var transaction = new CheckpointTransaction(_root);
            var game = ContainerCodec.Read(Encoding.UTF8.GetString(Required(transaction, "checkpoint/" + folder + "/game.html")));
            var result = AuthoredDocumentStore.List(game).ToList();
            foreach (var kind in new[] { "user" })
            {
                var path = transaction.PathFor("checkpoint/" + folder + "/" + kind);
                if (Directory.Exists(path) == false)
                    continue;
                foreach (var file in Directory.GetFiles(path, "*.json"))
                {
                    var bytes = Required(transaction, "checkpoint/" + folder + "/" + kind + "/" + Path.GetFileName(file));
                    result.Add(PrivateRecordStore.Parse(kind, Path.GetFileNameWithoutExtension(file), bytes));
                }
            }
            return result.AsReadOnly();
        }

        public Task<WorkspaceMutationResultDto> CreateGameAsync(string folder, string name, IProgress<string>? progress = null, CancellationToken cancellation = default)
        {
            ValidateFolder(folder);
            ProjectNamePolicy.Validate(name);

            return Task.Run(async () =>
            {
                using var lease = Lock(cancellation);
                progress?.Report("Preparing checkpoint…");
                var manifest = Manifest(folder, true);
                var transaction = new CheckpointTransaction(_root);
                var prefix = "checkpoint/" + folder + "/";
                var game = Required(transaction, prefix + "game.html");
                var expectedGame = manifest.Element("Files")!.Elements("File").Single(file => (string?)file.Attribute("path") == "game.html");
                if (game.LongLength != (long)expectedGame.Attribute("bytes")! || ContentIdentity.Hash(game) != (string?)expectedGame.Attribute("sha256"))
                    throw new IOException(
                        "The selected checkpoint changed. Open it again.");
                VerifySavedHistory(transaction, folder, manifest, game);
                var files = new List<ProjectSeedFileDto>();
                foreach (var file in manifest.Element("Files")!.Elements("File"))
                {
                    var path = (string)file.Attribute("path")!;
                    if (path == "snap.png" || path.StartsWith("user/", StringComparison.Ordinal))
                        files.Add(new ProjectSeedFileDto(prefix + path, path, (string)file.Attribute("sha256")!, (long)file.Attribute("bytes")!));
                }
                var resources = transaction.PathFor("resource");
                if (Directory.Exists(resources))
                {
                    progress?.Report("Preparing resources…");
                    foreach (var path in EnumerateFiles(transaction, "resource"))
                    {
                        cancellation.ThrowIfCancellationRequested();
                        var source = transaction.PathFor(path);

                        var hash = AtomicFileIO.Hash(source, (int)ResourceLibraryStore.MaximumFileBytes, cancellation)
                            ?? throw new IOException("A resource disappeared while preparing the new game.");

                        files.Add(new ProjectSeedFileDto(path, path, hash, new FileInfo(source).Length));
                    }
                }
                var workspace = Path.GetDirectoryName(Path.GetDirectoryName(_root)!)!;
                var seed = new ProjectCreationSeed(_root, workspace, files, progress);
                var provisioner = new ProjectProvisioner(new FileWorkspaceStorage(workspace), new EngineIdentitySource());

                return await provisioner.CreateAsync(name, game, cancellation, seed).ConfigureAwait(false);
            }, cancellation);
        }

        public bool CanCreate()
        {
            var latest = List().FirstOrDefault();
            if (latest == null)
                return true;
            var transaction = new CheckpointTransaction(_root);
            if (Identity(CurrentPayload(transaction)) != latest.StateHash)
                return true;

            return MatchesLatestHistory(transaction, latest, HistoryFiles(transaction, false)) == false;
        }

        // The normal open path compares its existing History overview with the opened bytes.
        // Background scans need the cursor only. Reconstruction is reserved for a selected row.
        public Task<GameRecoveryDto> InspectGameAsync(bool review, CancellationToken cancellation = default)
            => Task.Run(() =>
            {
                try
                {
                    var transaction = new CheckpointTransaction(_root);
                    if (File.Exists(transaction.PathFor(".checkpoint-operation/transaction.xml")))
                        Recover();

                    var storage = new FileProjectStorage(_root);
                    var mutation = storage.AcquireMutationAsync(cancellation).GetAwaiter().GetResult();
                    using var lease = new CheckpointLease(mutation);
                    var recovery = new GameRecoveryOperation(_root, storage, mutation);

                    return recovery.Inspect(review, cancellation);
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException or InvalidOperationException)
                {
                    return new GameRecoveryDto(_root, GameRecoveryKindEnum.Unavailable);
                }
            }, cancellation);

        public Task ResolveGameAsync(GameRecoveryDto decision, bool adopt, CancellationToken cancellation = default)
        {
            if (decision == null)
                throw new ArgumentNullException(nameof(decision));
            if (decision.Root != _root || decision.CanRestore == false || (adopt && decision.CanAdopt == false))
                throw new InvalidOperationException("Review the game again before continuing.");

            return Task.Run(async () =>
            {
                var directory = new DirectoryInfo(_root);
                var workspace = new FileWorkspaceStorage(directory.Parent!.Parent!.FullName);
                var lease = await workspace.AcquireProjectLeaseAsync(directory.Name, true, cancellation).ConfigureAwait(false);

                try
                {
                    var storage = new FileProjectStorage(_root);
                    var mutation = storage.AcquireMutationAsync(cancellation).GetAwaiter().GetResult();
                    using var hold = new CheckpointLease(mutation);
                    var recovery = new GameRecoveryOperation(_root, storage, mutation);

                    recovery.Resolve(decision, adopt, _write, cancellation);
                }
                finally
                {
                    lease.Dispose();
                    await lease.Completion.ConfigureAwait(false);
                }
            }, cancellation);
        }

        public string Recover()
        {
            string? name;
            using (var lease = Lock())
            {
                var transaction = new CheckpointTransaction(_root, _write);
                name = transaction.Recover();
                Directory.CreateDirectory(transaction.PathFor("checkpoint"));
            }

            if (name != null)
            {
                Rename(name);
                using var lease = Lock();
                new CheckpointTransaction(_root, _write).Complete();
                RemoveEmptyCheckpointDirectories();
            }
            RemoveEmptyCheckpointDirectories();
            return Path.GetFileName(_root);
        }

        public CheckpointInfoDto Create(string tag, string description, byte[] screenshot, string expectedState)
        {
            if (tag != "alpha" && tag != "beta" && tag != "release")
                throw new ArgumentException(
                    "Choose Alpha, Beta or Release.", nameof(tag));
            if (string.IsNullOrWhiteSpace(description) || description.Length > 8000)
                throw new ArgumentException(
                    "Enter a checkpoint description (up to 8,000 characters).", nameof(description));
            if (screenshot == null)
                throw new ArgumentNullException(nameof(screenshot));
            if (screenshot.Length < 8 || screenshot.Length > ProjectPreviewStore.MaximumBytes)
                throw new InvalidDataException(
                    "A fresh PNG preview is required.");
            var preview = screenshot.ToArray();
            if (preview.Take(8).SequenceEqual(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }) == false)
                throw new InvalidDataException(
                    "A fresh PNG preview is required.");

            using var lease = Lock();
            using var operation = _diagnostics.Begin("checkpoint-create");
            var transaction = new CheckpointTransaction(_root, _write, operation);
            using var capture = operation.StartStage("capture-state");
            Ready(transaction);
            var payload = CurrentPayload(transaction);
            if (Identity(payload) != expectedState)
                throw new IOException(
                    "The game or its saves changed after the preview. Capture the checkpoint again.");
            capture.Complete();
            using var verify = operation.StartStage("verify-history");
            var history = VerifyHistory(transaction, payload["game.html"]);
            verify.Complete();
            using var prepare = operation.StartStage("prepare-checkpoint");
            var entries = List();
            var previous = entries.FirstOrDefault();
            if (previous != null && previous.StateHash == expectedState && MatchesLatestHistory(transaction, previous, history))
                throw new InvalidOperationException(
                    "The game is identical to the latest checkpoint.");

            var number = checked(entries.Select(info => long.Parse(info.Folder.Split('-')[0], CultureInfo.InvariantCulture))
                .DefaultIfEmpty(0).Max() + 1);

            var name = Path.GetFileName(_root);
            var folder = number.ToString(CultureInfo.InvariantCulture) + "-checkpoint-" + tag + "-" + name;
            ValidateFolder(folder);
            var now = DateTimeOffset.UtcNow;
            var changes = new Dictionary<string, byte[]?>(StringComparer.Ordinal);
            var captured = new Dictionary<string, byte[]>(payload, StringComparer.Ordinal) { ["snap.png"] = preview };

            var xml = new XElement("Checkpoint", new XAttribute("version", 2), new XAttribute("number", number),
                new XAttribute("highWater", number), new XAttribute("gameName", name), new XAttribute("tag", tag),
                new XAttribute("createdAt", now.ToString("O")), new XAttribute("modifiedAt", now.ToString("O")),
                new XAttribute("stateHash", expectedState), new XElement("Description", description.Trim()), Receipts());

            var creationDocument = transaction.Read("studio/studio-state.xml");
            if (creationDocument != null)
            {
                var studio = CheckpointTransaction.Xml(creationDocument);
                var creation = ProjectCreationDto.Read(studio.Element("Creation"));
                if (creation != null)
                {
                    xml.Add(creation.ToXml());

                    var created = creation.BaselineCreated || history.Values.Any(bytes =>
                        HistoryXml.ReadMetadata(new MemoryStream(bytes, false)).Kind == "regular");

                    studio.Element("Creation")!.ReplaceWith(new ProjectCreationDto(creation.Origin, creation.StartingPointResourceId, created).ToXml());
                    changes["studio/studio-state.xml"] = CheckpointTransaction.FormattedBytes(studio);
                }
            }

            captured["game.html"] = GameArchive.Pack(payload["game.html"]);
            captured.Add("state/base.html", Required(transaction, "state/base.html"));
            foreach (var file in history)
                captured.Add(file.Key, file.Value);

            Inventory(xml, captured);
            foreach (var file in captured)
                changes.Add("checkpoint/" + folder + "/" + file.Key, file.Value);
            changes.Add("checkpoint/" + folder + "/checkpoint.xml", ManifestBytes(xml));
            foreach (var file in HistoryFiles(transaction, true))
                changes[file.Key] = null;
            changes["state/base.html"] = captured["game.html"];
            changes["snap.png"] = preview;
            prepare.Complete();
            transaction.Publish(changes, name, ContentIdentity.Hash(payload["game.html"]));
            using var cleanup = operation.StartStage("cleanup");
            transaction.Complete();
            RemoveEmptyCheckpointDirectories();
            var result = ReadInfo(folder);
            cleanup.Complete();
            operation.Finish("completed");

            return result;
        }

        public string CaptureIdentity()
            => Identity(CurrentPayload(new CheckpointTransaction(_root)));

        public string Restore(string folder)
        {
            string targetName;
            using (var lease = Lock())
            {
                var transaction = new CheckpointTransaction(_root, _write);
                Ready(transaction);
                var selected = ReadInfo(folder);
                var xml = Manifest(folder, true);
                targetName = selected.GameName;
                var target = Path.Combine(Path.GetDirectoryName(_root)!, targetName);
                if (string.Equals(target, _root, StringComparison.OrdinalIgnoreCase) == false && Directory.Exists(target))
                    throw new IOException(
                        "Another project already uses the checkpoint's game name: " + targetName);
                var changes = new Dictionary<string, byte[]?>(StringComparer.Ordinal);
                var currentPayload = CurrentPayload(transaction);
                foreach (var file in currentPayload)
                    changes[file.Key] = null;
                foreach (var file in HistoryFiles(transaction, true))
                    changes[file.Key] = null;
                foreach (var kind in new[] { "user" })
                {
                    var path = transaction.PathFor(kind);
                    if (Directory.Exists(path))
                        foreach (var backup in Directory.GetFiles(path, "*.json.bak"))
                            changes[kind + "/" + Path.GetFileName(backup)] = null;
                }
                foreach (var file in Files(xml).Where(path => path == "game.html" || path == "snap.png" || path.StartsWith("user/", StringComparison.Ordinal)))
                    changes[file] = Required(transaction, "checkpoint/" + folder + "/" + file);
                var game = changes["game.html"]!;
                VerifySavedHistory(transaction, folder, xml, game);
                changes["game.html"] = GameArchive.Expand(game);
                if (ContainerCodec.Read(Encoding.UTF8.GetString(game)).GameUid
                    != ContainerCodec.Read(Encoding.UTF8.GetString(currentPayload["game.html"])).GameUid)
                    throw new InvalidDataException("The checkpoint belongs to a different game.");
                changes["state/base.html"] = Required(transaction, "checkpoint/" + folder + "/state/base.html");
                foreach (var file in Files(xml).Where(path => path.StartsWith("state/applied/", StringComparison.Ordinal)))
                    changes[file] = Required(transaction, "checkpoint/" + folder + "/" + file);

                var currentMetadata = new StudioMetadataStore(new FileProjectStorage(_root)).ReadSnapshotAsync().GetAwaiter().GetResult();
                var metadata = transaction.Read("studio/studio-state.xml");
                {
                    var document = metadata == null
                        ? new XElement("StudioState", new XAttribute("version", 1), new XElement("Preferences"),
                            new XElement("Listeners", currentMetadata.Bindings.Select(binding => new XElement("Agent",
                                new XAttribute("id", binding.Key), new XAttribute("uid", binding.Value)))))
                        : CheckpointTransaction.Xml(metadata);

                    var listeners = document.Element("Listeners")
                        ?? new XElement("Listeners");

                    if (listeners.Parent == null)
                        document.Add(listeners);
                    listeners.Elements("Applied").Remove();
                    listeners.Add(xml.Element("Receipts")!.Elements().Select(element => new XElement(element)));
                    document.Elements("Creation").Remove();
                    var creation = ProjectCreationDto.Read(xml.Element("Creation"));
                    if (creation != null)
                        document.Add(creation.ToXml());
                    changes["studio/studio-state.xml"] = CheckpointTransaction.FormattedBytes(document);
                }
                var entries = List();

                foreach (var newer in entries.Where(info => info.Number > selected.Number))
                {
                    foreach (var file in Files(Manifest(newer.Folder, true)))
                        changes["checkpoint/" + newer.Folder + "/" + file] = null;
                    changes["checkpoint/" + newer.Folder + "/checkpoint.xml"] = null;
                }
                transaction.Publish(changes, targetName, ContentIdentity.Hash(currentPayload["game.html"]));
            }
            Rename(targetName);
            using (var lease = Lock())
            {
                new CheckpointTransaction(_root).Complete();
                RemoveEmptyCheckpointDirectories();
            }
            return Path.GetFileName(_root);
        }

        internal static void ValidateFolder(string folder)
        {
            if (folder == null)
                throw new ArgumentNullException(nameof(folder));
            var match = System.Text.RegularExpressions.Regex.Match(folder, "^([1-9][0-9]*)-checkpoint-(alpha|beta|release)-(.+)$");
            if (match.Success == false || long.TryParse(match.Groups[1].Value, out _) == false)
                throw new ArgumentException(
                    "Invalid checkpoint folder name.", nameof(folder));
            ProjectNamePolicy.Validate(match.Groups[3].Value);
        }

        private static void VerifySavedHistory(CheckpointTransaction transaction, string folder, XElement manifest, byte[] game)
        {
            var prefix = "checkpoint/" + folder + "/";

            var files = Files(manifest).Where(path => path.StartsWith("state/applied/", StringComparison.Ordinal))
                .ToDictionary(path => path, path => Required(transaction, prefix + path), StringComparer.Ordinal);

            VerifyChain(GameArchive.Expand(Required(transaction, prefix + "state/base.html")), files, GameArchive.Expand(game));
        }

        private void Rename(string name)
        {
            if (Path.GetFileName(_root) == name)
                return;
            var workspace = Path.GetDirectoryName(Path.GetDirectoryName(_root)!)!;
            new ProjectWorkspace(workspace).RenameAsync(Path.GetFileName(_root), name).GetAwaiter().GetResult();
            _root = Path.Combine(Path.GetDirectoryName(_root)!, name);
        }

        private IDisposable Lock(CancellationToken cancellation = default)
        {
            var mutation = new FileProjectStorage(_root).AcquireMutationAsync(cancellation).GetAwaiter().GetResult();
            return new CheckpointLease(mutation);
        }

        private sealed class CheckpointLease : IDisposable
        {
            private readonly IProjectMutation _mutation;

            internal CheckpointLease(IProjectMutation mutation)
            {
                _mutation = mutation
                    ?? throw new ArgumentNullException(nameof(mutation));
            }

            public void Dispose()
            {
                _mutation.Dispose();
                _mutation.Completion.GetAwaiter().GetResult();
            }
        }

        private XElement Manifest(string folder, bool verify)
        {
            ValidateFolder(folder);
            var transaction = new CheckpointTransaction(_root);
            var xml = CheckpointTransaction.Xml(Required(transaction, "checkpoint/" + folder + "/checkpoint.xml"));
            var integrity = (string?)xml.Attribute("integrity");
            xml.Attribute("integrity")?.Remove();
            if (integrity != ContentIdentity.Hash(CheckpointTransaction.Bytes(xml)))
                throw new InvalidDataException(
                    "Checkpoint manifest integrity check failed.");
            if (xml.Name != "Checkpoint" || (string?)xml.Attribute("version") != "2")
                throw new InvalidDataException(
                    "Unsupported checkpoint manifest.");
            if (xml.Elements("Creation").Count() > 1)
                throw new InvalidDataException(
                    "Duplicate checkpoint creation metadata.");
            ProjectCreationDto.Read(xml.Element("Creation"));
            if (System.Text.RegularExpressions.Regex.IsMatch((string?)xml.Attribute("stateHash")
                ?? "", "^[0-9a-f]{64}$") == false
                || DateTimeOffset.TryParse((string?)xml.Attribute("createdAt"), CultureInfo.InvariantCulture, DateTimeStyles.None, out _) == false
                || DateTimeOffset.TryParse((string?)xml.Attribute("modifiedAt"), CultureInfo.InvariantCulture, DateTimeStyles.None, out _) == false)
                throw new InvalidDataException(
                    "Invalid checkpoint identity or timestamps.");
            var number = (long?)xml.Attribute("number");
            var highWater = (long?)xml.Attribute("highWater");
            if (number == null || number <= 0 || highWater == null || highWater < number
                || string.IsNullOrWhiteSpace(xml.Element("Description")?.Value)
                || xml.Element("Description")!.Value.Length > 8000)
                throw new InvalidDataException(
                    "Invalid checkpoint metadata.");
            ProjectNamePolicy.Validate((string?)xml.Attribute("gameName")
                ?? "");
            if (xml.Element("Receipts") == null || xml.Element("Receipts")!.Elements().Any(item => item.Name != "Applied"
                || System.Text.RegularExpressions.Regex.IsMatch((string?)item.Attribute("sha256")
                    ?? "", "^[0-9a-f]{64}$") == false))
                throw new InvalidDataException(
                    "Checkpoint replay receipts are invalid.");
            var expected = (long)xml.Attribute("number")! + "-checkpoint-" + (string)xml.Attribute("tag")! + "-" + (string)xml.Attribute("gameName")!;
            if (expected != folder)
                throw new InvalidDataException(
                    "Checkpoint name and manifest disagree.");
            var inventory = Files(xml).ToArray();
            if (inventory.Contains("game.html") == false || inventory.Contains("state/base.html") == false || inventory.Contains("snap.png") == false)
                throw new InvalidDataException(
                    "Checkpoint is missing its game, HTML baseline or snap.");
            foreach (var path in inventory)
                CheckpointTransaction.Allowed("checkpoint/" + folder + "/" + path);

            if (inventory.Distinct(StringComparer.OrdinalIgnoreCase).Count() != inventory.Length)
                throw new InvalidDataException(
                    "Checkpoint manifest contains duplicate files.");
            if (verify)
            {
                var actual = EnumerateFiles(transaction, "checkpoint/" + folder)
                    .Take(10001).Select(path => path.Substring(("checkpoint/" + folder + "/").Length))
                    .Where(path => path != "checkpoint.xml").OrderBy(path => path, StringComparer.Ordinal).ToArray();

                if (actual.SequenceEqual(inventory.OrderBy(path => path, StringComparer.Ordinal)) == false)
                    throw new InvalidDataException(
                        "Checkpoint contains unexpected or missing files.");
                foreach (var file in xml.Element("Files")!.Elements("File"))
                {
                    var bytes = Required(transaction, "checkpoint/" + folder + "/" + (string)file.Attribute("path")!);
                    if (bytes.LongLength != (long)file.Attribute("bytes")! || ContentIdentity.Hash(bytes) != (string?)file.Attribute("sha256"))
                        throw new InvalidDataException(
                            "Checkpoint integrity failed: " + (string?)file.Attribute("path"));
                }
            }
            return xml;
        }

        private static IEnumerable<string> EnumerateFiles(CheckpointTransaction transaction, string relative)
        {
            var path = transaction.PathFor(relative);
            foreach (var item in Directory.GetFileSystemEntries(path))
            {
                var child = relative + "/" + Path.GetFileName(item);
                transaction.PathFor(child);
                if (Directory.Exists(item))
                {
                    foreach (var file in EnumerateFiles(transaction, child))
                        yield return file;
                }
                else
                    yield return child;
            }
        }

        private CheckpointInfoDto ReadInfo(string folder)
        {
            var xml = Manifest(folder, false);
            return new CheckpointInfoDto(folder, (long)xml.Attribute("number")!, (string)xml.Attribute("gameName")!,
                (string)xml.Attribute("tag")!, xml.Element("Description")!.Value,
                DateTimeOffset.Parse((string)xml.Attribute("createdAt")!, CultureInfo.InvariantCulture),
                DateTimeOffset.Parse((string)xml.Attribute("modifiedAt")!, CultureInfo.InvariantCulture),
                xml.Element("Files")!.Elements().Sum(file => (long)file.Attribute("bytes")!)
                    + new FileInfo(new CheckpointTransaction(_root).PathFor("checkpoint/" + folder + "/checkpoint.xml")).Length,
                (long)xml.Element("Files")!.Elements("File").Single(file => (string?)file.Attribute("path") == "game.html").Attribute("bytes")!,
                Files(xml).Count(path => path.StartsWith("state/applied/", StringComparison.Ordinal)),
                (string)xml.Attribute("stateHash")!);
        }

        private static IEnumerable<string> Files(XElement xml)
            => xml.Element("Files")!.Elements("File").Select(file => (string)file.Attribute("path")!);

        private static void Inventory(XElement xml, IReadOnlyDictionary<string, byte[]> files)
        {
            xml.Element("Files")?.Remove();
            xml.Add(new XElement("Files", files.OrderBy(file => file.Key, StringComparer.Ordinal).Select(file => new XElement("File",
                new XAttribute("path", file.Key), new XAttribute("bytes", file.Value.LongLength), new XAttribute("sha256", ContentIdentity.Hash(file.Value))))));
        }

        private static Dictionary<string, byte[]> CurrentPayload(CheckpointTransaction transaction)
        {
            var result = new Dictionary<string, byte[]>(StringComparer.Ordinal) { ["game.html"] = Required(transaction, "game.html") };
            foreach (var kind in new[] { "user" })
            {
                var path = transaction.PathFor(kind);
                if (Directory.Exists(path))
                {
                    var files = Directory.GetFiles(path, "*.json");
                    if (files.Length > 256)
                        throw new InvalidDataException(
                            "Too many private records for checkpoint capture.");
                    long total = 0;
                    foreach (var file in files)
                    {
                        RecordValidation.Path(kind, Path.GetFileNameWithoutExtension(file));
                        var relative = kind + "/" + Path.GetFileName(file);
                        var bytes = Required(transaction, relative);
                        PrivateRecordStore.Parse(kind, Path.GetFileNameWithoutExtension(file), bytes);
                        total += bytes.Length;
                        if (total > ContainerCodec.MaximumBytes)
                            throw new InvalidDataException(
                                "Private checkpoint namespace exceeds its size limit.");
                        result.Add(relative, bytes);
                    }
                }
            }
            return result;
        }

        private static string Identity(IReadOnlyDictionary<string, byte[]> files)
            => ContentIdentity.Hash(Encoding.UTF8.GetBytes(string.Join("\n", files.OrderBy(file => file.Key, StringComparer.Ordinal)
                .Select(file => file.Key + ":" + ContentIdentity.Hash(file.Value)))));

        private XElement Receipts()
        {
            var metadata = new StudioMetadataStore(new FileProjectStorage(_root)).ReadSnapshotAsync().GetAwaiter().GetResult();
            return new XElement("Receipts", metadata.AppliedHashes.Select(hash => new XElement("Applied", new XAttribute("sha256", hash))));
        }

        private static byte[] ManifestBytes(XElement xml)
        {
            xml.Attribute("integrity")?.Remove();
            xml.Add(new XAttribute("integrity", ContentIdentity.Hash(CheckpointTransaction.Bytes(xml))));
            return CheckpointTransaction.FormattedBytes(xml);
        }

        private bool MatchesLatestHistory(CheckpointTransaction transaction, CheckpointInfoDto latest,
            IReadOnlyDictionary<string, byte[]> history)
        {
            // A just-captured live period starts empty; restored history can instead match the saved chain exactly.
            if (history.Count == 0)
                return true;

            var manifest = Manifest(latest.Folder, false);

            var saved = manifest.Element("Files")!.Elements("File")
                .Where(file => ((string)file.Attribute("path")!).StartsWith("state/applied/", StringComparison.Ordinal))
                .ToDictionary(file => (string)file.Attribute("path")!, file => (string)file.Attribute("sha256")!, StringComparer.Ordinal);

            if (saved.Count != history.Count || history.Any(file => saved.TryGetValue(file.Key, out var hash) == false || ContentIdentity.Hash(file.Value) != hash))
                return false;

            var baselineHash = (string)manifest.Element("Files")!.Elements("File")
                .Single(file => (string?)file.Attribute("path") == "state/base.html").Attribute("sha256")!;

            return ContentIdentity.Hash(Required(transaction, "state/base.html")) == baselineHash;
        }

        private void RemoveEmptyCheckpointDirectories()
        {
            var transaction = new CheckpointTransaction(_root);
            var root = transaction.PathFor("checkpoint");
            if (Directory.Exists(root) == false)
                return;
            RemoveEmpty(transaction, "checkpoint");
        }

        private static void RemoveEmpty(CheckpointTransaction transaction, string relative)
        {
            var path = transaction.PathFor(relative);
            foreach (var child in Directory.GetDirectories(path))
            {
                var name = relative + "/" + Path.GetFileName(child);
                transaction.PathFor(name);
                RemoveEmpty(transaction, name);
                if (Directory.GetFileSystemEntries(child).Length == 0)
                    Directory.Delete(child, false);
            }
        }
    }
}
