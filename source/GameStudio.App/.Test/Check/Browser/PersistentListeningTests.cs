using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Xml;
using GameStudio.Core.Response;

namespace GameStudio.App
{
    internal static class PersistentListeningTests
    {
        private const string Patch = "example.js\n<<<<<<< SEARCH\nold\n=======\nnew\n>>>>>>> REPLACE\n";

        public static async Task RunObservationChecksAsync(string root)
        {
            RejectedFaultNoticeTests.Run();
            var game = NativeProjectFixture.Create(root, "patch-observation");
            using var files = new ProjectFilesProxy(game);
            NativeProjectFixture.Connect(files);
            using var gate = new SemaphoreSlim(1, 1);
            var packet = new ProjectPacketDto(Array.Empty<string>(), "task", "", "diff-observation-tests", files.ActiveProjectName);

            await CheckHistoricalFaultsAsync(root);

            await CheckInstructionExamplesAsync(files, root, packet, gate);
        }

        public static async Task RunAsync(ProjectFilesProxy files, string workspace, byte[] corpus)
        {
            RejectedFaultNoticeTests.Run();

            await CheckCancellationDrainAsync(files, workspace);

            await CheckEarlyValidationAsync(files, workspace);

            var id = files.ListenerId("meta-ai");
            Check(id == files.ListenerId("meta-ai") && id != files.ListenerId("claude"), "Routing identity is stable per game and catalog agent");
            Check(id.StartsWith("diff-", StringComparison.Ordinal), "Stable binding identity retains its standard diff prefix");

            // Capture after binding so the export has a real private routing ID to exclude.
            var exported = Encoding.UTF8.GetString(files.CaptureExport());
            Check(exported.Contains("studio/studio-state.xml", StringComparison.Ordinal) == false
                && exported.Contains(id, StringComparison.Ordinal) == false,
                "Source corpus excludes private Studio metadata and the agent binding");
            using (var reopened = new ProjectFilesProxy(Path.GetDirectoryName(files.ActiveGamePath)!))
                Check(reopened.ListenerId("meta-ai") == id, "Routing identity survives reopening the project");

            var metadata = Path.Combine(Path.GetDirectoryName(files.ActiveGamePath)!, "studio", "studio-state.xml");
            var original = File.ReadAllBytes(metadata);

            try
            {
                File.WriteAllText(metadata, "<!DOCTYPE x [<!ENTITY e SYSTEM 'file:///unread-fixture'>]><Listeners>&e;</Listeners>");
                Rejects<XmlException>(() => files.ListenerId("meta-ai"));
                File.WriteAllText(metadata, "<StudioState version='1'><Listeners><Agent id='meta-ai' uid='invalid'/></Listeners></StudioState>");
                Rejects<InvalidDataException>(() => files.ListenerId("meta-ai"));
                Check(File.ReadAllText(metadata).Contains("uid='invalid'", StringComparison.Ordinal), "Invalid listener metadata is preserved instead of being reset");
            }
            finally
            {
                File.WriteAllBytes(metadata, original);
            }

            var template = File.ReadAllText(Path.Combine(workspace, "Data", "Agent", "Prompt", "project-prompt.txt"));
            var first = ProjectTransfer.CreateInstructions(corpus, "First task", template, false, id);
            var second = ProjectTransfer.CreateInstructions(corpus, "Second task", template, false, id);
            Check(first.DiffId == id && second.DiffId == id && first.RequestId != second.RequestId,
                "Consecutive posts reuse the binding UID without reusing activity identity");

            using var gate = new SemaphoreSlim(1, 1);
            var clock = new NoticeClock();
            var source = new Source();
            var validator = new Validator();
            var packet = new ProjectPacketDto(Array.Empty<string>(), "prompt", "", id, files.ActiveProjectName);
            using (var import = new DiffImportSession(source, validator, files, new AppLog(workspace), "Fixture", gate, clock))
            {
                var rejection = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                var duplicate = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);

                import.ChangedEvt += (phase, message) =>
                {
                    if (phase == DiffImportPhaseEnum.Rejected)
                        rejection.TrySetResult(true);
                    if (message.StartsWith("Identical patch received again.", StringComparison.Ordinal))
                        duplicate.TrySetResult(message);
                };

                source.Values = new[] { Patch + "invalid" };
                var running = RunWithApprovalAsync(import, packet);
                await rejection.Task.WaitAsync(TimeSpan.FromSeconds(12));
                Check(import.IsBusy && import.AcceptsClipboard && running.IsCompleted == false && source.Stopped == false,
                    "Rejected patch retains page and clipboard listening until explicitly stopped");
                var checkedBefore = validator.Checked;
                await Task.Delay(2300);
                Check(validator.Checked == checkedBefore, "Repeated identical rejection is not revalidated against unchanged source");
                Check(import.OfferClipboardCandidates(id, new[] { Patch + "invalid" }), "An identical rejected patch can be copied again explicitly");
                var suppressionLogged = await WaitForSuppressionLogAsync(workspace);
                Check(duplicate.Task.IsCompleted == false, "A quick clipboard copy of the HTML rejection does not publish a second fault");
                Check(suppressionLogged, "Cross-route suppression retains a dedicated correlated diagnostic decision");
                clock.Advance(TimeSpan.FromSeconds(31));
                import.OfferClipboardCandidates(id, new[] { Patch + "invalid" });

                await Task.Delay(2300);
                Check(duplicate.Task.IsCompleted == false && validator.Checked == checkedBefore,
                    "Identical clipboard repost faults stay suppressed beyond the former time window");

                var rejectionLogs = Directory.EnumerateFiles(Path.Combine(workspace, "logs"), "log-*.txt").Select(File.ReadAllText).ToArray();
                Check(rejectionLogs.Any(text => text.Contains("identical-patch-faults-disabled", StringComparison.Ordinal)
                    && text.Contains("sourceSha256", StringComparison.Ordinal) && text.Contains("clipboard", StringComparison.Ordinal)),
                    "Suppressed repeats retain content/source identities and the observed clipboard route in diagnostics");

                Check(import.OfferClipboardCandidates(id, new[] { Patch, Patch }), "A correction can arrive through the clipboard on the same listener");
                await running.WaitAsync(TimeSpan.FromSeconds(12));
                Check(validator.Applied == 1 && source.Stopped && import.IsBusy == false, "A corrected patch applies once and success stops listening");
                Check(validator.Id == "diff-" + Hash(Patch) && validator.Id != id, "History identity is distinct from permanent routing identity");
            }

