using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using GameStudio.Engine;

namespace GameStudio.App
{
    internal static class InstructionPreviewTests
    {
        internal static void Run(string root, string output)
        {
            var data = Path.Combine(Directory.GetCurrentDirectory(), "source", "GameStudio.Content", "Data");
            var html = File.ReadAllBytes(Path.Combine(data, "Template", "game-template.html"));
            var reference = File.ReadAllText(Path.Combine(data, "Agent", "agent-reference.txt"));

            var export = SourceExport.PrepareAsync(html, reference).GetAwaiter().GetResult();
            var main = export.Documents.Single(document => document.Path == "host/main.js");
            var source = export.Attachment(main.Uid);
            var referenceAttachment = export.Attachment(SourceExport.ReferenceUid);

            Check(export.Documents.Count > 4, "Preview uses the full real template export");

            Check(export.Documents.All(document => document.Path is not ("host/bridge.js" or "project-manifest.json")),
                "Native export excludes generated protected documents");

            var corpus = Encoding.UTF8.GetBytes(export.Corpus);

            var game = NativeProjectFixture.Create(root, "explicit-source-packet");
            using var files = new ProjectFilesProxy(game);
            NativeProjectFixture.Connect(files);

            try
            {
                var original = File.ReadAllBytes(Path.Combine(game, "game.html"));
                var encoded = files.CaptureExport(format: "aider-explicit");

                Check(Encoding.UTF8.GetString(encoded) == export.Attachment(explicitLines: true).Text,
                    "Native posting captures the same encoded source from the authoritative engine");
                Check(files.CaptureExport().SequenceEqual(corpus) && files.CaptureExport(format: "v4a").SequenceEqual(corpus),
                    "Ordinary formats keep exact literal source after an Explicit request");
                Check(Encoding.UTF8.GetString(files.CaptureExport(main.Uid, "aider-explicit")) == export.Attachment(main.Uid, true).Text,
                    "Individual Source posting follows the selected representation");
                Check(files.CaptureExport(SourceExport.ReferenceUid, "aider-explicit").SequenceEqual(Encoding.UTF8.GetBytes(referenceAttachment.Text)),
                    "Read-only reference is unchanged by agent format");
                Check(File.ReadAllBytes(Path.Combine(game, "game.html")).SequenceEqual(original), "Preparing attachments never changes a game");

                var workspaceRoot = Directory.GetParent(game)!.Parent!.Parent!.FullName;
                foreach (var authored in Directory.EnumerateFiles(Path.Combine(data, "Agent"), "*", SearchOption.AllDirectories))
                {
                    var destination = Path.Combine(workspaceRoot, "Data", "Agent", Path.GetRelativePath(Path.Combine(data, "Agent"), authored));
                    Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                    File.Copy(authored, destination, true);
                }

                using var encodedTransfer = new ProjectTransfer(Path.Combine(root, "encoded-packets"), workspaceRoot);
                var packet = encodedTransfer.PrepareForFormat(encoded, null, "Improve this game", "Game", "diff-encoded-input", "aider-explicit");

                Check(packet.Files.Count == 2 && File.ReadAllBytes(packet.Files[1]).SequenceEqual(packet.Upload!.IdentifyProject(encoded))
                    && Path.GetFileName(packet.Files[1]) == $"project-{packet.ActivityId.Substring(5, 12)}.txt", "Actual packet has one encoded project attachment and no competing source copy");
                Check(File.ReadAllText(packet.InstructionFile).Contains("Copy their elements directly into SEARCH", StringComparison.Ordinal),
                    "Actual initial packet explains its encoded source representation");

                var individual = encodedTransfer.PrepareSourceAttachment(files.CaptureExport(main.Uid, "aider-explicit"));

                Check(File.ReadAllText(individual) == export.Attachment(main.Uid, true).Text,
                    "Actual individual source attachment preserves path-derived name and exact encoded content");
            }
            finally
            {
                files.Engine!.CloseAsync().GetAwaiter().GetResult();
            }

            var project = File.ReadAllText(Path.Combine(data, "Agent", "Prompt", "project-prompt.txt"));
            var resource = File.ReadAllText(Path.Combine(data, "Agent", "Prompt", "resource-prompt.txt"));
            var examples = new List<object>();

            var tasks = new[]
            {
                "Improve the example game using the supplied project.",
                "Keep literal {{TASK}} and {{DIFF_ID}}.\n## User heading\nDo this verbatim."
            };

            foreach (var task in tasks)
            {
                foreach (var screenshot in new[] { false, true })
                {
                    foreach (var format in new[] { "v4a", "aider", "aider-explicit" })
                    {
                        var attachment = export.Attachment(explicitLines: format == "aider-explicit").CopyBytes();

                        var packet = ProjectTransfer.CreateInstructionsForFormat(attachment, task, project, screenshot,
                            "diff-example-game-agent", format);

                        Check(packet.LaunchMessage.Contains($"Read instruction-{packet.RequestId[..12]}.txt", StringComparison.Ordinal), "Project attachment named in chat");
                        Check(packet.Instructions.Contains("instruction-prompt.txt", StringComparison.Ordinal) == false, "No retired Project attachment name");
                        examples.Add(new { kind = "project", format, screenshot, task, packet.LaunchMessage, packet.Instructions });
                    }

                    var result = ProjectTransfer.CreateResourceInstructions(resource, task,
                        "resource-0123456789abcdef0123456789abcdef", screenshot);

                    Check(result.LaunchMessage.StartsWith(task, StringComparison.Ordinal), "Resource task stays verbatim");
                    Check(result.LaunchMessage.Contains("attached screenshot", StringComparison.Ordinal) == screenshot, "Resource screenshot conditional");
                    Check(result.Instructions.Contains("Inspect the attached screenshot", StringComparison.Ordinal) == screenshot, "Resource attachment screenshot conditional");
                    Check(result.Instructions.Contains("GAMESTUDIO_RESOURCE_BEGIN:resource-0123456789abcdef0123456789abcdef", StringComparison.Ordinal), "Resource routing intact");
                    Check(result.Instructions.Contains("## Chat message", StringComparison.Ordinal) == false, "Resource attachment excludes chat section");
                    examples.Add(new { kind = "resource", format = "aider", screenshot, task, result.LaunchMessage, result.Instructions });
                }
            }

            var workspace = Path.Combine(root, "instruction-packet");
            NativeProjectFixture.Directories(workspace);

            using var transfer = new ProjectTransfer(Path.Combine(root, "attachments"), workspace);
            var file = transfer.PrepareAttachment("instruction.txt", Encoding.UTF8.GetBytes("resource instructions"));

            Check(Path.GetFileName(file) == "instruction.txt" && File.ReadAllText(file) == "resource instructions", "Resource instruction file round trip");

            var nativeSource = new
            {
                export.Corpus,
                ExplicitCorpus = export.Attachment(explicitLines: true).Text,
                ExplicitSource = export.Attachment(main.Uid, true).Text,
                EncodingCases = new[] { "", "\n", "  \u96ea \ud83d\ude00 \" \\n  \r\n\t\n\nlast", "a\r\nb\nlast", "a\rb\u2028c\u2029\u0085\v\f\u001c\u001d\u001eend", " \t  x \t ", "```\n", "\u2028\u2029\u001b" }
                    .Select(text => new { Text = text, Section = ExplicitSourceFormatter.Section("test.js", text) }),
                export.Inventory,
                Documents = export.Documents.Select(document => new { document.Path, document.Text, document.LineCount, document.Utf8Bytes }),
                Source = source,
                Reference = referenceAttachment
            };

            File.WriteAllText(Path.ChangeExtension(output, ".sources.json"), JsonSerializer.Serialize(nativeSource));
            File.WriteAllText(output, JsonSerializer.Serialize(examples));
            Console.WriteLine("Instruction packet checks passed; 16 native composition previews exported.");
        }

        private static void Check(bool condition, string message)
        {
            if (condition == false)
                throw new InvalidOperationException(message);
        }
    }
}
