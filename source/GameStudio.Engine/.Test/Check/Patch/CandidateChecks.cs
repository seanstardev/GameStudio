using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using GameStudio.Core.Response;
using GameStudio.Engine;

namespace GameStudio.EngineTests
{
    internal static class CandidateChecks
    {
        private const string Binding = "diff-test-binding";

        internal static async Task RunAsync()
        {
            var container = ContainerChecks.Fixture();
            var html = Encoding.UTF8.GetBytes(ContainerCodec.Write(container));
            var policy = new CandidatePolicy(container.GameUid, Binding);
            var missing = "*** Begin Patch\n*** Update File: missing.js\n@@\n-old\n+new\n*** End Patch\n";
            var invalid = "*** Begin Patch\n*** Add File: new.js\nnot prefixed\n*** End Patch\n";
            var valid = "*** Begin Patch\n*** Update File: x.js\n@@\n-b\n+B\n*** End Patch\n";

            var faults = new[]
            {
                new ResponseCandidateDto(Wrap(missing), "page-code"),
                new ResponseCandidateDto(Wrap(invalid), "download")
            };

            var read = await policy.AssessAsync("read-1", "activity-1", html, faults, Array.Empty<string>());

            Program.Check(read.ReportFaults && read.Faults.Count == 2 && read.SelectedBody == null, "One acquisition read groups both unique faults");
            Program.Check(read.ReadId == "read-1" && read.ActivityId == "activity-1" && read.Faults[1].Origin == "download", "Fault provenance preserves acquisition and activity identity");
            var unchanged = await policy.AssessAsync("read-2", "activity-1", html, faults, Array.Empty<string>());

            Program.Check(unchanged.ReportFaults == false && unchanged.Faults.All(fault => fault.Repeated), "Unchanged polling reuses source-keyed rejection without a new warning");
            var reposted = faults.Select(item => new ResponseCandidateDto(item.Text, item.Origin, newObservation: true));
            var repeat = await policy.AssessAsync("read-3", "activity-2", html, reposted, Array.Empty<string>());

            Program.Check(repeat.ReportFaults && repeat.Faults.Count == 2 && repeat.Faults.All(fault => fault.Repeated), "Genuinely reposted identical faults remain reportable across activities");
            Program.Check(repeat.Observations.All(item => item.Decision == "identical-rejected-edits-reposted"), "Repeat logs explain why cached faults are reported again");
            var examples = InstructionExamples.Read(Binding).Select(text => new ResponseCandidateDto(Wrap(text), "page-thought"));
            var exampleRead = await policy.AssessAsync("read-4", "activity-2", html, examples, Array.Empty<string>());

            Program.Check(exampleRead.Faults.Count == 0 && exampleRead.Observations.All(item => item.Decision == "invalid-instruction-example"), "Only invalid minimal example edits are excluded across all read origins");

            var renderedExamples = InstructionExamples.Read(Binding)
                .Select(text => new ResponseCandidateDto(Wrap(text.Replace("\n", "\n\n", StringComparison.Ordinal)), "page-code"));

            var rendered = await policy.AssessAsync("read-rendered", "activity-2", html, renderedExamples, Array.Empty<string>());

            Program.Check(rendered.Faults.Count == 0 && rendered.SelectedBody == null,
                "Doubled blank lines in known invalid examples are excluded without repairing the candidate");
            var knownExample = InstructionExamples.Read(Binding).First();
            Program.Check(InstructionExamples.ComparisonText(knownExample) != InstructionExamples.ComparisonText(knownExample.Replace("example.js", "other.js", StringComparison.Ordinal)),
                "Example comparison retains exact nonempty content and paths");
            Program.Check(InstructionExamples.ComparisonText(knownExample) != InstructionExamples.ComparisonText(" " + knownExample),
                "Example comparison does not flatten indentation");

            var accepted = await policy.AssessAsync("read-5", "activity-2", html, new[]
            {
                new ResponseCandidateDto("<!DOCTYPE html><html>Not Logged In</html>", "download"),
                new ResponseCandidateDto(Wrap(valid), "page-code")
            }, Array.Empty<string>());

            Program.Check(accepted.SelectedBody == valid && accepted.Faults.Count == 0, "Nonpatch download does not delay or reject valid inline patch");
            Program.Check(accepted.Observations[0].Decision == "no-complete-matching-markers", "Nonpatch content is classified before patch validation");

            var applied = await policy.AssessAsync("read-6", "activity-3", html,
                new[] { new ResponseCandidateDto(Wrap(valid), "clipboard", newObservation: true) }, new[] { ContentIdentity.EditHash(valid) });

            Program.Check(applied.SelectedBody == null && applied.Observations.Single().Decision == "already-applied", "Persisted receipts exclude already committed edits");

            var unmarked = await policy.AssessAsync("read-7", "activity-3", html,
                new[] { new ResponseCandidateDto(valid, "download") }, Array.Empty<string>());

            Program.Check(unmarked.SelectedBody == null && unmarked.Faults.Count == 0, "Patch-named or patch-shaped downloads need exact routing evidence");

            var fragmentA = await policy.AssessAsync("read-8", "activity-3", html,
                new[] { new ResponseCandidateDto("GAMESTUDIO_DIFF_BEGIN:" + Binding + "\n" + valid, "page-code") }, Array.Empty<string>());

            var fragmentB = await policy.AssessAsync("read-9", "activity-3", html,
                new[] { new ResponseCandidateDto("GAMESTUDIO_DIFF_END:" + Binding, "page-code") }, Array.Empty<string>());

            Program.Check(fragmentA.SelectedBody == null && fragmentB.SelectedBody == null, "Fragments from separate reads never combine into a patch");
            var changed = new PatchPlanner().Plan(container, valid);
            var sourceChanged = await policy.AssessAsync("read-10", "activity-3", changed.CopyHtml(), faults, Array.Empty<string>());

            Program.Check(sourceChanged.ReportFaults && sourceChanged.Faults.All(fault => fault.Repeated == false), "Changed game source invalidates rejected-assessment cache");

            var duplicateWithEvidence = await policy.AssessAsync("read-11", "activity-4", html, new[]
            {
                new ResponseCandidateDto(Wrap(missing), "page-code"),
                new ResponseCandidateDto(Wrap(missing), "second-code-container", newObservation: true)
            }, Array.Empty<string>());

            Program.Check(duplicateWithEvidence.ReportFaults && duplicateWithEvidence.Faults.Count == 1, "Within-read deduplication preserves genuine repeat evidence from another candidate");

            await CheckInstructionExamplesAsync(policy);
        }