            await CheckHistoricalFaultsAsync(workspace);

            await CheckGroupedFaultsAsync(files, workspace, packet, gate);

            await CheckApplyingCancellationAsync(files, workspace, packet, gate);

            await CheckRejectionEvidenceStagesAsync(files, workspace, packet, gate);

            await CheckInstructionExamplesAsync(files, workspace, packet, gate);

            var persisted = files.WasPatchApplied(Hash(Patch));
            Check(persisted, "Applied fingerprint is persisted outside undoable game/history content");

            source = new Source { Values = new[] { Patch, Patch + "\n", Patch.Replace("\n", "\r\n", StringComparison.Ordinal),
                Patch + "GAMESTUDIO_DIFF_SUMMARY: Different history wording.\n" } };

            validator = new Validator();
            using (var import = new DiffImportSession(source, validator, files, new AppLog(workspace), "Fixture", gate))
            {
                var running = RunWithApprovalAsync(import, packet);
                await Task.Delay(2400);
                Check(validator.Checked == 0 && validator.Applied == 0, "Browser/download/clipboard replay and Undo cannot reapply a received patch");
                import.Cancel();
                await running.WaitAsync(TimeSpan.FromSeconds(5));
                Check(import.IsBusy == false && source.Stopped, "Cancel stops exactly this listener");
            }

            var next = Patch.Replace("\nnew\n", "\nnext\n", StringComparison.Ordinal);
            var labelledNext = next + "GAMESTUDIO_DIFF_SUMMARY: Improve the next scene edit.\n";
            source = new Source { Values = new[] { Patch + "invalid", labelledNext } };
            validator = new Validator();
            using (var import = new DiffImportSession(source, validator, files, new AppLog(workspace), "Fixture", gate))
            {
                await RunWithApprovalAsync(import, packet).WaitAsync(TimeSpan.FromSeconds(12));
                Check(validator.Applied == 1 && validator.Id == "diff-" + Hash(next), "An invalid copy never blocks a later independent valid response");
                Check(validator.AppliedPatch == labelledNext, "Summary metadata reaches canonical application without affecting edit identity");
            }

            var restartPatch = Patch.Replace("\nnew\n", "\nrestart\n", StringComparison.Ordinal);
            source = new Source();
            using (var import = new DiffImportSession(source, new Validator(), files, new AppLog(workspace), "Fixture", gate))
            {
                var running = RunWithApprovalAsync(import, packet);
                import.Cancel();
                await running;
            }

            source.Values = new[] { restartPatch };
            validator = new Validator();
            using (var restarted = new DiffImportSession(source, validator, files, new AppLog(workspace), "Fixture", gate))
            {
                await RunWithApprovalAsync(restarted, packet).WaitAsync(TimeSpan.FromSeconds(12));
                Check(validator.Applied == 1, "Restart accepts a response produced while the listener was canceled");
            }

            var model = new DiffActivityModel();
            model.Begin("task", "Meta", "Game", "Move trees");
            model.SetState("task", DiffImportPhaseEnum.Rejected, "Patch rejected · logs/log-fixture.txt");
            Check(model.Snapshot().Single().FinishedAt == null && model.Snapshot().Single().Error != null,
                "Rejected activity retains an error and remains unfinished");
            Check(model.Dismiss("task") == false, "An actively rejected listener cannot be dismissed without cancellation");
            model.SetState("task", DiffImportPhaseEnum.Canceled, "Canceled");
            Check(model.Snapshot().Single().LogPath == "logs/log-fixture.txt", "Cancel retains the separate error log for a rejected patch");

