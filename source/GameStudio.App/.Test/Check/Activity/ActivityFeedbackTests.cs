using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using GameStudio.Engine;

namespace GameStudio.App
{
    internal static class ActivityFeedbackTests
    {
        public static void Run(string root)
        {
            ActivityFailureHistoryTests.Run();
            AnchorFeedbackTests.Run();

            var model = new DiffActivityModel();
            model.Begin("request-example", "Meta AI", "Example Game", "Change a tree.");
            model.SetState("request-example", DiffImportPhaseEnum.Failed,
                "Patch rejected: scene.js block 1: SEARCH does not match current source. Nothing was applied. Upload current source and ask the agent to correct the patch. · logs/log-example.txt");

            var activity = model.Snapshot().Single();
            Check(activity.LogPath == "logs/log-example.txt", "Activity separates a diagnostic log from error text");
            Check(activity.CopyText!.Contains("Example Game") && activity.CopyText.Contains("Meta AI")
                && activity.CopyText.Contains("request-example") == false, "Copied error includes game/agent context without an internal activity ID that could be mistaken for a response marker");
            Check(activity.CopyText.Contains("SEARCH does not match") && activity.CopyText.Contains(ActivityFeedback.CorrectionRequest), "Copied error retains the concrete failure and direct agent wording");
            Check(activity.CopyText.Contains("logs/") == false && activity.ErrorText!.Contains("logs/") == false, "Copied and displayed error text omit the separate log reference");

            var diagnostic = JsonSerializer.Serialize(new { code = "search-not-found", path = "source/a.js", block = 2, responseLine = 18, sourceLine = 40, sourceEndLine = 43, matches = 0 });
            model.SetState("request-example", DiffImportPhaseEnum.Rejected, "Patch rejected: Whitespace differs.\n" + diagnostic + " · logs/log-example.txt");
            var detailed = model.Snapshot().Single();
            Check(detailed.ErrorText!.Contains("Document: source/a.js") && detailed.ErrorText.Contains("Source line: 40")
                && detailed.ErrorText.Contains("Response body line: 18"), "Validation metadata renders as useful document/block/source locations");
            Check(detailed.CopyText!.Contains("Block: 2") && detailed.CopyText.Contains("Exact matches: 0")
                && detailed.CopyText.Contains("logs/") == false, "Detailed errors remain pasteable without their separate log link");

            model.SetState("request-example", DiffImportPhaseEnum.Failed, new string('x', 2000) + " · logs/log-example.txt");
            Check(model.Snapshot().Single().LogPath == "logs/log-example.txt", "Error length limit preserves its log link");

            Check(detailed.CopyText.Contains("return one complete patch", StringComparison.Ordinal)
                && detailed.CopyText.Contains("Use the sources already supplied", StringComparison.Ordinal)
                && detailed.CopyText.Contains("same routing markers", StringComparison.Ordinal),
                "Posted error feedback explicitly requests a corrected patch without an unnecessary source-question detour");

            var postText = ActivityFeedback.PostText(detailed.Failures[0]);
            Check(postText.Contains(ActivityFeedback.CorrectionRequest, StringComparison.Ordinal)
                && postText.Contains("Response body line: 18", StringComparison.Ordinal)
                && postText.Contains("logs/", StringComparison.Ordinal) == false
                && detailed.CopyText.EndsWith(postText, StringComparison.Ordinal),
                "Post to agent and Copy error use the same full correction request and exact diagnostic payload");

            var secondDiagnostic = JsonSerializer.Serialize(new { code = "search-not-found", path = "host/second.js", block = 3, hunk = 2, responseLine = 35, matches = 0 });
            var grouped = ActivityFeedback.Message("Issue 1:\n" + diagnostic + "\n\nIssue 2:\n" + secondDiagnostic)!;
            var secondIssue = grouped.Split("Issue 2:")[1];
            Check(grouped.Contains("Issue 1:\nDocument: source/a.js\nBlock: 2\nResponse body line: 18", StringComparison.Ordinal)
                && secondIssue.Contains("Document: host/second.js\nBlock: 3\nHunk: 2\nResponse body line: 35", StringComparison.Ordinal)
                && grouped.Split("Issue 2:")[0].Contains("Hunk:", StringComparison.Ordinal) == false,
                "Grouped feedback retains each issue's own document, block, available hunk and exact response line without inventing unavailable hunks");

            var logs = new AppLog(root);
            Directory.CreateDirectory(Path.Combine(root, "logs"));
            var log = Path.Combine(root, "logs", "log-example.txt");
            File.WriteAllText(log, "fixture");
            Check(logs.ResolveLogPath("logs/log-example.txt") == log, "Activity log resolves inside the trusted workspace");

            foreach (var invalid in new[] { "../secret.txt", "logs/../secret.txt", "logs/log-example.exe", "C:/secret.txt" })
            {
                try
                {
                    logs.ResolveLogPath(invalid);
                    throw new InvalidOperationException(
                        "An unsafe log path was accepted.");
                }
                catch (UnauthorizedAccessException)
                {
                    Check(true, "Activity log rejects unsafe/non-text path");
                }
            }

            const string source = "<script>not executed</script>\r\nlast line";

            var template = File.ReadAllText(Path.Combine(NativeProjectFixture.Checkout, "source/GameStudio.Content/Data/Template/game-template.html"));
            var bundle = JsonNode.Parse(ContainerCodec.Read(template).CatalogJson)!;

            bundle["entries"]!.AsArray().Add(new JsonObject
            {
                ["uid"] = "uid_preview", ["path"] = "host/scene.html", ["mediaType"] = "text/html",
                ["lines"] = JsonSerializer.SerializeToNode(source.Split('\n'))
            });

            var html = Encoding.UTF8.GetBytes(ContainerCodec.Write(ContainerCodec.ReadCatalog(bundle.ToJsonString())));
            var copy = SourcePreviewFile.Create(html, "uid_preview", root);
            Check(Path.GetFileName(copy) == "scene.html.txt", "Source preview always opens as text, including HTML/scripts");
            Check(File.ReadAllBytes(copy).SequenceEqual(Encoding.UTF8.GetBytes(source)), "Source preview preserves exact bytes and final-newline state");

            var second = SourcePreviewFile.Create(html, "uid_preview", root);
            Check(copy != second, "Source preview creates independent temporary copies");
        }

        private static void Check(bool condition, string message)
        {
            if (condition == false)
                throw new InvalidOperationException(message);

            Console.WriteLine("PASS " + message);
        }
    }
}
