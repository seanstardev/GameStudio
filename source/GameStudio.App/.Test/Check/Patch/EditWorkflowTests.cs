using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using GameStudio.Core.Response;

namespace GameStudio.App
{
    internal static class EditWorkflowTests
    {
        private const string Patch = "example.js\n<<<<<<< SEARCH\nold\n=======\nnew\n>>>>>>> REPLACE\n";

        public static async Task RunAsync(string root)
        {
            AiderContractTests.Run(root);

            await LogRetentionTests.RunAsync(root);

            await DiffWatchProgressTests.RunAsync(root);

            SourceExportTests.Run(root);
            SourceCachePublicationTests.Run(root);
            ActivityFeedbackTests.Run(root);
            var workspace = Path.Combine(root, "edit-workspace");
            NativeProjectFixture.Directories(workspace);
            var game = Path.Combine(workspace, "Workspace", "games", "Game");
            Directory.CreateDirectory(game);
            var current = Directory.GetCurrentDirectory();
            var template = File.ReadAllBytes(Path.Combine(current, "source", "GameStudio.Content", "Data", "Template", "game-template.html"));
            File.WriteAllBytes(Path.Combine(game, "game.html"), template);
            File.Copy(Path.Combine(current, "source", "GameStudio.Content", "Data", "Agent", "agent-reference.txt"), Path.Combine(workspace, "Data", "Agent", "agent-reference.txt"));

            var promptPath = Environment.GetEnvironmentVariable("GAMESTUDIO_TEST_PROMPT")
                ?? Path.Combine(current, "source", "GameStudio.Content", "Data", "Agent", "Prompt", "project-prompt.txt");

            File.Copy(promptPath, Path.Combine(workspace, "Data", "Agent", "Prompt", "project-prompt.txt"));
            Directory.CreateDirectory(Path.Combine(workspace, "Data", "Agent", "Patch"));
            foreach (var format in new[] { "v4a", "aider", "aider-explicit", "aider-common" })
                File.Copy(Path.Combine(current, "source", "GameStudio.Content", "Data", "Agent", "Patch", format + ".txt"), Path.Combine(workspace, "Data", "Agent", "Patch", format + ".txt"));
            using var files = new ProjectFilesProxy(game);
            NativeProjectFixture.Connect(files);
            var corpus = files.CaptureExport();
            var text = Encoding.UTF8.GetString(corpus);

            CheckInstructionVariants(corpus, File.ReadAllText(promptPath));

            Check(text.StartsWith("# Game Studio project source", StringComparison.Ordinal), "Project upload uses readable corpus");
            Check(text.Contains("# Shared Game Studio reference (read-only", StringComparison.Ordinal), "Shared reference is included once outside editable documents");
            Check(text.Contains("## File: project-manifest.json", StringComparison.Ordinal) == false, "Internal manifest is not uploaded");
            var reference = Encoding.UTF8.GetString(files.CaptureExport(ProjectSourceExport.ReferenceUid));
            Check(reference.Contains("read-only, not a patch target", StringComparison.Ordinal)
                && reference.Contains("## File: agent-reference.txt", StringComparison.Ordinal), "Game Studio reference is independently available in read-only corpus format");

            var resources = SourceContextCatalog.ReadResources(template);
            Check(resources.All(resource => resource.Path != "project-manifest.json"), "Source list omits generated manifest");
            var resource = resources.First();
            var section = Encoding.UTF8.GetString(files.CaptureExport(resource.Uid));
            Check(section.StartsWith("## File: " + resource.Path, StringComparison.Ordinal), "Source uses same section format and current path");
            Check(section.Contains("SHA-256", StringComparison.Ordinal) == false, "No project version identity is exposed in source section");
            var sourcePath = Path.Combine(game, "source", "project.txt");
            using (var transfer = new ProjectTransfer(Path.Combine(root, "exports"), workspace))
            {
                var task = "Change café.\n## Task heading\nPreserve {{TASK}} and {{DIFF_ID}} literally.";
                var packet = transfer.Prepare(corpus, null, task, "Game", files.ListenerId("fixture"));
                Check(packet.Files.Select(Path.GetFileName).SequenceEqual(new[] { $"instruction-{packet.ActivityId.Substring(5, 12)}.txt", $"project-{packet.ActivityId.Substring(5, 12)}.txt" }), "No HTML, ZIP or uploaded tool attachments");
                Check(packet.LaunchMessage.Contains(task, StringComparison.Ordinal), "Task placeholder-like text stays literal");
                Check(packet.LaunchMessage.Contains("first content line: GAMESTUDIO_DIFF_BEGIN:" + packet.DiffId, StringComparison.Ordinal)
                    && packet.LaunchMessage.Contains("last content line: GAMESTUDIO_DIFF_END:" + packet.DiffId, StringComparison.Ordinal),
                    "The direct chat launch brief supplies both full copy-exact routing bookends");
                Check(packet.LaunchMessage.Contains("INSIDE the same code block", StringComparison.Ordinal)
                    && packet.LaunchMessage.Contains("Put its link before the code block", StringComparison.Ordinal)
                    && packet.LaunchMessage.Contains("exactly the same text as the complete inline patch", StringComparison.Ordinal)
                    && packet.LaunchMessage.Contains("Download unavailable", StringComparison.Ordinal),
                    "The actual launch brief states in-block framing, link-first placement and a nonblocking unavailable-file fallback");
                var instructions = File.ReadAllText(packet.InstructionFile).Replace("\r\n", "\n");
                var inventory = text.Split("# File inventory\n\n")[1].Split("\nShared Game Studio reference:")[0];
                Check(instructions.Contains("## Chat message", StringComparison.Ordinal) == false, "Instruction attachment excludes internal launch-message section");
                Check(instructions.Contains(inventory, StringComparison.Ordinal), "Prompt and corpus inventories are identical");
                Check(Directory.Exists(Path.Combine(game, "source")) == false, "Upload needs no source directory");
                Check(instructions.Contains(packet.DiffId, StringComparison.Ordinal), "Request routing is retained without snapshot binding");
                Check(instructions.Contains("put a real link to " + packet.DiffId + ".patch BEFORE", StringComparison.Ordinal)
                    && instructions.Contains("same marked text", StringComparison.Ordinal)
                    && instructions.Contains("still provide the complete inline patch", StringComparison.Ordinal),
                    "The actual attachment preserves complete marked download content and never withholds an inline patch for lack of file tools");
                Check(instructions.Contains("## Complete format example", StringComparison.Ordinal)
                    && instructions.Contains("````text\nGAMESTUDIO_DIFF_BEGIN:" + packet.DiffId, StringComparison.Ordinal)
                    && instructions.Contains("GAMESTUDIO_DIFF_SUMMARY:", StringComparison.Ordinal),
                    "The attachment teaches one complete marked response and its distinct optional history footer");

                var selectedFormat = AgentDiffFormats.DefaultFormat;

                var selectedMarker = selectedFormat == "aider"
                    ? "<<<<<<< SEARCH"
                    : "*** Begin Patch";

                var otherMarker = selectedFormat == "aider"
                    ? "*** Begin Patch"
                    : "<<<<<<< SEARCH";

                Check(packet.OutgoingFormat == selectedFormat
                    && instructions.Contains(PatchFormat.Name(selectedFormat), StringComparison.Ordinal)
                    && instructions.Contains(selectedMarker, StringComparison.Ordinal)
                    && instructions.Contains(otherMarker, StringComparison.Ordinal) == false,
                    "The default policy selects only the requested syntax in actual native uploads");

                var direct = ProjectTransfer.CreateInstructions(corpus, "Switch regression", File.ReadAllText(Path.Combine(workspace, "Data", "Agent", "Prompt", "project-prompt.txt")), false, packet.DiffId);

                Check(direct.Instructions.Contains(selectedMarker, StringComparison.Ordinal)
                    && direct.Instructions.Contains(otherMarker, StringComparison.Ordinal) == false,
                    "Direct native composition uses the same resolved default");
                var single = transfer.PrepareSourceAttachment(files.CaptureExport(resource.Uid));
                Check(File.ReadAllText(single) == section, "Individual upload preserves prepared section exactly");
                Check(Path.GetFileName(single).Contains(Path.GetFileName(resource.Path), StringComparison.Ordinal), "Individual upload attachment identifies its actual selected file");
                var scg = transfer.PrepareSourceAttachment(files.CaptureExport(ProjectSourceExport.ReferenceUid));
                Check(Path.GetFileName(scg) == "Game-Studio-reference.txt", "Reference attachment has its own recognizable name");
                var nested = transfer.PrepareSourceAttachment(Encoding.UTF8.GetBytes(ProjectSourceExport.Section("host/main.js", "exact bytes")));
                var otherPath = transfer.PrepareSourceAttachment(Encoding.UTF8.GetBytes(ProjectSourceExport.Section("source/main.js", "other exact bytes")));
                Check(Path.GetFileName(nested) == "host__main.js.txt" && Path.GetFileName(otherPath) == "source__main.js.txt",
                    "Same leaf names from different source paths stay distinguishable in chat");

                File.AppendAllText(Path.Combine(workspace, "Data", "Agent", "Prompt", "project-prompt.txt"), "\nFresh instruction revision\n");
                var refreshed = transfer.Prepare(corpus, null, task, "Game", packet.DiffId);

                Check(File.ReadAllText(refreshed.InstructionFile).Contains("Fresh instruction revision", StringComparison.Ordinal),
                    "The next Project post reads updated external instructions without restarting the app");
            }

            File.AppendAllText(files.ActiveGamePath, "\n<!-- external source update -->");
            Check(files.CaptureExport().SequenceEqual(corpus), "Non-resource external container change preserves readable source content");
            File.AppendAllText(Path.Combine(workspace, "Data", "Agent", "agent-reference.txt"), "\nUpdated shared contract");
            Check(Encoding.UTF8.GetString(files.CaptureExport()).Contains("Updated shared contract", StringComparison.Ordinal),
                "Changed shared guidance reaches the next upload without a game diff");
            Directory.CreateDirectory(Path.Combine(game, "source"));
            File.WriteAllText(sourcePath, "tamper");
            Check(Encoding.UTF8.GetString(files.CaptureExport()).Contains("tamper", StringComparison.Ordinal) == false
                && File.ReadAllText(sourcePath) == "tamper", "Legacy exports are ignored and left untouched");

            const string id = "diff-native-test";
            var marked = "GAMESTUDIO_DIFF_BEGIN:" + id + "\n" + Patch + "GAMESTUDIO_DIFF_END:" + id;
            var request = new DiffClipboardRequestDto(id, "prompt");
            var copied = DiffClipboardParser.Read(marked, new[] { request }, 1);
            Check(copied.Count == 1 && copied[0].Candidates.Single() == Patch, "Clipboard extracts exact request-marked patch");
            Check(DiffClipboardParser.Read(marked, new[] { new DiffClipboardRequestDto("diff-other", "") }, 1).Count == 0, "Clipboard ignores unrelated IDs");
            Check(DiffClipboardParser.Read(marked, new[] { new DiffClipboardRequestDto(id, marked) }, 1).Count == 0, "Clipboard excludes outgoing prompt quotations");
            Check(PatchResponse.Marked(marked.Replace("GAMESTUDIO_DIFF_END", "INCOMPLETE"), id).Count == 0, "Incomplete marked response waits");

            await PersistentListeningTests.RunAsync(files, workspace, corpus);
        }