            source = new Source { FailRead = true };
            validator = new Validator();
            using (var import = new DiffImportSession(source, validator, files, new AppLog(workspace), "Fixture", gate))
            {
                var failed = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

                import.ChangedEvt += (phase, _) =>
                {
                    if (phase == DiffImportPhaseEnum.Rejected)
                        failed.TrySetResult(true);
                };

                var running = RunWithApprovalAsync(import, packet);
                await failed.Task.WaitAsync(TimeSpan.FromSeconds(12));
                source.FailRead = false;
                source.Values = new[] { Patch.Replace("\nnew\n", "\nrecovered-read\n", StringComparison.Ordinal) };
                await running.WaitAsync(TimeSpan.FromSeconds(12));
                Check(validator.Applied == 1, "A temporary reader failure keeps listening and recovers without Restart");
            }

            var uncertain = Patch.Replace("\nnew\n", "\nuncertain\n", StringComparison.Ordinal);
            source = new Source { Values = new[] { uncertain } };
            validator = new Validator { FailApply = true };
            using (var import = new DiffImportSession(source, validator, files, new AppLog(workspace), "Fixture", gate))
            {
                var failed = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

                import.ChangedEvt += (phase, _) =>
                {
                    if (phase == DiffImportPhaseEnum.Rejected)
                        failed.TrySetResult(true);
                };

                var running = RunWithApprovalAsync(import, packet);
                await failed.Task.WaitAsync(TimeSpan.FromSeconds(12));

                await Task.Delay(2300);
                Check(import.IsBusy && import.IsListening == false && import.CanApply == false && validator.Applied == 1,
                    "An unconfirmed application stays available without listening or repeating that write");
                import.Cancel();
                await running.WaitAsync(TimeSpan.FromSeconds(5));
            }
        }

        private static async Task CheckHistoricalFaultsAsync(string workspace)
        {
            var folder = NativeProjectFixture.Create(workspace, "historical-notices");
            using var files = new ProjectFilesProxy(folder);
            NativeProjectFixture.Connect(files);
            using var gate = new SemaphoreSlim(1, 1);
            var packet = new ProjectPacketDto(Array.Empty<string>(), "task", "", "diff-history-notices", files.ActiveProjectName);
            var body = Patch.Replace("new", "historical-body", StringComparison.Ordinal);
            var first = new Validator();
            first.InvalidHashes.Add(Hash(body));
            using (var import = new DiffImportSession(new Source { Values = new[] { body } }, first,
                files, new AppLog(workspace), "History", gate))
            {
                var fault = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

                import.ChangedEvt += (phase, _) =>
                {
                    if (phase == DiffImportPhaseEnum.Rejected)
                        fault.TrySetResult(true);
                };

                var running = import.RunAsync(packet);
                await fault.Task.WaitAsync(TimeSpan.FromSeconds(12));
                import.Cancel();

                await running.WaitAsync(TimeSpan.FromSeconds(5));
            }

            var before = files.CaptureSource().CopyHtml();
            File.AppendAllText(files.ActiveGamePath, "\n<!-- isolated history notification source change -->");
            Check(files.CaptureSource().CopyHtml().SequenceEqual(before) == false,
                "Historical notification regression changes the actual isolated game source");
            var second = new Validator();
            second.InvalidHashes.Add(Hash(body));
            var source = new Source { Values = new[] { body }, NewObservation = true };
            using (var import = new DiffImportSession(source, second, files, new AppLog(workspace), "History", gate))
            {
                var fault = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

                import.ChangedEvt += (phase, _) =>
                {
                    if (phase == DiffImportPhaseEnum.Rejected)
                        fault.TrySetResult(true);
                };

                var running = import.RunAsync(packet);
                await source.WaitForPollAfterAsync(second, 1);
                Check(second.Checked == 1 && fault.Task.IsCompleted == false,
                    "A remounted old patch is revalidated after source/request changes without another fault");
                source.Values = new[] { body + "different-invalid" };
                await fault.Task.WaitAsync(TimeSpan.FromSeconds(12));
                Check(second.Checked == 2, "A different faulty patch still reports normally after historical suppression");
                import.Cancel();

                await running.WaitAsync(TimeSpan.FromSeconds(5));
            }

            var accepting = new Validator();

            using var corrected = new DiffImportSession(new Source { Values = new[] { body } }, accepting,
                files, new AppLog(workspace), "History", gate);

            await RunWithApprovalAsync(corrected, packet).WaitAsync(TimeSpan.FromSeconds(12));
            Check(accepting.Applied == 1,
                "A previously rejected body can become valid and apply; notification history never grants or denies acceptance");
        }

