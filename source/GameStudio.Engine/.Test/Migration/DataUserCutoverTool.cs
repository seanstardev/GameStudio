using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using System.Xml.Linq;
using GameStudio.Engine;
using GameStudio.History;

namespace GameStudio.EngineTests
{
    // Explicit offline conversion on disposable copies; never invoked by app startup.
    internal static class DataUserCutoverTool
    {
        internal static async Task RunAsync(string projects, string shell, string evidence)
        {
            if (Path.GetFullPath(projects).Contains("Workspace", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException(
                    "Conversion requires private copies outside the live Workspace.");

            Directory.CreateDirectory(evidence);
            var results = new List<object>();

            foreach (var project in Directory.GetDirectories(projects))
            {
                ConvertState(project, shell, results, Path.GetFileName(project));
                var checkpoints = Path.Combine(project, "checkpoint");

                if (Directory.Exists(checkpoints))
                {
                    foreach (var checkpoint in Directory.GetDirectories(checkpoints))
                    {
                        ConvertState(checkpoint, shell, results,
                            Path.GetFileName(project) + "/checkpoint/" + Path.GetFileName(checkpoint));

                        UpdateManifest(checkpoint);
                    }
                }

                var session = await ProjectSession.OpenAsync(new FileProjectStorage(project));

                try
                {
                    var info = new CheckpointStore(project);
                    info.List();
                }
                finally
                {
                    await session.CloseAsync();
                    session.Dispose();
                }
            }

            File.WriteAllText(Path.Combine(evidence, "chains.json"),
                JsonSerializer.Serialize(results, new JsonSerializerOptions { WriteIndented = true }));
        }

        internal static byte[] ConvertGame(byte[] bytes, string shell)
        {
            var original = ContainerCodec.Read(new UTF8Encoding(false, true).GetString(bytes));
            var catalog = JsonNode.Parse(original.CatalogJson)!.AsObject();
            var entries = catalog["entries"]!.AsArray();

            foreach (var item in entries)
            {
                var entry = item!.AsObject();
                var path = entry["path"]!.GetValue<string>();

                var text = string.Join("\n", entry["lines"]!.AsArray().Select(line => line!.GetValue<string>()));

                var framework = path switch
                {
                    "host/storage.js" => "game-storage-sdk.js",
                    "host/editor-document.js" => "data-document.js",
                    "host/data-document.js" => "data-document.js",
                    "host/authored-data.js" => "authored-data.js",
                    "host/storage-values.js" => "storage-values.js",
                    _ => null
                };

                if (framework != null)
                    text = File.ReadAllText(Path.Combine(shell, framework));
                else if (entry["mediaType"]!.GetValue<string>() != "application/json")
                    text = text.Replace("openEditorDocument", "openDataDocument", StringComparison.Ordinal)
                        .Replace("createEditorManager", "createDataManager", StringComparison.Ordinal)
                        .Replace("editor-document.js", "data-document.js", StringComparison.Ordinal)
                        .Replace("data/editor/", "data/", StringComparison.Ordinal)
                        .Replace("layoutDoc.cancel(", "layoutDoc.discard(", StringComparison.Ordinal)
                        .Replace("layoutDocument.cancel(", "layoutDocument.discard(", StringComparison.Ordinal)
                        .Replace("await editor.cancel(payload=>game.applyEditLayout", "await editor.discard(payload=>game.applyEditLayout", StringComparison.Ordinal)
                        .Replace("layoutNotice='Save failed or was not confirmed; unsaved edits discarded.';",
                            "layoutNotice=error?.code==='timeout'\n"
                            + "   ?'Save confirmation did not arrive. Unsaved edits discarded; the save may have completed.'\n"
                            + "   :'Save failed: '+String(error?.message||error)+'. Unsaved edits discarded.';", StringComparison.Ordinal);

                entry["path"] = path.Replace("data/editor/", "data/", StringComparison.Ordinal)
                    .Replace("host/editor-document.js", "host/data-document.js", StringComparison.Ordinal);

                entry["lines"] = new JsonArray(text.Replace("\r\n", "\n", StringComparison.Ordinal)
                    .Split('\n').Select(line => (JsonNode?)JsonValue.Create(line)).ToArray());
            }

            var converted = ContainerCodec.ReadCatalog(catalog.ToJsonString());

            foreach (var entry in original.Resources.Where(entry => entry.MediaType == "application/json"))
            {
                var path = entry.Path.Replace("data/editor/", "data/", StringComparison.Ordinal);
                var after = converted.Resources.Single(item => item.Path == path);
                if (after.Uid != entry.Uid || JsonNode.DeepEquals(JsonNode.Parse(entry.Text), JsonNode.Parse(after.Text)) == false)
                    throw new InvalidDataException(
                        "Authored JSON identity or values changed: " + path);
            }

            return Encoding.UTF8.GetBytes(ContainerCodec.Write(converted));
        }

        private static void ConvertState(string folder, string shell, List<object> results, string relative)
        {
            if (Directory.Exists(Path.Combine(folder, "state", "pending"))
                && Directory.EnumerateFiles(Path.Combine(folder, "state", "pending")).Any())
                throw new InvalidDataException(
                    "Pending updates require review before conversion: " + relative);

            var old = File.ReadAllBytes(Path.Combine(folder, "state", "base.html"));
            var converted = ConvertGame(old, shell);
            File.WriteAllBytes(Path.Combine(folder, "state", "base.html"), converted);
            var rows = new List<object>();
            string? parent = null;
            var current = converted;

            foreach (var kind in new[] { "applied", "redo" })
            {
                var directory = Path.Combine(folder, "state", kind);

                var remaining = Directory.Exists(directory)
                    ? Directory.GetFiles(directory, "*.xml").Select(file => (File: file, Change: Read(file))).ToList()
                    : new List<(string File, HistoryChangeDto Change)>();

                while (remaining.Count != 0)
                {
                    var candidate = remaining.Single(row => row.Change.Metadata.ParentId == parent);
                    var change = candidate.Change;
                    var metadata = change.Metadata;
                    var after = change.RedoGame(old);
                    if (change.UndoGame(after).SequenceEqual(old) == false)
                        throw new InvalidDataException(
                            "Original inverse does not restore the original image.");

                    var newAfter = ConvertGame(after, shell);

                    var operations = metadata.Operations.Select(item => new HistoryOperationDto(item.Operation,
                        item.Path.Replace("data/editor/", "data/", StringComparison.Ordinal)
                            .Replace("host/editor-document.js", "host/data-document.js", StringComparison.Ordinal),
                        item.Description, item.Uid));

                    var kindName = metadata.Kind == "editor"
                        ? "data"
                        : metadata.Kind;

                    var updated = new HistoryMetadataDto(metadata.Id, metadata.GameId, metadata.ParentId,
                        metadata.Summary, kindName,
                        metadata.SourceFormat, metadata.CreatedAt, metadata.CapturedAt,
                        ImageIdentityDto.From(converted), ImageIdentityDto.From(newAfter), operations,
                        metadata.Agent, metadata.DocumentKey, metadata.SourceFormatVersion,
                        metadata.State, metadata.UndoneAt, metadata.RedoneAt);

                    if (metadata.CheckpointId != null)
                        updated = updated.WithCheckpointId(metadata.CheckpointId);

                    var rebuilt = HistoryChangeDto.Create(updated, change.CopyOriginalPatch(), converted, newAfter);
                    rebuilt = new HistoryChangeDto(updated, rebuilt.CopyOriginalPatch(), rebuilt.Undo, rebuilt.Redo, change.CopyLegacyExtras());
                    File.WriteAllBytes(candidate.File, HistoryXml.Write(rebuilt));

                    var verified = Read(candidate.File);
                    if (verified.RedoGame(converted).SequenceEqual(newAfter) == false
                        || verified.UndoGame(newAfter).SequenceEqual(converted) == false
                        || verified.CopyOriginalPatch().SequenceEqual(change.CopyOriginalPatch()) == false)
                        throw new InvalidDataException(
                            "Converted directional delta or original patch is not exact.");

                    rows.Add(new { Id = metadata.Id, Before = ContentIdentity.Hash(converted), After = ContentIdentity.Hash(newAfter), XmlSha256 = ContentIdentity.Hash(File.ReadAllBytes(candidate.File)), PatchSha256 = ContentIdentity.Hash(change.CopyOriginalPatch()) });
                    remaining.Remove(candidate);
                    parent = metadata.Id;
                    old = after;
                    converted = newAfter;
                }

                if (kind == "applied")
                    current = converted;
            }

            var game = ConvertGame(File.ReadAllBytes(Path.Combine(folder, "game.html")), shell);
            if (current.SequenceEqual(game) == false)
                throw new InvalidDataException(
                    "Converted chain does not reproduce the exact current game: " + relative);

            File.WriteAllBytes(Path.Combine(folder, "game.html"), game);
            ConvertPrivate(folder);
            results.Add(new { Path = relative, BaseSha256 = ContentIdentity.Hash(File.ReadAllBytes(Path.Combine(folder, "state/base.html"))), GameSha256 = ContentIdentity.Hash(game), Rows = rows });
            Console.WriteLine(relative + ": converted and verified " + rows.Count + " exact history edges.");
        }

        private static void ConvertPrivate(string folder)
        {
            var old = Path.Combine(folder, "storage");
            if (Directory.Exists(old) == false)
                return;

            var settings = Path.Combine(old, "settings");
            if (Directory.Exists(settings) && Directory.EnumerateFileSystemEntries(settings).Any())
                throw new InvalidDataException(
                    "Private settings require a decision before conversion: " + settings);

            var user = Path.Combine(old, "user");
            if (Directory.Exists(user))
            {
                foreach (var file in Directory.GetFiles(user))
                {
                    var destination = Path.Combine(folder, "user", Path.GetFileName(file));
                    ProjectResourcePolicy.ValidateFile("user/" + Path.GetFileName(file));
                    Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                    File.Move(file, destination);
                }

                Directory.Delete(user);
            }

            if (Directory.Exists(settings))
                Directory.Delete(settings);

            Directory.Delete(old);
        }

        private static void UpdateManifest(string folder)
        {
            var path = Path.Combine(folder, "checkpoint.xml");
            var xml = XElement.Load(path);
            xml.Attribute("integrity")?.Remove();

            var files = Directory.GetFiles(folder, "*", SearchOption.AllDirectories)
                .Where(file => file != path).ToDictionary(file => Path.GetRelativePath(folder, file).Replace('\\', '/'), File.ReadAllBytes);

            xml.SetAttributeValue("stateHash", ContentIdentity.Hash(Encoding.UTF8.GetBytes(string.Join("\n", files
                .Where(file => file.Key == "game.html" || file.Key.StartsWith("user/", StringComparison.Ordinal))
                .OrderBy(file => file.Key, StringComparer.Ordinal).Select(file => file.Key + ":" + ContentIdentity.Hash(file.Value))))));
            xml.Element("Files")!.ReplaceWith(new XElement("Files", files.OrderBy(file => file.Key, StringComparer.Ordinal)
                .Select(file => new XElement("File", new XAttribute("path", file.Key), new XAttribute("bytes", file.Value.Length), new XAttribute("sha256", ContentIdentity.Hash(file.Value))))));
            xml.SetAttributeValue("integrity", ContentIdentity.Hash(Encoding.UTF8.GetBytes(xml.ToString(SaveOptions.DisableFormatting))));
            File.WriteAllText(path, xml.ToString() + "\n", new UTF8Encoding(false));
        }

        private static HistoryChangeDto Read(string path)
        {
            using var stream = File.OpenRead(path);

            return HistoryXml.Read(stream);
        }

    }
}
