using System;
using System.Text.Json;
using GameStudio.Engine;

namespace GameStudio.App
{
    internal static class AnchorFeedbackTests
    {
        internal static void Run()
        {
            const string source = "prefix needle suffix\nnext\n";
            const string patch = "*** Begin Patch\n*** Update File: source/example.js\n@@ needle\n-next\n+changed\n*** End Patch";
            PatchRejectedException? rejected = null;

            try
            {
                TextPatcher.ApplyV4a(source, V4aParser.Parse(patch).Operations[0]);
            }
            catch (PatchRejectedException error)
            {
                rejected = error;
            }

            if (rejected == null)
                throw new InvalidOperationException(
                    "A partial-line anchor was accepted.");

            var diagnostic = JsonSerializer.Serialize(new
            {
                code = rejected.Diagnostic.Code,
                path = rejected.Diagnostic.Path,
                block = rejected.Diagnostic.Block,
                hunk = rejected.Diagnostic.Hunk,
                responseLine = rejected.Diagnostic.ResponseLine,
                sourceLine = rejected.Diagnostic.SourceLine,
                sourceEndLine = rejected.Diagnostic.SourceEndLine,
                matches = rejected.Diagnostic.Matches
            });

            var model = new DiffActivityModel();
            model.Begin("anchor-feedback", "Example agent", "Example game", "Keep the task active.");
            model.SetState("anchor-feedback", DiffImportPhaseEnum.Rejected, "Patch rejected: " + rejected.Message + "\n" + diagnostic);

            var activity = model.Snapshot()[0];
            var posted = ActivityFeedback.PostText(activity.Failures[0]);
            var copied = activity.CopyText;

            if (posted.Contains("complete physical source line", StringComparison.Ordinal) == false
                || posted.Contains("Complete source line 1 (JSON-escaped): \"prefix needle suffix\"", StringComparison.Ordinal) == false
                || posted.Contains("Source line: 1", StringComparison.Ordinal) == false
                || posted.Contains("Hunk: 1", StringComparison.Ordinal) == false
                || posted.Contains(ActivityFeedback.CorrectionRequest, StringComparison.Ordinal) == false
                || copied == null || copied.EndsWith(posted, StringComparison.Ordinal) == false)
            {
                throw new InvalidOperationException(
                    "Posted/copied feedback lost the anchor explanation, exact source line, references or correction request.");
            }

            Console.WriteLine("PASS Partial-anchor evidence survives native activity, Post to agent and Copy error rendering.");
        }
    }
}