        private static async Task CheckInstructionExamplesAsync(ProjectFilesProxy files, string workspace,
            ProjectPacketDto packet, SemaphoreSlim gate)
        {
            var examples = InstructionExamples.Read(packet.DiffId);
            var formatExample = examples.Single(value => value.StartsWith("*** Begin Patch", StringComparison.Ordinal));
            var bookendExample = "```\n\nIts last content line must be exactly:\n\n```\n";

            var instruction = "# Instructions\n## Required bookends — copy these exact lines\n"
                + Mark(bookendExample) + "\n## Format example\n" + Mark(formatExample) + "\n## Delivery\nOther text";

            var path = Path.Combine(workspace, "outgoing-instruction.txt");
            File.WriteAllText(path, instruction);
            var outgoingPacket = new ProjectPacketDto(new[] { path }, "task", path, packet.DiffId, packet.ProjectName);
            var source = new Source { Values = new[] { instruction } };
            var validator = new Validator();
            foreach (var example in examples)
                validator.InvalidHashes.Add(Hash(example));

            validator.InvalidHashes.Add(Hash(bookendExample));

            var rejected = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            using var import = new DiffImportSession(source, validator, files, new AppLog(workspace), "Examples", gate);

            import.ChangedEvt += (phase, _) =>
            {
                if (phase == DiffImportPhaseEnum.Rejected)
                    rejected.TrySetResult(true);
            };

            var running = RunWithApprovalAsync(import, outgoingPacket);
            await source.WaitForPollAfterAsync(validator, 2);
            Check(validator.Checked == 2 && rejected.Task.IsCompleted == false && import.IsBusy,
                "Invalid format and bookend examples are checked, recognized and omitted from user faults");
            source.Values = new[] { formatExample };
            import.OfferClipboardCandidates(packet.DiffId, new[] { formatExample, bookendExample });
            await source.WaitForPollAfterAsync(validator, 2);
            Check(validator.Checked == 2 && rejected.Task.IsCompleted == false,
                "The same minimal invalid examples stay excluded across later page and clipboard reads");
            var literalExample = examples.Single(value => value.StartsWith("example.js\n<<<<<<< SEARCH", StringComparison.Ordinal));
            var doubled = "\n" + literalExample.Replace("\n", "\n\n", StringComparison.Ordinal);
            validator.InvalidHashes.Add(Hash(doubled));
            source.Values = new[] { "Game Studio activity error.\n" + Mark(doubled) };
            await source.WaitForPollAfterAsync(validator, 3);
            Check(validator.Checked == 3 && rejected.Task.IsCompleted == false,
                "Known invalid format examples echoed in feedback with doubled blank lines never create faults");
            source.Values = new[] { Patch + "agent-invalid" };
            await rejected.Task.WaitAsync(TimeSpan.FromSeconds(12));
            Check(validator.Checked == 4,
                "A unique faulty response still produces a warning even though its path is example.js");
            source.Values = new[] { Patch.Replace("\nnew\n", "\nafter-example\n", StringComparison.Ordinal) };
            await running.WaitAsync(TimeSpan.FromSeconds(12));
            Check(validator.Applied == 1, "Example exclusion never prevents a later corrected response from applying");

            var manualSource = new Source { Values = new[] { formatExample } };
            var accepts = new Validator();
            using var manual = new DiffImportSession(manualSource, accepts, files, new AppLog(workspace), "Manual", gate);
            await RunWithApprovalAsync(manual, packet).WaitAsync(TimeSpan.FromSeconds(12));
            Check(accepts.Applied == 1,
                "A valid patch identical to a format example is never discarded by the invalid-only filter");

            string Mark(string body)
                => "GAMESTUDIO_DIFF_BEGIN:" + packet.DiffId + "\n" + body
                    + "GAMESTUDIO_DIFF_END:" + packet.DiffId + "\n";
        }

