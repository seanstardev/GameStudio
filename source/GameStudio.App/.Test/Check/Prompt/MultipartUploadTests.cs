using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Xml.Linq;
using GameStudio.Engine;

namespace GameStudio.App
{
    internal static class MultipartUploadTests
    {
        public static async Task RunAsync(string root)
        {
            var folder = NativeProjectFixture.Create(root, "multipart-packets");
            var workspace = Directory.GetParent(folder)!.Parent!.Parent!.FullName;
            var sourceData = Path.Combine(Directory.GetCurrentDirectory(), "source/GameStudio.Content/Data");
            File.Copy(Path.Combine(sourceData, "Agent/Prompt/project-prompt.txt"), Path.Combine(workspace, "Data/Agent/Prompt/project-prompt.txt"));
            foreach (var name in new[] { "v4a", "aider", "aider-common", "aider-explicit" })
                File.Copy(Path.Combine(sourceData, "Agent/Patch/" + name + ".txt"), Path.Combine(workspace, "Data/Agent/Patch/" + name + ".txt"));

            using var files = new ProjectFilesProxy(folder);
            NativeProjectFixture.Connect(files);
            var snapshot = files.CaptureExportSnapshot();
            using var transfer = new ProjectTransfer(Path.Combine(root, "packets"), workspace);
            foreach (var format in new[] { "v4a", "aider", "aider-explicit" })
            {
                var corpus = snapshot.Attachment(explicitLines: format == "aider-explicit").CopyBytes();
                var full = transfer.PrepareForFormat(corpus, null, "User's original task {{literal}}", "Game", "diff-multipart", format);
                var body = File.ReadAllText(full.Files[1]);
                var label = "Upload ID: " + full.Upload!.Id + "\n\n";
                Check(full.Files.Count == 2 && body.StartsWith("# Game Studio project source\n\n" + label, StringComparison.Ordinal)
                    && body.Remove(body.IndexOf(label, StringComparison.Ordinal), label.Length) == Encoding.UTF8.GetString(corpus),
                    "Only the upload ID changes the exported project: " + format);
                var next = transfer.PrepareForFormat(corpus, null, "User's original task {{literal}}", "Game", "diff-multipart", format);
                Check(full.Upload!.Id != next.Upload!.Id && full.DiffId == next.DiffId
                    && File.ReadAllText(next.Files[1]) == body.Replace(full.Upload.Id, next.Upload.Id, StringComparison.Ordinal)
                    && full.Files.All(path => full.LaunchMessage.Contains(Path.GetFileName(path)))
                    && File.ReadAllText(full.InstructionFile).Contains($"{Path.GetFileName(full.Files[1])} ({new FileInfo(full.Files[1]).Length} bytes)"),
                    "Identical full requests use distinct, explicitly named sources and stable routing: " + format);

                var standalone = transfer.PrepareProjectAttachments(snapshot.ProjectAttachments(format == "aider-explicit")).Single();
                Check(Path.GetFileName(standalone) != Path.GetFileName(full.Files[1]) && File.ReadAllText(standalone) ==
                    body.Replace(full.Upload.Id, Path.GetFileNameWithoutExtension(standalone)["project-".Length..], StringComparison.Ordinal),
                    "Game-only full upload has its own name and preserves selected bytes: " + format);
                var parts = snapshot.ProjectAttachments(format == "aider-explicit", 4096);

                var packet = transfer.PrepareForFormat(corpus, null, "User's original task {{literal}}", "Game", "diff-multipart", format,
                    projectAttachments: parts, maxProjectPartBytes: 4096);

                Check(packet.Files.Skip(1).Select(Path.GetFileName).SequenceEqual(parts.Select(part => part.Filename)), "Project packet retains exact ordered part names: " + format);
                Check(packet.Files.Skip(1).Select(File.ReadAllText).SequenceEqual(parts.Select(part => part.Text)), "Project packet writes every complete prepared part: " + format);
                Check(packet.MaxProjectPartBytes == 4096 && packet.ProjectPartCount == parts.Count, "Original size/count are captured for later fault review: " + format);
                var instructions = File.ReadAllText(packet.InstructionFile);
                Check(instructions.Contains(parts[0].Filename) && instructions.Contains("Return normal patches against original document paths")
                    && instructions.Contains("User's original task {{literal}}") && instructions.Contains("{{PROJECT_SOURCE_NAME}}") == false,
                    "Initial multipart reading guidance preserves original task and patch addressing: " + format);
                Check(packet.Files.Skip(1).All(path => instructions.Contains($"{Path.GetFileName(path)} ({new FileInfo(path).Length} bytes)"))
                    && packet.LaunchMessage.Contains(parts[0].Filename) && packet.LaunchMessage.Contains(parts[^1].Filename)
                    && packet.LaunchMessage.Contains(Path.GetFileName(packet.InstructionFile)), "Multipart names and byte sizes agree: " + format);
                var another = snapshot.ProjectAttachments(format == "aider-explicit", 4096);
                Check(another.Count == parts.Count && another[0].UploadSet != parts[0].UploadSet, "A repeat Game upload has a fresh ID: " + format);

                try
                {
                    transfer.PrepareProjectAttachments(parts.Skip(1).Prepend(another[0]).ToArray());

                    throw new InvalidOperationException("Mixed upload was accepted.");
                }
                catch (ArgumentException)
                {
                    Console.WriteLine("PASS Mixed upload refused: " + format);
                }

                var game = transfer.PrepareProjectAttachments(parts);
                Check(game.Select(Path.GetFileName).SequenceEqual(parts.Select(part => part.Filename))
                    && game.Select(File.ReadAllText).SequenceEqual(parts.Select(part => part.Text)), "Game-only upload uses the identical prepared parts: " + format);

                var original = new ProjectUpload(packet.Upload!.RequestId, true, "html");

                var pending = new PendingUpdateDto("task-multipart-" + format, "diff-multipart", "fixture patch", "Fixture", "Task",
                    outgoingFormat: format, maxProjectPartBytes: 4096, projectPartCount: parts.Count, upload: original);

                Check(pending.Upload?.RequestId == original.RequestId && pending.Upload.HasScreenshot
                    && pending.Upload.PrototypeName == original.PrototypeName && pending.MaxProjectPartBytes == 4096 && pending.ProjectPartCount == parts.Count && pending.OutgoingFormat == format,
                    "Ready metadata preserves original multipart context during review: " + format);
            }

            Check(Directory.Exists(Path.Combine(folder, "source")) == false, "Full and multipart uploads leave no project source folder");
            await files.Engine!.CloseAsync();

            var store = new AgentCatalogStore(root);
            var normal = Agent(null, "normal");
            var split = Agent(SourceUploadSize.RecommendedBytes, "split");
            store.Save(new AgentCatalogDto(new[] { normal, split }, Array.Empty<string>()));
            var saved = new AgentCatalogStore(root).LoadOrCreate();
            Check(saved.Agents.Single(agent => agent.Id == "normal").MaxProjectPartBytes == null, "Missing size setting retains Full file by default");
            Check(saved.Agents.Single(agent => agent.Id == "split").MaxProjectPartBytes == 100000, "Recommended stores exactly 100,000 bytes, not 98 * 1024");
            var xml = XDocument.Load(Path.Combine(root, "agents.xml"));
            xml.Descendants("maxProjectPartBytes").Remove();
            xml.Save(Path.Combine(root, "agents.xml"));
            Check(new AgentCatalogStore(root).LoadOrCreate().Agents.All(agent => agent.MaxProjectPartBytes == null), "Existing agents without new XML stay on Full file");
        }

        private static AgentDefinitionDto Agent(int? bytes, string id)
            => new(id, id, "favicon", "https://example.invalid/", "", false, "", Array.Empty<string>(), "", "", null,
                AgentDiffFormatEnum.AiderExplicit, bytes);

        private static void Check(bool condition, string message)
        {
            if (condition == false)
                throw new InvalidOperationException(message);

            Console.WriteLine("PASS " + message);
        }
    }
}
