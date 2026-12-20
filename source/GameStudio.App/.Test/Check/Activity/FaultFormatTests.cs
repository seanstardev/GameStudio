using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using GameStudio.Core.Response;
using GameStudio.Engine;

namespace GameStudio.App
{
    internal static class FaultFormatTests
    {
        public static async Task RunAsync(string root)
        {
            var content = Path.Combine(root, "fault-format");
            var fragments = Path.Combine(content, "Data", "Agent", "Patch");
            Directory.CreateDirectory(fragments);
            File.Copy(Path.Combine(Directory.GetCurrentDirectory(), "source", "GameStudio.Content", "Data", "Agent", "Patch", "aider-common.txt"),
                Path.Combine(fragments, "aider-common.txt"));

            var model = new DiffActivityModel();
            model.Begin("task-original", "Test agent", "Game", "Fix the game");

            foreach (var format in new[] { "aider", "v4a", "aider-explicit" })
            {
                var authored = Path.Combine(Directory.GetCurrentDirectory(), "source", "GameStudio.Content", "Data", "Agent", "Patch", format + ".txt");
                var target = Path.Combine(fragments, format + ".txt");
                var syntax = await File.ReadAllTextAsync(authored);
                await File.WriteAllTextAsync(target, syntax);

                var upload = new ProjectUpload(Guid.NewGuid(), true, "zip");
                var context = new ActivityFeedbackContextDto(content, "diff-original-routing", format, 4096, 3, upload);
                model.SetFeedbackContext("task-original", context);
                var message = "Actual rejected response: SEARCH did not match.\nNothing was applied.";
                if (format == "aider-explicit")
                {
                    var parsed = PatchParser.Parse(AiderExplicitSyntax.Header
                        + "\nx.js\n<<<<<<< SEARCH\n[\"missing\",\"line\"]\n=======\n[\"new\"]\n>>>>>>> REPLACE\n");

                    try
                    {
                        TextPatcher.ApplyAider("  missing\n\n    line\n", parsed.Operations[0].Hunks[0], "x.js", 1);

                        throw new InvalidOperationException(
                            "Expected an Explicit rejection.");
                    }
                    catch (PatchRejectedException error)
                    {
                        message = "Patch rejected: " + error.Message + "\n"
                            + JsonSerializer.Serialize(error.Diagnostic, new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase });
                    }
                }

                model.SetState("task-original", DiffImportPhaseEnum.Rejected, message);
                model.SetPendingBody("task-original", "received patch");
                var activity = model.Snapshot().Single();
                var failure = activity.Failures[0];

                var copied = await ActivityCorrectionComposer.ComposeAsync(activity, failure);

                var posted = await ActivityCorrectionComposer.ComposeAsync(activity, failure);

                await File.WriteAllTextAsync(Path.Combine(AppContext.BaseDirectory, "fault-format-" + format + "-correction.txt"), copied);

                Check(copied == posted, "Copy/Post share exact composition for " + format);
                Check(copied.Contains(upload.InstructionName) && copied.Contains(upload.SourceLabel(3))
                    && copied.Contains(upload.PrototypeName) && copied.Contains(upload.ScreenshotName),
                    "Correction identifies original project parts, prototype and screenshot: " + format);
                var detailed = ActivityFaultReport.CreateWithCorrection(activity, failure, 0, copied);
                Check(detailed.Contains(copied, StringComparison.Ordinal)
                    && detailed.Contains("Technical information", StringComparison.Ordinal)
                    && detailed.Contains("Activity ID: task-original", StringComparison.Ordinal),
                    "Detailed Copy fault contains the same correction plus captured technical details");
                Check(copied.TrimEnd().EndsWith(GameStudio.Core.Response.PatchFormat.Syntax(format).Replace("{{DIFF_ID}}", context.RoutingId).TrimEnd(), StringComparison.Ordinal),
                    "Complete real fragment is reused verbatim except original routing substitution: " + format);
                Check(copied.Contains("task-original", StringComparison.Ordinal) == false
                    && copied.Contains("{{DIFF_ID}}", StringComparison.Ordinal) == false
                    && copied.Contains("SEARCH did not match", StringComparison.Ordinal),
                    "Original routing is distinct from activity ID; diagnostic syntax does not select outgoing format");

                if (format == "aider-explicit")
                {
                    Check(copied.Contains("Section: SEARCH", StringComparison.Ordinal)
                        && copied.Contains("Source-line element: 1", StringComparison.Ordinal)
                        && copied.Contains("Response body line: 4", StringComparison.Ordinal)
                        && copied.Contains("Column: 2", StringComparison.Ordinal)
                        && copied.Contains("\"missing\"", StringComparison.Ordinal)
                        && copied.Contains(AiderExplicitSyntax.Header, StringComparison.Ordinal),
                        "Actual engine fault reaches final Copy/Post with original encoded token, coordinates and Explicit correction example");

                    Check(copied.Contains("Current source excerpt, lines 1–3", StringComparison.Ordinal)
                        && copied.Contains("\\u0020\\u0020missing", StringComparison.Ordinal)
                        && copied.Contains("diagnostic only, not a complete correction", StringComparison.Ordinal),
                        "Final Copy/Post preserves the proved bounded encoded source excerpt");

                    var correctionExample = PatchParser.Parse(PatchResponse.Marked(copied, context.RoutingId).Single()).Operations[0].Hunks[0];
                    Check(correctionExample.Search.Contains("") && correctionExample.Search.Any(line => line.StartsWith("    ", StringComparison.Ordinal)),
                        "Actual fault feedback teaches the same blank-line and nested-indentation example as the initial packet");
                }

                await File.AppendAllTextAsync(target, "\nLive instruction edit\n");

                Check((await ActivityCorrectionComposer.ComposeAsync(activity, failure)).TrimEnd().EndsWith("Live instruction edit", StringComparison.Ordinal),
                    "Later composition reads current authored fragment rather than cached instructions");
                model.RemoveFailure("task-original", failure.Id);
                Check(ReferenceEquals(model.Snapshot().Single().FeedbackContext, context), "Removing a fault retains original request context");
                File.Delete(target);

                try
                {
                    await ActivityCorrectionComposer.ComposeAsync(activity, failure);

                    throw new InvalidOperationException(
                        "Missing instructions silently fell back.");
                }
                catch (FileNotFoundException)
                {
                    Check(true, "Missing selected fragment fails before Copy/Post");
                }

                await File.WriteAllTextAsync(target, "Incomplete fragment");

                try
                {
                    await ActivityCorrectionComposer.ComposeAsync(activity, failure);

                    throw new Exception(
                        "Incomplete instructions silently posted.");
                }
                catch (InvalidOperationException)
                {
                    Check(true, "Incomplete selected fragment fails without embedded fallback");
                }
            }

            var legacy = model.Snapshot().Single() with
            {
                FeedbackContext = new ActivityFeedbackContextDto(content, "diff-legacy", null)
            };

            var unknown = await ActivityCorrectionComposer.ComposeAsync(legacy,
                new ActivityFailureDto("legacy-error", 1, 0, "Legacy fault"));

            Check(unknown.Contains("was not recorded", StringComparison.Ordinal)
                && unknown.Contains("## V4A", StringComparison.Ordinal) == false
                && unknown.Contains("## Aider", StringComparison.Ordinal) == false,
                "Unknown legacy format is explicit and never replaced with today's default");

            var resource = new DiffActivityDto("resource-original", "Test", "Game", "Image", "resource-error", 0, null, "Image failed");

            Check(await ActivityCorrectionComposer.ComposeAsync(resource,
                new ActivityFailureDto("resource-error", 1, 0, "Image failed")) == "Image failed",
                "Resource faults receive no Project correction footer or patch syntax");
        }

        private static void Check(bool condition, string message)
        {
            if (condition == false)
                throw new InvalidOperationException(message);

            Console.WriteLine("PASS " + message);
        }
    }
}
