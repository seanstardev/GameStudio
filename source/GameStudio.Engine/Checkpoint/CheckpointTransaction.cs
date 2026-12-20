using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace GameStudio.Engine
{
    // Only the admitted target files are replaced. Excluded workspace material is never staged.
    /// <summary>Records the filesystem work needed to finish or recover a checkpoint operation after interruption.</summary>
    internal sealed class CheckpointTransaction
    {
        private readonly string _root;
        private readonly Action<string>? _write;
        private readonly OperationScope? _operation;
        internal const string DirectoryName = ".checkpoint-operation";

        internal CheckpointTransaction(string root, Action<string>? write = null, OperationScope? operation = null)
        {
            _root = Path.GetFullPath(root
                ?? throw new ArgumentNullException(nameof(root)));

            _write = write;
            _operation = operation;
            PathFor("game.html");
        }

        internal string PathFor(string relative)
        {
            if (string.IsNullOrWhiteSpace(relative) || relative.IndexOf('\\') >= 0 || Path.IsPathRooted(relative)
                || relative.Split('/').Any(part => part.Length == 0 || part == "." || part == ".."))
                throw new UnauthorizedAccessException(
                    "Invalid checkpoint path.");

            var path = Path.GetFullPath(Path.Combine(_root, relative.Replace('/', Path.DirectorySeparatorChar)));
            if (path.StartsWith(_root.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) == false)
                throw new UnauthorizedAccessException(
                    "Checkpoint path escaped its project.");

            AtomicFileIO.Check(_root, path);

            return path;
        }

        internal byte[]? Read(string relative)
        {
            var path = PathFor(relative);
            if (File.Exists(path) == false)
                return null;
            if (new FileInfo(path).Length > 224L * 1024 * 1024)
                throw new InvalidDataException(
                    "Checkpoint file exceeds its size limit.");

            return File.ReadAllBytes(path);
        }

        internal static XElement Xml(byte[] bytes)
        {
            if (bytes.Length > 8 * 1024 * 1024)
                throw new InvalidDataException(
                    "Checkpoint manifest exceeds its size limit.");

            using var input = new MemoryStream(bytes, false);

            using var reader = XmlReader.Create(input, new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, IgnoreWhitespace = true, MaxCharactersInDocument = 8 * 1024 * 1024
            });

            return XElement.Load(reader);
        }

        // Compact canonical bytes are retained for existing integrity fingerprints.
        internal static byte[] Bytes(XElement xml)
            => Encoding.UTF8.GetBytes(xml.ToString(SaveOptions.DisableFormatting));

        internal static byte[] FormattedBytes(XElement xml)
            => Encoding.UTF8.GetBytes(xml.ToString());

        internal void Publish(IReadOnlyDictionary<string, byte[]?> files, string gameName, string expectedGameSha256, Action? beforeAdmission = null)
        {
            var marker = DirectoryName + "/transaction.xml";
            if (Read(marker) != null)
                throw new InvalidOperationException(
                    "Recover the pending checkpoint operation first.");

            var game = Read("game.html");
            if ((game == null
                ? "absent"
                : ContentIdentity.Hash(game)) != expectedGameSha256)
                throw new InvalidDataException(
                    "The working game changed before checkpoint admission.");

            // A stage with no intent cannot have changed any project payload.
            RemoveStage();

            var plan = new XElement("CheckpointOperation", new XAttribute("version", 2), new XAttribute("gameName", gameName),
                new XAttribute("sourceGameSha256", expectedGameSha256));

            var index = 0;
            using var staging = _operation?.StartStage("stage-files");
            foreach (var file in files.OrderBy(file => file.Key, StringComparer.Ordinal))
            {
                Allowed(file.Key);
                var old = Read(file.Key);

                var entry = new XElement("File", new XAttribute("path", file.Key),
                    new XAttribute("before", old == null
                        ? "absent"
                        : ContentIdentity.Hash(old)),
                    new XAttribute("after", file.Value == null
                        ? "absent"
                        : ContentIdentity.Hash(file.Value)));

                if (file.Value != null)
                {
                    var stage = (++index).ToString(System.Globalization.CultureInfo.InvariantCulture) + ".bin";
                    Durable(DirectoryName + "/" + stage, file.Value);
                    entry.Add(new XAttribute("stage", stage));
                }
                plan.Add(entry);
            }
            staging?.Complete();
            using var admission = _operation?.StartStage("admit-transaction");
            plan.Add(new XAttribute("integrity", ContentIdentity.Hash(Bytes(plan))));
            var intent = FormattedBytes(plan);
            if (intent.Length > 8 * 1024 * 1024)
                throw new InvalidDataException(
                    "Checkpoint transaction exceeds its manifest limit.");
            beforeAdmission?.Invoke();
            VerifyWorkingGame(plan);
            Durable(marker, intent);
            admission?.Complete();
            Recover();
        }

        internal string? Recover()
        {
            var marker = Read(DirectoryName + "/transaction.xml");
            if (marker == null)
            {
                RemoveStage();
                return null;
            }

            var plan = Xml(marker);
            var integrity = (string?)plan.Attribute("integrity");
            plan.Attribute("integrity")?.Remove();
            if (plan.Name != "CheckpointOperation" || (string?)plan.Attribute("version") != "2"
                || integrity != ContentIdentity.Hash(Bytes(plan)))
                throw new InvalidDataException(
                    "Checkpoint recovery manifest is damaged; no state was replaced.");

            var name = (string?)plan.Attribute("gameName")
                ?? "";

            ProjectNamePolicy.Validate(name);
            VerifyWorkingGame(plan);
            var entries = plan.Elements("File").ToArray();
            var targets = new Dictionary<string, byte[]?>(StringComparer.OrdinalIgnoreCase);
            var evidence = new Dictionary<string, XElement>(StringComparer.OrdinalIgnoreCase);
            using var preflight = _operation?.StartStage("verify-recovery-input");
            foreach (var entry in entries)
            {
                var relative = (string?)entry.Attribute("path")
                    ?? "";

                Allowed(relative);
                var after = (string?)entry.Attribute("after");
                byte[]? bytes = null;
                if (after != "absent")
                {
                    var stage = (string?)entry.Attribute("stage")
                        ?? "";

                    if (System.Text.RegularExpressions.Regex.IsMatch(stage, "^[0-9]+[.]bin$") == false)
                        throw new InvalidDataException(
                            "Invalid checkpoint recovery payload.");

                    bytes = Read(DirectoryName + "/" + stage)
                        ?? throw new InvalidDataException(
                            "Checkpoint recovery payload is missing.");

                    if (ContentIdentity.Hash(bytes) != after)
                        throw new InvalidDataException(
                            "Checkpoint recovery payload hash mismatch.");
                }
                targets.Add(relative, bytes);
                evidence.Add(relative, entry);
                var current = Read(relative);

                var hash = current == null
                    ? "absent"
                    : ContentIdentity.Hash(current);

                if (hash != (string?)entry.Attribute("before") && hash != after)
                    throw new InvalidDataException("Checkpoint state changed outside the admitted operation: " + relative);
            }

            preflight?.Complete();
            using var publish = _operation?.StartStage("publish-files");
            // Verify all evidence before publishing even the first target. Delete only after copies.
            foreach (var target in targets.Where(file => file.Value != null))
            {
                if (Read(target.Key) is byte[] existing && ContentIdentity.Hash(existing) == (string?)evidence[target.Key].Attribute("after"))
                    continue;
                var expected = (string)evidence[target.Key].Attribute("before")!;
                Durable(target.Key, target.Value!, expected);
            }
            publish?.Complete();
            using var obsolete = _operation?.StartStage("delete-obsolete-files");
            foreach (var target in targets.Where(file => file.Value == null))
            {
                var path = PathFor(target.Key);
                if (File.Exists(path))
                {
                    _write?.Invoke("before:" + target.Key);
                    var expected = (string)evidence[target.Key].Attribute("before")!;
                    var current = Read(target.Key);
                    if (current != null && ContentIdentity.Hash(current) != expected)
                        throw new IOException("Checkpoint deletion refused changed bytes: " + target.Key);
                    File.Delete(path);
                    _write?.Invoke(target.Key);
                }
            }
            obsolete?.Complete();
            using var verification = _operation?.StartStage("verify-publication");
            foreach (var target in targets)
            {
                var current = Read(target.Key);
                if (target.Value == null
                    ? current != null
                    : current == null || current.SequenceEqual(target.Value) == false)
                    throw new IOException("Checkpoint publication verification failed: " + target.Key);
            }

            VerifyWorkingGame(plan);
            verification?.Complete();

            return name;
        }

        private void VerifyWorkingGame(XElement plan)
        {
            var source = (string?)plan.Attribute("sourceGameSha256");
            var result = (string?)plan.Elements("File").SingleOrDefault(file => (string?)file.Attribute("path") == "game.html")?.Attribute("after");
            var game = Read("game.html");

            var actual = game == null
                ? "absent"
                : ContentIdentity.Hash(game);

            if (actual != source && actual != result)
                throw new InvalidDataException(
                    "The working game changed outside the admitted checkpoint operation; its bytes were preserved.");
        }

        internal void Complete()
        {
            var marker = PathFor(DirectoryName + "/transaction.xml");
            if (File.Exists(marker))
                File.Delete(marker);
            RemoveStage();
        }

        private void RemoveStage()
        {
            var path = PathFor(DirectoryName);
            if (System.IO.Directory.Exists(path) == false)
                return;
            foreach (var file in System.IO.Directory.GetFiles(path))
            {
                var relative = DirectoryName + "/" + Path.GetFileName(file);
                PathFor(relative);
                if (Path.GetFileName(file) == "transaction.xml")
                    throw new InvalidOperationException(
                        "Pending checkpoint evidence cannot be removed before completion.");
                if (Path.GetFileName(file) != "transaction.xml.tmp"
                    && System.Text.RegularExpressions.Regex.IsMatch(Path.GetFileName(file), "^[0-9]+[.]bin(?:[.]tmp)?$") == false)
                    throw new InvalidDataException(
                        "Unexpected checkpoint staging content.");
                File.Delete(file);
            }
            System.IO.Directory.Delete(path, false);
        }

        private void Durable(string relative, byte[] bytes, string? expected = null)
        {
            var path = PathFor(relative);
            _write?.Invoke("before:" + relative);
            if (expected != null)
            {
                var current = Read(relative);

                var hash = current == null
                    ? "absent"
                    : ContentIdentity.Hash(current);

                if (hash != expected && hash != ContentIdentity.Hash(bytes))
                    throw new IOException("Checkpoint replacement refused changed bytes: " + relative);
            }
            System.IO.Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var temporary = path + ".tmp";
            PathFor(relative + ".tmp");
            using (var output = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                output.Write(bytes, 0, bytes.Length);
                output.Flush(true);
            }
            if (File.Exists(path))
                File.Replace(temporary, path, null);
            else
                File.Move(temporary, path);
            _write?.Invoke(relative);
        }

        internal static void Allowed(string path)
        {
            if (path == "game.html" || path == "snap.png" || path == "state/base.html" || path == "studio/studio-state.xml")
                return;
            if (System.Text.RegularExpressions.Regex.IsMatch(path, "^state/(?:applied|redo)/[A-Za-z0-9_-]+[.]xml$"))
                return;
            if (System.Text.RegularExpressions.Regex.IsMatch(path, "^user/[a-z0-9_-]+[.]json(?:[.]bak)?$"))
                return;
            if (path.StartsWith("checkpoint/", StringComparison.Ordinal))
            {
                var parts = path.Split('/');
                if (parts.Length >= 3)
                {
                    CheckpointStore.ValidateFolder(parts[1]);
                    var item = string.Join("/", parts.Skip(2));
                    if (item == "checkpoint.xml" || item == "game.html" || item == "snap.png" || item == "state/base.html"
                        || System.Text.RegularExpressions.Regex.IsMatch(item, "^state/applied/[A-Za-z0-9_-]+[.]xml$")
                        || System.Text.RegularExpressions.Regex.IsMatch(item, "^user/[a-z0-9_-]+[.]json$"))
                        return;
                }
            }
            throw new UnauthorizedAccessException("Operation cannot replace unrelated project material: " + path);
        }
    }
}