        private static async Task CheckRejectionEvidenceStagesAsync(ProjectFilesProxy files, string workspace,
            ProjectPacketDto packet, SemaphoreSlim gate)
        {
            foreach (var stage in new[] { "revalidation", "commit", "validator-error", "logging-unavailable" })
            {
                var folder = Path.Combine(workspace, "evidence-" + stage);
                Directory.CreateDirectory(folder);
                if (stage == "logging-unavailable")
                    File.WriteAllText(Path.Combine(folder, "logs"), "Blocked directory");
                var body = Patch.Replace("\nnew\n", "\narchive-" + stage + "\n", StringComparison.Ordinal);
                if (stage == "logging-unavailable")
                    body += "invalid\n";

                var received = "GAMESTUDIO_DIFF_BEGIN:" + packet.DiffId + "\r\n" + body.Replace("\n", "\r\n", StringComparison.Ordinal)
                    + "GAMESTUDIO_DIFF_END:" + packet.DiffId + "\r\n";

                var source = new Source { Values = new[] { received } };

                var validator = new Validator
                {
                    RejectRevalidation = stage == "revalidation", RejectApply = stage == "commit",
                    FailValidation = stage == "validator-error"
                };

                using var import = new DiffImportSession(source, validator, files, new AppLog(folder), "Evidence stages", gate);
                var rejected = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);

                import.ChangedEvt += (phase, message) =>
                {
                    if (phase == DiffImportPhaseEnum.Rejected)
                        rejected.TrySetResult(message);
                };

                var running = RunWithApprovalAsync(import, packet);
                var report = await rejected.Task.WaitAsync(TimeSpan.FromSeconds(12));
                Check(import.IsBusy && import.AcceptsClipboard == (stage is "validator-error" or "logging-unavailable"), "Only acquisition failures remain listening during " + stage);
                import.Cancel();
                await running.WaitAsync(TimeSpan.FromSeconds(5));
                if (stage == "logging-unavailable")
                {
                    Check(report.Contains("diagnostic log unavailable", StringComparison.Ordinal), "An archive write failure does not interrupt the rejected activity");

                    continue;
                }
                var file = Directory.GetFiles(Path.Combine(folder, "logs"), "log-rejected-*.txt").First();
                using var archive = JsonDocument.Parse(File.ReadAllBytes(file));
                var evidence = archive.RootElement.GetProperty("patches")[0];
                Check(evidence.GetProperty("receivedText").GetString() == received && evidence.GetProperty("validatedText").GetString() == body,
                    "Exact received and validator text retained for " + stage);
            }
        }

        private static async Task CheckApplyingCancellationAsync(ProjectFilesProxy files, string workspace,
            ProjectPacketDto packet, SemaphoreSlim gate)
        {
            var patch = Patch.Replace("new", "settings-commit-drain", StringComparison.Ordinal);
            var release = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            var applying = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var source = new Source { Values = new[] { patch } };
            var validator = new Validator { ApplyResult = release.Task };

            using var import = new DiffImportSession(source, validator, files, new AppLog(workspace), "Commit drain", gate);

            import.ChangedEvt += (phase, _) =>
            {
                if (phase == DiffImportPhaseEnum.Applying)
                    applying.TrySetResult();
            };

            var running = RunWithApprovalAsync(import, packet);

            try
            {
                await applying.Task.WaitAsync(TimeSpan.FromSeconds(12));
                import.Cancel();
                Check(import.IsBusy && running.IsCompleted == false,
                    "Cancellation cannot abort a patch whose commit has already started");
                release.TrySetResult("Committed fixture patch");
                await running.WaitAsync(TimeSpan.FromSeconds(12));
                Check(validator.Applied == 1 && source.Stopped && import.IsBusy == false,
                    "Settings cancellation can drain a committing activity without repeating or discarding its application");
            }
            finally
            {
                release.TrySetResult("Committed fixture patch");
                import.Cancel();
                await running.WaitAsync(TimeSpan.FromSeconds(5));
            }
        }

        private static async Task CheckGroupedFaultsAsync(ProjectFilesProxy files, string workspace,
            ProjectPacketDto packet, SemaphoreSlim gate)
        {
            var borrowedOrigins = new Dictionary<string, string> { ["fixture"] = "download" };
            var captured = new DiffReadContextDto(borrowedOrigins, new DiffReadStatusDto("candidate", "{}", "fixture"));
            borrowedOrigins["fixture"] = "page-dom";
            Check(captured.Origins["fixture"] == "download", "Captured read provenance owns its immutable origin snapshot");
            Rejects<ArgumentNullException>(() => new DiffReadContextDto(null!, captured.Diagnostics));
            Rejects<ArgumentNullException>(() => new DiffReadContextDto(borrowedOrigins, null!));

            var clock = new NoticeClock();
            var borrowedNewCandidates = new List<string> { "fixture" };
            var scoped = new DiffReadContextDto(borrowedOrigins, captured.Diagnostics, borrowedNewCandidates);
            borrowedNewCandidates.Clear();
            Check(scoped.CandidateObservationAvailable && scoped.NewCandidates.SequenceEqual(new[] { "fixture" }),
                "Candidate observations own an immutable copied snapshot");

            var source = new Source { Origin = "download" };
            var validator = new Validator();
            var failures = new List<string>();

            using var import = new DiffImportSession(source, validator, files, new AppLog(workspace), "Grouped", gate, clock);

            import.ChangedEvt += (phase, message) =>
            {
                if (phase == DiffImportPhaseEnum.Rejected)
                    failures.Add(message);
            };

            string Mark(string patch)
                => "GAMESTUDIO_DIFF_BEGIN:" + packet.DiffId + "\n" + patch
                    + "GAMESTUDIO_DIFF_END:" + packet.DiffId + "\n";

            source.Values = new[] { Mark(Patch + "first-invalid\n") + Mark(Patch + "second-invalid\n") };
            var running = RunWithApprovalAsync(import, packet);
            await UntilAsync(1);
            Check(failures.Count == 1 && failures[0].Contains("Issue 1:", StringComparison.Ordinal)
                && failures[0].Contains("Issue 2:", StringComparison.Ordinal) && validator.Checked == 2,
                "Two rejected blocks from one read produce one failure containing both issues");
            var groupedLogs = Directory.GetFiles(Path.Combine(workspace, "logs"), "*.txt").Select(File.ReadAllText);
            Check(groupedLogs.Any(text => text.Contains("\"contextScopedToRead\":true", StringComparison.Ordinal)
                && text.Contains("\"route\":\"download\"", StringComparison.Ordinal)
                && text.Contains("\"issueCount\":2", StringComparison.Ordinal)
                && text.Contains("\"acquisitionCandidate\":1,\"bodyInCandidate\":2", StringComparison.Ordinal)),
                "Grouped fault logs preserve read-scoped download origins and the complete issue count");

            var evidenceFile = Directory.GetFiles(Path.Combine(workspace, "logs"), "log-rejected-*.txt")
                .OrderByDescending(File.GetLastWriteTimeUtc).First();

            using var evidenceReport = JsonDocument.Parse(File.ReadAllBytes(evidenceFile));
            var retainedPatches = evidenceReport.RootElement.GetProperty("patches");
            Check(retainedPatches.GetArrayLength() == 2
                && retainedPatches[0].GetProperty("receivedText").GetString() == source.Values[0]
                && retainedPatches[1].GetProperty("receivedText").GetString() == source.Values[0]
                && retainedPatches[0].GetProperty("validatedText").GetString() == Patch + "first-invalid\n"
                && retainedPatches[1].GetProperty("validatedText").GetString() == Patch + "second-invalid\n",
                "Grouped rejection retains the complete received envelope and each exact validator input alongside its fault report");

            Check(failures[0].Split(ActivityFeedback.CorrectionRequest).Length == 2,
                "Grouped correction feedback asks for one complete corrected patch only once");

            await Task.Delay(2300);
            Check(failures.Count == 1, "An unchanged read never repeats the grouped failure");
            var checkedBefore = validator.Checked;
            import.OfferClipboardCandidates(packet.DiffId, source.Values);
            await Task.Delay(2300);
            Check(failures.Count == 1, "HTML and clipboard versions share the same short duplicate window");
            clock.Advance(TimeSpan.FromMinutes(2));
            source.NewObservation = true;
            await Task.Delay(2300);
            Check(failures.Count == 1 && validator.Checked == checkedBefore,
                "Remounted old DOM candidates never manufacture repeated faults, even beyond the receipt window");

            clock.Advance(TimeSpan.FromSeconds(31));
            import.OfferClipboardCandidates(packet.DiffId, source.Values);
            await Task.Delay(2300);
            Check(failures.Count == 1 && validator.Checked == checkedBefore,
                "Explicit identical reposts produce no fault report or repeated validation");

            source.Values = new[] { Mark(Patch + "revised-first-invalid\n") + Mark(Patch + "second-invalid\n") };
            await UntilAsync(2);
            Check(failures.Count == 2 && failures[1].Contains("Issue 2:", StringComparison.Ordinal) == false
                && validator.Checked == checkedBefore + 1,
                "A changed response reports its new fault without attaching a suppressed old version");

            source.Values = new[] { Patch + "third-invalid\n" };
            await UntilAsync(3);
            Check(failures.Count == 3 && failures[2].Contains("Issue 2:", StringComparison.Ordinal) == false,
                "A later different response still reports its actual validation failure");
            import.Cancel();
            await running.WaitAsync(TimeSpan.FromSeconds(5));

            var separate = new Source { Values = new[] { Patch + "page-one-invalid", Patch + "page-two-invalid" } };
            var reports = new List<string>();
            using var separateImport = new DiffImportSession(separate, new Validator(), files, new AppLog(workspace), "Separate", gate);
            separate.OnRead = () => separateImport.OfferClipboardCandidates(packet.DiffId, new[] { Patch + "copy-invalid" });

            separateImport.ChangedEvt += (phase, message) =>
            {
                if (phase == DiffImportPhaseEnum.Rejected)
                    reports.Add(message);
            };

            var separateRunning = RunWithApprovalAsync(separateImport, packet);
            using (var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(12)))
            {
                while (reports.Count < 2)
                    await Task.Delay(25, timeout.Token);
            }

            Check(reports[0].Contains("Issue 2:", StringComparison.Ordinal) == false
                && reports[1].Contains("Issue 2:", StringComparison.Ordinal),
                "A simultaneous clipboard copy and completed browser read produce separate reports");
            separateImport.Cancel();
            await separateRunning.WaitAsync(TimeSpan.FromSeconds(5));

            var reverse = new Source { Values = new[] { Patch + "reverse-invalid" } };
            var reverseFailures = 0;
            using var reverseImport = new DiffImportSession(reverse, new Validator(), files, new AppLog(workspace), "Reverse receipt", gate);
            reverse.OnRead = () => reverseImport.OfferClipboardCandidates(packet.DiffId, reverse.Values);

            reverseImport.ChangedEvt += (phase, _) =>
            {
                if (phase == DiffImportPhaseEnum.Rejected)
                    reverseFailures++;
            };

            var reverseRunning = RunWithApprovalAsync(reverseImport, packet);
            using (var reverseTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(12)))
            {
                while (reverseFailures == 0)
                    await Task.Delay(25, reverseTimeout.Token);
            }

            await Task.Delay(4500);
            Check(reverseFailures == 1, "Clipboard-first and then matching HTML produce one fault, with separate read identities retained");
            reverseImport.Cancel();
            await reverseRunning.WaitAsync(TimeSpan.FromSeconds(5));

            async Task UntilAsync(int count)
            {
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(12));
                while (failures.Count < count)
                    await Task.Delay(25, timeout.Token);
            }
        }

        private static async Task CheckCancellationDrainAsync(ProjectFilesProxy files, string workspace)
        {
            using var gate = new SemaphoreSlim(1, 1);
            using var source = new HeldCancellationSource();
            var validator = new Validator();
            using var import = new DiffImportSession(source, validator, files, new AppLog(workspace), "Cancellation fixture", gate);
            var otherSource = new Source();
            using var other = new DiffImportSession(otherSource, new Validator(), files, new AppLog(workspace), "Unaffected fixture", gate);
            var otherRunning = other.RunAsync(new ProjectPacketDto(Array.Empty<string>(), "other prompt", "", "diff-other-listener", files.ActiveProjectName));
            var packet = new ProjectPacketDto(Array.Empty<string>(), "prompt", "", "diff-cancel-drain", files.ActiveProjectName);
            var running = import.RunAsync(packet);

            try
            {
                await source.Started.Task.WaitAsync(TimeSpan.FromSeconds(8));
                var clock = Stopwatch.StartNew();
                import.Cancel();
                import.Cancel();
                clock.Stop();

                Check(clock.Elapsed < TimeSpan.FromSeconds(1) && import.IsBusy == false,
                    "Cancel closes admission promptly without waiting for token callbacks");
                await source.CallbackEntered.Task.WaitAsync(TimeSpan.FromSeconds(8));

                Check(running.IsCompleted == false && source.Stopped == false,
                    "Owned cleanup waits until the deliberately blocked cancellation callback completes");
                source.Release.Set();
                await running.WaitAsync(TimeSpan.FromSeconds(8));

                Check(source.Stopped && import.ReadCleanup.IsCompleted == false && validator.Applied == 0,
                    "Watch cleanup drains without committing and retains the unfinished native read");
                source.Read.TrySetResult(null);
                await import.ReadCleanup.WaitAsync(TimeSpan.FromSeconds(8));

                Check(source.CallbackFinished, "Callback and native read lifetimes both complete before disposal");
                Check(other.IsBusy && otherRunning.IsCompleted == false && otherSource.Stopped == false,
                    "Cancelling one listener leaves the other listener running and untouched");
            }
            finally
            {
                source.Release.Set();
                source.Read.TrySetResult(null);
                import.Cancel();
                await running.WaitAsync(TimeSpan.FromSeconds(12));

                await import.ReadCleanup.WaitAsync(TimeSpan.FromSeconds(8));

                other.Cancel();
                await otherRunning.WaitAsync(TimeSpan.FromSeconds(8));
            }
        }

        private sealed class HeldCancellationSource : IDiffResponseSource, IDisposable
        {
            public TaskCompletionSource<bool> Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
            public TaskCompletionSource<bool> CallbackEntered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
            public TaskCompletionSource<string?> Read { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
            public ManualResetEventSlim Release { get; } = new();
            public bool Stopped { get; private set; }
            public bool CallbackFinished { get; private set; }
            private CancellationTokenRegistration _registration;

            public Task<string?> ReadDiffAsync(string diffId, CancellationToken cancellation)
            {
                _registration = cancellation.Register(() =>
                {
                    CallbackEntered.TrySetResult(true);
                    Release.Wait(TimeSpan.FromSeconds(10));
                    CallbackFinished = true;
                });

                Started.TrySetResult(true);

                return Read.Task;
            }

            public Task StopDiffWatchAsync(string diffId)
            {
                Stopped = true;

                return Task.CompletedTask;
            }

            public void Dispose()
            {
                Release.Set();
                _registration.Dispose();
                Release.Dispose();
            }
        }

        private sealed class NoticeClock : TimeProvider
        {
            private long _timestamp;
            public override long TimestampFrequency
                => TimeSpan.TicksPerSecond;

            public override long GetTimestamp()
                => _timestamp;

            public void Advance(TimeSpan elapsed)
                => _timestamp += elapsed.Ticks;
        }

        private sealed class Source : IDiffResponseSource, IDiffResponseCandidates, IDiffReadContextSource
        {
            public IReadOnlyList<string> Values { get; set; } = Array.Empty<string>();
            public bool Stopped { get; private set; }
            public bool FailRead { get; set; }
            public Action? OnRead { get; set; }
            public string Origin { get; set; } = "page-dom";
            public bool NewObservation { get; set; }
            private int _polls;

            // Wait for the input to be processed and the listener to poll again. A timer alone
            // can expire during a disk write, before the candidate has even been validated.
            public async Task WaitForPollAfterAsync(Validator validator, int expected)
            {
                var initial = Volatile.Read(ref _polls);
                var clock = Stopwatch.StartNew();
                while (clock.Elapsed < TimeSpan.FromSeconds(12))
                {
                    if (Volatile.Read(ref _polls) >= initial + 2 && validator.Checked >= expected)
                        return;

                    await Task.Delay(50);
                }

                throw new TimeoutException(
                    $"Expected {expected} validations and another poll. Observed {validator.Checked} validations and {_polls - initial} polls.");
            }

            private DiffReadContextDto? _context;

            public Task<string?> ReadDiffAsync(string diffId, CancellationToken cancellation)
                => Task.FromResult(Values.FirstOrDefault());

            public Task<IReadOnlyList<string>> ReadDiffCandidatesAsync(string diffId, CancellationToken cancellation)
            {
                Interlocked.Increment(ref _polls);
                var onRead = OnRead;
                OnRead = null;
                onRead?.Invoke();

                _context = new DiffReadContextDto(
                    Values.Distinct(StringComparer.Ordinal).ToDictionary(value => value, _ => Origin, StringComparer.Ordinal),
                    new DiffReadStatusDto("candidate", "{\"artifactNewResponses\":0,\"downloadNewLinks\":0}", "fixture"),
                    NewObservation
                        ? Values
                        : null);

                return FailRead
                    ? Task.FromException<IReadOnlyList<string>>(new IOException(
                        "Fixture reader temporarily unavailable"))
                    : Task.FromResult(Values);
            }

            public DiffReadContextDto? GetReadContext(string diffId)
                => _context;

            public Task StopDiffWatchAsync(string diffId)
            {
                Stopped = true;

                return Task.CompletedTask;
            }
        }

        private static async Task CheckEarlyValidationAsync(ProjectFilesProxy files, string workspace)
        {
            using var gate = new SemaphoreSlim(1, 1);
            var source = new Source { Values = new[] { Patch.Replace("new", "timing-new", StringComparison.Ordinal) } };
            var validator = new Validator { ValidatesDuringApply = true, HoldValidation = true };
            using var import = new DiffImportSession(source, validator, files, new AppLog(workspace), "Timing fixture", gate);
            var packet = new ProjectPacketDto(Array.Empty<string>(), "prompt", "", "diff-timing", files.ActiveProjectName);
            var validating = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

            import.ChangedEvt += (phase, message) =>
            {
                if (phase == DiffImportPhaseEnum.Processing && message == "Validating patch")
                    validating.TrySetResult(true);
            };

            var running = RunWithApprovalAsync(import, packet);

            try
            {
                await validating.Task.WaitAsync(TimeSpan.FromSeconds(8));
                Check(validator.Applied == 0, "Validating patch is published before slow validation finishes");
                validator.ValidationRelease.TrySetResult(true);
                await running.WaitAsync(TimeSpan.FromSeconds(8));
                Check(validator.Checked == 1 && validator.Applied == 1,
                    "Atomic apply validators avoid a redundant pre-apply validation pass");
            }
            finally
            {
                validator.ValidationRelease.TrySetResult(true);
                import.Cancel();
                await running.WaitAsync(TimeSpan.FromSeconds(5));
            }
        }

        // These existing cases exercise the pipeline after an explicit simulated Apply click.
        private static Task RunWithApprovalAsync(DiffImportSession import, ProjectPacketDto packet)
        {
            import.ChangedEvt += (phase, _) =>
            {
                if (phase == DiffImportPhaseEnum.Ready)
                    import.RequestApply();
            };

            return import.RunAsync(packet);
        }

        private sealed class Validator : IDiffCandidateValidator
        {
            public bool ValidatesDuringApply { get; init; }
            public bool HoldValidation { get; init; }
            public TaskCompletionSource<bool> ValidationRelease { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
            private int _checked;
            public int Checked
                => Volatile.Read(ref _checked);
            public int Applied { get; private set; }
            public string? Id { get; private set; }
            public string? AppliedPatch { get; private set; }
            public bool FailApply { get; init; }
            public Task<string>? ApplyResult { get; init; }
            public bool RejectRevalidation { get; init; }
            public bool RejectApply { get; init; }
            public bool FailValidation { get; init; }
            public HashSet<string> InvalidHashes { get; } = new(StringComparer.Ordinal);

            public async Task<DiffValidationDto> ValidateDiffAsync(string diffId, string patch, CancellationToken cancellation)
            {
                Interlocked.Increment(ref _checked);
                if (HoldValidation)
                    await ValidationRelease.Task.WaitAsync(cancellation);
                if (FailValidation)
                    throw new IOException(
                        "Fixture validator unavailable");
                if (RejectRevalidation && Checked > 1)
                    return new DiffValidationDto(false, "Fixture changed before apply", "{}");

                return new DiffValidationDto(InvalidHashes.Contains(Hash(patch)) == false && patch.TrimEnd('\n').EndsWith("invalid", StringComparison.Ordinal) == false,
                    "Fixture context mismatch", "{\"code\":\"invalid-patch\"}");
            }

            public Task<string> ApplyDiffAsync(string diffId, string patch, string projectName)
            {
                Id = diffId;
                AppliedPatch = patch;
                Applied++;
                if (RejectApply)
                {
                    var error = new InvalidDataException(
                        "Fixture content rejected before commit");

                    error.Data["contentRejected"] = true;

                    return Task.FromException<string>(error);
                }
                if (FailApply)
                    return Task.FromException<string>(new IOException(
                        "Fixture application acknowledgement unavailable"));
                if (ApplyResult != null)
                    return ApplyResult;

                return Task.FromResult("Applied fixture patch");
            }
        }

        private static async Task<bool> WaitForSuppressionLogAsync(string workspace)
        {
            var clock = Stopwatch.StartNew();
            while (clock.Elapsed < TimeSpan.FromSeconds(12))
            {
                if (Directory.GetFiles(Path.Combine(workspace, "logs"), "log-*.txt").Select(File.ReadAllText)
                    .Any(text => text.Contains("Category: diff-repeat-suppressed", StringComparison.Ordinal)
                        && text.Contains("\"route\":\"clipboard\"", StringComparison.Ordinal)
                        && text.Contains("identical-patch-faults-disabled", StringComparison.Ordinal)))
                    return true;
                await Task.Delay(100);
            }

            return false;
        }

        private static string Hash(string text)
            => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(PatchResponse.WithoutSummary(text).TrimEnd('\n')))).ToLowerInvariant();

        private static void Rejects<T>(Action action) where T : Exception
        {
            try
            {
                action();
            }
            catch (T)
            {
                return;
            }

            throw new InvalidOperationException(
                "Invalid listener metadata was accepted.");
        }

        private static void Check(bool condition, string message)
        {
            if (condition == false)
                throw new InvalidOperationException(message);

            Console.WriteLine("PASS " + message);
        }
    }
}
