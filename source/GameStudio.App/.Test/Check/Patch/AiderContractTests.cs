using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using GameStudio.Content;
using GameStudio.Core.Response;
using GameStudio.Engine;

namespace GameStudio.App
{
    internal static class AiderContractTests
    {
        private static int _checks;

        internal static void Run(string root)
        {
            _checks = 0;
            var checkout = Directory.GetCurrentDirectory();
            var data = Path.Combine(checkout, "source", "GameStudio.Content", "Data");
            var common = File.ReadAllText(Path.Combine(data, "Agent", "Prompt", "project-prompt.txt"));
            var corpus = Encoding.UTF8.GetBytes("# File inventory\n\nx.js\nShared Game Studio reference:\n");
            const string task = "Implement literal {{TASK}} and {{DIFF_ID}}.\n## Task detail\nKeep this verbatim.";
            const string id = "diff-aider-contract";

            var installedRoot = Path.Combine(root, "installed-content");
            Directory.CreateDirectory(installedRoot);
            var installed = new ContentStore(installedRoot, ContentPolicyEnum.Installed);
            Check(installed.ReadText("Agent/Prompt/project-prompt.txt") == common);
            Check(installed.ReadText("Agent/Patch/aider.txt") == File.ReadAllText(Path.Combine(data, "Agent", "Patch", "aider.txt")));

            foreach (var format in new[] { "v4a", "aider", "aider-explicit" })
            {
                foreach (var screenshot in new[] { false, true })
                {
                    var packet = ProjectTransfer.CreateInstructionsForFormat(corpus, task, common, screenshot, id, format);

                    var body = PatchResponse.Normalize(PatchResponse.Marked(packet.Instructions, id).Single());

                    var parsed = PatchParser.Parse(body);
                    Check(parsed.Operations.Count == (format == "v4a"
                        ? 2
                        : 1) && parsed.Operations[0].Path == "example.js");
                    Check(packet.LaunchMessage.Contains(task, StringComparison.Ordinal) && packet.Instructions.Contains(task, StringComparison.Ordinal));
                    Check(packet.Instructions.Contains("Inspect the attached screenshot", StringComparison.Ordinal) == screenshot);
                    Check(packet.LaunchMessage.Contains("Inspect the attached screenshot", StringComparison.Ordinal) == screenshot);
                    Check(packet.Instructions.Contains($"access all of project-{packet.RequestId[..12]}.txt beyond any truncated preview", StringComparison.Ordinal));
                    Check(packet.Instructions.Contains("{{PATCH_", StringComparison.Ordinal) == false);
                    Check(packet.Instructions.Contains("Download unavailable", StringComparison.Ordinal));
                    Check(packet.Instructions.Contains("same marked text", StringComparison.Ordinal));
                    Check(packet.Instructions.Contains("Validation stops at the first error in each candidate patch", StringComparison.Ordinal));
                    Check(packet.Instructions.Contains("Review the whole patch against the selected format's rules before resubmitting", StringComparison.Ordinal));

                    if (format != "v4a")
                    {
                        var prose = Regex.Replace(packet.Instructions, @"\s+", " ");
                        Check(prose.Contains("first exact occurrence", StringComparison.Ordinal));
                        Check(prose.Contains("uniform indentation", StringComparison.Ordinal));
                        Check(prose.Contains("retains an empty file", StringComparison.Ordinal));
                        Check(prose.Contains("make SEARCH unique", StringComparison.Ordinal) == false);
                    }
                    else
                    {
                        var prose = Regex.Replace(packet.Instructions, @"\s+", " ");
                        Check(prose.Contains("Neither delimiter takes trailing asterisks", StringComparison.Ordinal));
                        Check(prose.Contains("as the outer wrapper for the entire patch", StringComparison.Ordinal)
                            && prose.Contains("Inside that pair, start each file operation with its own *** Add File:, *** Update File: or *** Delete File: header", StringComparison.Ordinal));
                        Check(prose.Contains("Do not put *** End Patch between files", StringComparison.Ordinal));
                        Check(parsed.Operations[1].Path == "example.test.js");
                        Check(body.Split('\n').Count(line => line == "*** Begin Patch") == 1
                            && body.Split('\n').Count(line => line == "*** End Patch") == 1);
                        Check(prose.Contains("+ content lines directly; do not insert an @@ line", StringComparison.Ordinal));
                        Check(prose.Contains("ascending position in the original file, earliest to latest", StringComparison.Ordinal));
                    }
                    File.WriteAllText(Path.Combine(root, format + "-" + screenshot + "-instructions.txt"), packet.Instructions);
                    File.WriteAllText(Path.Combine(root, format + "-" + screenshot + "-launch.txt"), packet.LaunchMessage);
                }
            }

            var fixture = Path.Combine(root, "content");
            Directory.CreateDirectory(Path.Combine(fixture, "Data", "Agent", "Prompt"));
            Directory.CreateDirectory(Path.Combine(fixture, "Data", "Agent", "Patch"));
            File.Copy(Path.Combine(data, "Agent", "Prompt", "project-prompt.txt"), Path.Combine(fixture, "Data", "Agent", "Prompt", "project-prompt.txt"));
            foreach (var format in new[] { "v4a", "aider", "aider-explicit", "aider-common" })
                File.Copy(Path.Combine(data, "Agent", "Patch", format + ".txt"), Path.Combine(fixture, "Data", "Agent", "Patch", format + ".txt"));

            using var transfer = new ProjectTransfer(Path.Combine(root, "packets"), fixture);
            var prepared = transfer.Prepare(corpus, null, task, "Audit", id);
            var selected = File.ReadAllText(prepared.InstructionFile);
            foreach (var preference in Enum.GetValues<AgentDiffFormatEnum>())
            {
                var format = AgentDiffFormats.Resolve(preference);
                var variant = transfer.PrepareForFormat(corpus, null, task, "Audit", id, format);
                var actual = File.ReadAllText(variant.InstructionFile);
                Check(variant.OutgoingFormat == format && actual.Contains(PatchFormat.Name(format), StringComparison.Ordinal));
                Check(actual.Contains(format != "v4a"
                    ? "<<<<<<< SEARCH"
                    : "*** Begin Patch", StringComparison.Ordinal));
                Check(actual.Contains(format != "v4a"
                    ? "*** Begin Patch"
                    : "<<<<<<< SEARCH", StringComparison.Ordinal) == false);
                Check(actual.Contains(task, StringComparison.Ordinal) && variant.DiffId == id);
            }
            Check(selected.Contains(PatchFormat.Name(AgentDiffFormats.DefaultFormat), StringComparison.Ordinal));
            Check(Regex.Replace(selected, @"\s+", " ").Contains(AgentDiffFormats.DefaultFormat == "aider"
                ? "first exact occurrence"
                : "*** Begin Patch", StringComparison.Ordinal));

            var patch = "x.js\n<<<<<<< SEARCH\nmissing\n=======\nnew\n>>>>>>> REPLACE\n";
            var hunk = AiderParser.Parse(patch).Operations[0].Hunks[0];
            PatchRejectedException failure;

            try
            {
                TextPatcher.ApplyAider("existing\n", hunk, "x.js", 1);
                throw new InvalidOperationException("Expected Aider rejection.");
            }
            catch (PatchRejectedException error)
            {
                failure = error;
            }

            var diagnostic = JsonSerializer.Serialize(new
            {
                code = failure.Diagnostic.Code, path = failure.Diagnostic.Path, block = failure.Diagnostic.Block,
                responseLine = failure.Diagnostic.ResponseLine, matches = failure.Diagnostic.Matches
            });

            var message = ActivityFeedback.Message("Patch rejected: " + failure.Message + "\n" + diagnostic + "\nNothing was applied. " + ActivityFeedback.CorrectionRequest)!;
            var posted = ActivityFeedback.PostText(new ActivityFailureDto("aider-fault", 1, 0, message));
            var activity = new DiffActivityDto(id, "Test agent", "Test game", task, "Rejected", 0, null, message);
            var copied = ActivityFeedback.CopyText(activity)!;
            Check(posted == message && copied.EndsWith(posted, StringComparison.Ordinal));
            Check(message.Contains("uniform-indentation", StringComparison.Ordinal));
            Check(message.Contains("Document: x.js", StringComparison.Ordinal) && message.Contains("Response body line: 2", StringComparison.Ordinal));
            Check(message.Contains("selected format", StringComparison.Ordinal) && message.Contains("same routing markers", StringComparison.Ordinal));
            Check(message.Contains("inline/download", StringComparison.Ordinal) && message.Contains("Use the sources already supplied", StringComparison.Ordinal));
            Check(message.Contains("unique", StringComparison.Ordinal) == false);
            File.WriteAllText(Path.Combine(root, "aider-fault.txt"), message);

            const string oldFooter = "Correct the reported errors and return one complete patch using the supplied instructions and the same routing markers. Use the sources already supplied. Ask for additional sources only if required to produce a correct patch.";
            var upgraded = ActivityFeedback.Message("Old error\n\n" + oldFooter);
            Check(upgraded == "Old error\n\n" + ActivityFeedback.CorrectionRequest);
            Check(ActivityFeedback.Message("Quoted \"" + oldFooter + "\"") == "Quoted \"" + oldFooter + "\"");
            var oldPost = ActivityFeedback.PostText(new ActivityFailureDto("old-fault", 1, 0, "Old error\n\n" + oldFooter));
            Check(Regex.Matches(oldPost, Regex.Escape(ActivityFeedback.CorrectionRequest)).Count == 1);

            var correction = "GAMESTUDIO_DIFF_BEGIN:" + id + "\nx.js\n<<<<<<< SEARCH\nexisting\n=======\nnew\n>>>>>>> REPLACE\nGAMESTUDIO_DIFF_END:" + id;
            var corrected = PatchResponse.Marked(correction, id).Single();
            var correctedHunk = PatchParser.Parse(corrected).Operations.Single().Hunks.Single();
            Check(TextPatcher.ApplyAider("existing\n", correctedHunk, "x.js", 1) == "new\n");
            Console.WriteLine("PASS Aider generated-contract, selected-upload and same-UID fault/correction checks (" + AgentDiffFormats.DefaultFormat + "; " + _checks + " assertions).");
        }

        private static void Check(bool value)
        {
            if (value == false)
                throw new InvalidOperationException(
                    "Aider communication contract assertion failed.");

            _checks++;
        }
    }
}