        private static void CheckInstructionVariants(byte[] corpus, string template)
        {
            const string task = "Literal {{TASK}} and {{DIFF_ID}}.\n## User heading\nImplement this task.";

            foreach (var format in new[] { "v4a", "aider" })
            {
                var composed = PatchFormat.Compose(template, format);

                foreach (var screenshot in new[] { false, true })
                {
                    var packet = ProjectTransfer.CreateInstructions(corpus, task, composed, screenshot, "diff-instruction-test");

                    Check(packet.Instructions.Contains(task, StringComparison.Ordinal)
                        && packet.LaunchMessage.Contains(task, StringComparison.Ordinal),
                        "Both surfaces preserve literal task placeholders for " + format);
                    Check(packet.Instructions.Contains("Inspect the attached screenshot", StringComparison.Ordinal) == screenshot
                        && packet.LaunchMessage.Contains("Inspect the attached screenshot", StringComparison.Ordinal) == screenshot
                        && packet.Instructions.Contains("request only essential missing or unreadable", StringComparison.Ordinal),
                        "Screenshot on/off changes only optional guidance for " + format);
                    Check(packet.Instructions.Contains("reference appendix (from agent-reference.txt)", StringComparison.Ordinal),
                        "The read-only reference and its external source name are connected");
                    Check(Regex.Matches(packet.Instructions, Regex.Escape(task)).Count == 1
                        && Regex.Matches(packet.LaunchMessage, Regex.Escape(task)).Count == 1,
                        "Each generated surface includes the task exactly once");
                    Check(packet.Instructions.Contains("put the complete V4A patch", StringComparison.Ordinal) == false
                        && packet.Instructions.Contains("exact patch context", StringComparison.Ordinal) == false
                        && packet.Instructions.Contains("match uniquely", StringComparison.Ordinal) == false,
                        "Common outgoing text has no stale V4A-only or exact-only requirements");
                    Check(InstructionExamples.Read(packet.DiffId, packet.Instructions).Count == 3,
                        "Generated instructions recognize all three maintained format examples");
                    Check(packet.Instructions.Contains("exclude routing markers and outer fences", StringComparison.Ordinal)
                        && packet.Instructions.Contains("If you can create a user-downloadable file", StringComparison.Ordinal),
                        "Download capability is conditional and outside-patch text does not change coordinates");
                }
            }
        }

        private static void Rejects<T>(Action action, string message) where T : Exception
        {
            try
            {
                action();
            }
            catch (T)
            {
                Check(true, message);

                return;
            }

            throw new InvalidOperationException(message);
        }

        private static void Check(bool condition, string message)
        {
            if (condition == false)
                throw new InvalidOperationException(message);

            Console.WriteLine("PASS " + message);
        }
    }
}
