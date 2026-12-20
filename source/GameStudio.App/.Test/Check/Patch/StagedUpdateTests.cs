using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using GameStudio.Engine;

namespace GameStudio.App
{
    internal static class StagedUpdateTests
    {
        private const string Patch = "*** Begin Patch\n*** Add File: agents_docs/ready.md\n+Ready update\n*** End Patch\n";

        public static async Task RunAsync(string root)
        {
            var folder = NativeProjectFixture.Create(root, "staged");
            var workspace = Directory.GetParent(folder)!.Parent!.Parent!.FullName;
            using var files = new ProjectFilesProxy(folder);
            using var gate = new SemaphoreSlim(1, 1);

            var packet = new ProjectPacketDto(Array.Empty<string>(), "Create a note", "", "diff-ready", files.ActiveProjectName)
            {
                ActivityId = "ready-fixture", OutgoingFormat = "v4a"
            };

            var validator = new Validator();
            var source = new Source();
            var initial = File.ReadAllBytes(Path.Combine(folder, "game.html"));
            using (var import = new DiffImportSession(source, validator, files, new AppLog(workspace), "Fixture agent", gate))
            {
                var ready = Ready(import);
                var running = import.RunAsync(packet);
                await ready.WaitAsync(TimeSpan.FromSeconds(12));

                await Task.Delay(2200);

                Check(validator.Applied == 0 && running.IsCompleted == false, "Detection never applies before approval");
                Check(import.IsBusy && import.IsListening == false && import.AcceptsClipboard == false, "Ready remains pending without polling or accepting another response");
                Check(!import.OfferClipboardCandidates(packet.DiffId, new[] { Patch.Replace("ready.md", "other.md") })
                    && !import.OfferClipboardCandidates(packet.DiffId, new[] { "broken patch" }) && import.Pending?.Body == Patch,
                    "Neither a second valid response nor a bad response replaces a ready update");
                Check(gate.CurrentCount == 1, "Ready does not retain the application semaphore");
                Check(initial.SequenceEqual(File.ReadAllBytes(Path.Combine(folder, "game.html"))), "Staging leaves the current game untouched");

                Check(import.Pending?.Body == Patch && import.Pending.OutgoingFormat == packet.OutgoingFormat,
                    "Ready holds the exact patch and requested format in memory");
                import.Cancel();
                await running.WaitAsync(TimeSpan.FromSeconds(5));

            }

            var cancelPacket = packet with { ActivityId = "cancel-before-commit", DiffId = "diff-cancel-before-commit" };
            var cancelValidator = new Validator();
            using (var canceled = new DiffImportSession(new Source(), cancelValidator, files, new AppLog(workspace), "Cancel before commit", gate))
            {
                var ready = Ready(canceled);
                var running = canceled.RunAsync(cancelPacket);
                await ready.WaitAsync(TimeSpan.FromSeconds(12));

                await gate.WaitAsync();

                try
                {
                    Check(canceled.RequestApply(), "Explicit Apply can wait for an occupied application gate");
                    canceled.Cancel();
                }
                finally
                {
                    gate.Release();
                }
                await running.WaitAsync(TimeSpan.FromSeconds(8));

                Check(cancelValidator.Applied == 0, "Cancellation admitted before the commit gate prevents the queued write");
            }

            using (var discovery = new DiffImportSession(new Source(), validator, files, new AppLog(workspace), "Fixture agent", gate))
            {
                var ready = Ready(discovery);
                var running = discovery.RunValidatedAsync(packet, Patch);
                await ready.WaitAsync(TimeSpan.FromSeconds(12));

                Check(validator.Applied == 0 && discovery.IsListening == false, "Discovery awaits explicit approval");
                Check(discovery.RequestApply() && discovery.RequestApply() == false, "Only one explicit Apply is admitted");
                await running.WaitAsync(TimeSpan.FromSeconds(12));

                Check(validator.Applied == 1 && validator.Checked >= 2, "Apply revalidates before exactly one write");
            }

            validator = new Validator();
            var changedPacket = packet with { ActivityId = "changed-fixture", DiffId = "diff-changed" };
            using (var import = new DiffImportSession(new Source { Body = Patch.Replace("ready.md", "changed.md", StringComparison.Ordinal) }, validator, files, new AppLog(workspace), "Fixture agent", gate))
            {
                var ready = Ready(import);
                var rejected = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                import.ChangedEvt += (phase, _) => { if (phase == DiffImportPhaseEnum.Rejected) rejected.TrySetResult(true); };
                var running = import.RunAsync(changedPacket);
                await ready.WaitAsync(TimeSpan.FromSeconds(12));
                validator.Valid = false;
                import.RequestApply();
                await rejected.Task.WaitAsync(TimeSpan.FromSeconds(12));

                Check(validator.Applied == 0 && import.IsListening == false, "An Apply rejection does not resume agent listening or write");
                import.Cancel();
                await running.WaitAsync(TimeSpan.FromSeconds(5));
            }

            var directory = Directory.CreateDirectory(Path.Combine(folder, "state", "pending"));
            Check(directory.GetFiles().Length == 0, "Ready, rejection and close leave no pending files");
            var record = Path.Combine(directory.FullName, "old.xml");
            var unrelated = Path.Combine(directory.FullName, "other.xml");
            File.WriteAllText(record, "<PendingUpdate version='1' id='old'><Body>old</Body></PendingUpdate>");
            File.WriteAllText(unrelated, "<Other />");
            await ObsoleteUpdateCleanup.RemoveAsync(new FileProjectStorage(folder));
            Check(!File.Exists(record) && File.Exists(unrelated), "Cleanup retires only obsolete Studio updates");
        }

        private static Task Ready(DiffImportSession import)
        {
            var ready = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            import.ChangedEvt += (phase, _) => { if (phase == DiffImportPhaseEnum.Ready) ready.TrySetResult(true); };

            return ready.Task;
        }

        private static void Check(bool condition, string message)
        {
            if (condition == false)
                throw new InvalidOperationException(message);

            Console.WriteLine("PASS " + message);
        }

        private sealed class Source : IDiffResponseSource
        {
            public string Body { get; init; } = Patch;
            public Task<string?> ReadDiffAsync(string id, CancellationToken cancellation)
                => Task.FromResult<string?>(Body);
            public Task StopDiffWatchAsync(string id)
                => Task.CompletedTask;
        }

        private sealed class Validator : IDiffCandidateValidator
        {
            public int Applied { get; private set; }
            public int Checked { get; private set; }
            public bool Valid { get; set; } = true;

            public Task<DiffValidationDto> ValidateDiffAsync(string id, string body, CancellationToken cancellation)
            {
                Checked++;

                return Task.FromResult(new DiffValidationDto(Valid, "Source changed", "{}"));
            }

            public Task<string> ApplyDiffAsync(string id, string body, string project)
            {
                Applied++;

                return Task.FromResult("Applied");
            }
        }
    }
}