        private static async Task CheckInstructionExamplesAsync(CandidatePolicy policy)
        {
            // Derive neither the input nor the expected output from the example under test.
            const string simple = "export function count() {\n  return 1;\n}\n";
            const string conditional = "export function count() {\n  const enabled = true;\n\n  if (enabled) {\n    return 1;\n  }\n  return 0;\n}\n";
            var planner = new PatchPlanner();
            var formats = new HashSet<PatchFormatEnum>();

            foreach (var body in InstructionExamples.Read(Binding))
            {
                var source = body.StartsWith("*** Begin Patch", StringComparison.Ordinal)
                    ? simple
                    : conditional;

                var setup = "*** Begin Patch\n*** Add File: example.js\n+" + source.TrimEnd('\n').Replace("\n", "\n+")
                    + "\n*** Add File: example.test.js\n+assert.equal(count(), 1);\n*** End Patch\n";

                var original = planner.Plan(ContainerChecks.Fixture(), setup);
                var result = planner.Plan(original.Container, body);

                var format = result.SourceFormat
                    ?? throw new InvalidOperationException("Missing example format.");

                formats.Add(format);

                var expectedTest = format == PatchFormatEnum.V4a
                    ? "assert.equal(count(), 2);\n"
                    : "assert.equal(count(), 1);\n";

                Program.Check(result.Container.Resources.Single(item => item.Path == "example.js").Text == source.Replace("return 1;", "return 2;"),
                    format + " example preserves indentation and blank lines");
                Program.Check(result.Container.Resources.Single(item => item.Path == "example.test.js").Text == expectedTest,
                    format + " example updates the test only when advertised");
                Program.Check(result.Summary.StartsWith("Update count() to return 2", StringComparison.Ordinal),
                    format + " example retains its optional History summary");

                var real = await policy.AssessAsync("valid-example", "activity-5", original.CopyHtml(),
                    new[] { new ResponseCandidateDto(Wrap(body), "page-code") }, Array.Empty<string>());

                Program.Check(real.SelectedBody != null && real.Faults.Count == 0, "A valid edit is never suppressed merely because it resembles the maintained example");
            }

            Program.Check(formats.SetEquals(new[] { PatchFormatEnum.Aider, PatchFormatEnum.AiderExplicit, PatchFormatEnum.V4a }),
                "Every supported request format supplies an applicable routed example");
        }

        private static string Wrap(string body)
            => "GAMESTUDIO_DIFF_BEGIN:" + Binding + "\n" + body + "GAMESTUDIO_DIFF_END:" + Binding + "\n";
    }
}
