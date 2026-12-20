using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using GameStudio.Content;
using GameStudio.Engine;

namespace GameStudio.App
{
    internal static class CreationPacketChecks
    {
        internal static void Run(string root)
        {
            var supplied = Path.Combine(NativeProjectFixture.Checkout, "source", "GameStudio.Content", "Data");
            foreach (var file in Directory.EnumerateFiles(Path.Combine(supplied, "Agent"), "*", SearchOption.AllDirectories))
            {
                var destination = Path.Combine(root, "Data", Path.GetRelativePath(supplied, file));
                Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                File.Copy(file, destination, true);
            }
            var template = File.ReadAllBytes(Path.Combine(supplied, "Template", "game-template.html"));
            var reference = File.ReadAllText(Path.Combine(supplied, "Agent", "agent-reference.txt"));
            var export = SourceExport.PrepareAsync(template, reference).GetAwaiter().GetResult();
            var workspace = Path.Combine(root, "Workspace");
            Directory.CreateDirectory(workspace);
            var library = new ResourceLibraryStore(workspace);
            var prototype = Encoding.UTF8.GetBytes("<!doctype html><title>Actual prototype</title><p>Keep {{TASK}} literally.</p>");
            var imported = library.ImportHtmlAsync("prototype.html", prototype).GetAwaiter().GetResult();
            var creation = new ProjectCreationStore(workspace);
            creation.CreateAsync("Blank", template).GetAwaiter().GetResult();
            creation.CreateAsync("Single", template, imported).GetAwaiter().GetResult();
            var global = library.SaveAsync(imported, "Bundle", null, CancellationToken.None).GetAwaiter().GetResult();
            File.WriteAllBytes(Path.Combine(global.Directory, "asset.bin"), new byte[] { 0, 255, 9 });
            var metadataPath = Path.Combine(global.Directory, ".resource.json");
            var resourceMetadata = JsonNode.Parse(File.ReadAllText(metadataPath))!;
            resourceMetadata["files"]!.AsArray().Add("asset.bin");
            File.WriteAllText(metadataPath, resourceMetadata.ToJsonString());
            global = library.ListAsync("", CancellationToken.None).GetAwaiter().GetResult().Single();
            creation.CreateAsync("Bundle", template, global).GetAwaiter().GetResult();
            using var transfer = new ProjectTransfer(Path.Combine(root, "packets"), root);
            var png = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+jN1sAAAAASUVORK5CYII=");
            var count = 0;
            var previews = new List<object>();
            foreach (var game in new[] { "Blank", "Single", "Bundle" })
            {
                var context = new StudioMetadataStore(new FileProjectStorage(Path.Combine(workspace, "games", game))).ReadAsync().GetAwaiter().GetResult().Creation!;
                var extras = Array.Empty<string>();
                if (context.StartingPointResourceId != null)
                {
                    var local = library.ListAsync(game, CancellationToken.None).GetAwaiter().GetResult()
                        .Single(resource => resource.Scope == game && resource.Id == context.StartingPointResourceId);

                    var draft = new PromptDraftModel(new PromptLibraryModel());
                    draft.AddResource(local, false);

                    var original = draft.Items;
                    extras = draft.PrepareAsync(original, transfer, null, context.StartingPointResourceId).GetAwaiter().GetResult()!;
                    Check(extras.Length == 0, "Create game does not attach starting-point files twice");
                    var ordinary = draft.PrepareAsync(original, transfer, null).GetAwaiter().GetResult()!;
                    Check(ordinary.SequenceEqual(local.Files.Select(file => file.Path)), "Ordinary requests retain the explicit resource");
                    draft.AddResource(local, true);
                    var scoped = draft.PrepareAsync(draft.Items, transfer, null, context.StartingPointResourceId).GetAwaiter().GetResult()!;
                    Check(scoped.SequenceEqual(ordinary), "A global resource with the same ID remains attachable");
                }

                foreach (var format in new[] { "aider", "v4a", "aider-explicit" })
                    foreach (var screenshot in new[] { false, true })
                    foreach (var multipart in new[] { false, true })
                    {
                        var corpus = export.Attachment(explicitLines: format == "aider-explicit").CopyBytes();

                        var parts = multipart
                            ? export.ProjectAttachments(format == "aider-explicit", 4096)
                            : null;

                        var brief = game == "Blank"
                            ? "Make a racer; keep {{TASK}} literally."
                            : "";

                        var packet = transfer.PrepareForFormat(corpus, screenshot
                            ? png
                            : null, brief, game, "diff-creation-test", format, context, parts, multipart
                                ? 4096
                                : null, extras);

                        var instruction = File.ReadAllText(packet.InstructionFile);
                        Check(packet.Files.All(path => instruction.Contains(Path.GetFileName(path)))
                            && packet.LaunchMessage.Contains(packet.Upload!.SourceLabel(parts?.Count))
                            && packet.Files.Where(path => Path.GetFileName(path).StartsWith("project-", StringComparison.Ordinal) == false)
                                .All(path => packet.LaunchMessage.Contains(Path.GetFileName(path))), "Creation chat and instructions identify the upload");
                        if (multipart == false)
                            previews.Add(new { game, format, screenshot, brief, prototype = Encoding.UTF8.GetString(prototype), packet.LaunchMessage, instruction });
                        Check(packet.LaunchMessage.Contains(game == "Blank"
                            ? "Create a complete playable game"
                            : "Port the supplied starting-point game", StringComparison.Ordinal),
                            "Live creation fragment is composed into chat: " + game + "/" + format);
                        Check(instruction.Contains("{{TASK}}", StringComparison.Ordinal) == (game == "Blank")
                            && instruction.Contains("GAMESTUDIO_DIFF_BEGIN:diff-creation-test", StringComparison.Ordinal), "Task substitution is literal and routing is preserved");
                        Check(packet.Files.Any(file => Path.GetFileName(file) == $"screenshot-{packet.ActivityId.Substring(5, 12)}.png") == screenshot, "Screenshot selection is independent of prototype attachments");
                        if (game == "Single")
                        {
                            Check(File.ReadAllBytes(packet.Files.Single(file => Path.GetFileName(file) == $"starting-point-{packet.ActivityId.Substring(5, 12)}.html")).SequenceEqual(prototype), "Single-file prototype upload is byte-for-byte real HTML");
                            Check(instruction.Contains("No additional changes. Preserve the supplied prototype.", StringComparison.Ordinal), "A blank prototype brief explicitly preserves the prototype");
                        }
                        if (game == "Bundle")
                        {
                            using var archive = ZipFile.OpenRead(packet.Files.Single(file => Path.GetFileName(file) == $"starting-point-{packet.ActivityId.Substring(5, 12)}.zip"));
                            Check(archive.Entries.Select(entry => entry.FullName).Order().SequenceEqual(new[] { "asset.bin", "prototype.html" }), "Prototype ZIP contains only the admitted payload inventory");
                            using var input = archive.GetEntry("prototype.html")!.Open();
                            using var output = new MemoryStream();
                            input.CopyTo(output);
                            Check(output.ToArray().SequenceEqual(prototype), "ZIP retains the actual HTML bytes and original entry name");
                        }
                        count++;
                    }
            }
            library.DiscardAsync(imported.Id).GetAwaiter().GetResult();
            File.WriteAllText(Path.Combine(AppContext.BaseDirectory, "creation-packets.json"), JsonSerializer.Serialize(previews));
            Console.WriteLine("PASS " + count + " creation packet combinations.");
        }

        private static void Check(bool value, string message)
        {
            if (value == false)
                throw new InvalidOperationException(message);
        }
    }
}
