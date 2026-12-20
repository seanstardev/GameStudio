using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using GameStudio.Engine;

namespace GameStudio.App
{
    internal static class SaveFollowUpTests
    {
        internal static async Task RunAsync(string root)
        {
            EngineDiagnosticTests.Run();
            await DiagnosticIsolationTests.RunAsync(root);

            var folder = NativeProjectFixture.Create(root, "save-confirmation");
            var contentRoot = Directory.GetParent(folder)!.Parent!.Parent!.FullName;
            using var engine = await NativeProjectEngine.OpenAsync(contentRoot, "Game");
            using var release = new ManualResetEventSlim();
            var refreshBlocked = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var failure = "";
            // Saving must work even when the agent reference is unreadable.
            File.WriteAllBytes(Path.Combine(contentRoot, "Data", "Agent", "agent-reference.txt"), new byte[] { 255 });

            engine.FollowUpFailedEvt += message => failure = message;

            engine.HistoryChangedEvt += update =>
            {
                refreshBlocked.TrySetResult(true);
                if (release.Wait(TimeSpan.FromSeconds(20)) == false)
                    throw new TimeoutException(
                        "The test did not release its History refresh receiver.");
            };

            var request = StorageRequestPolicy.Parse(JsonSerializer.Serialize(new
            {
                channel = StorageRequestPolicy.Channel, sessionId = "fixture", requestId = "save",
                action = "save", kind = "data", key = "layout", expectedRevision = (string?)null,
                receipt = true, payload = new { x = 1 }
            }), "fixture")!;

            try
            {
                var saving = NativeEngineWire.StorageAsync(engine, request, true, false, true);
                await refreshBlocked.Task.WaitAsync(TimeSpan.FromSeconds(10));
                Check(!saving.IsCompleted, "Editor waits for the History refresh before receiving success");
                Check((await engine.Session.ReadAuthoredAsync()).Any(item => item.Key == "layout"),
                    "Authored data is already committed before refresh completes");
                Check(failure.Length == 0 && Directory.Exists(Path.Combine(folder, "source")) == false,
                    "Data commits without preparing agent exports or reading an invalid reference");
                var closing = engine.CloseAsync();
                Check(closing.IsCompleted == false, "Closing retains storage until its admitted background refresh drains");
                NativeProjectFixture.Rejects<InvalidOperationException>(() =>
                {
                    using var activity = engine.AdmitActivity();
                }, "Closing rejects new activities while owned refresh work drains");
                release.Set();
                var response = await saving.WaitAsync(TimeSpan.FromSeconds(10));
                using var reply = JsonDocument.Parse(JsonSerializer.Serialize(response));
                Check(reply.RootElement.GetProperty("saved").GetBoolean(), "Completed save reports success after the History refresh");
                await closing.WaitAsync(TimeSpan.FromSeconds(10));
                Check(engine.Completion.IsCompletedSuccessfully, "Closing completes after follow-up and owned project cleanup finish");
            }
            finally
            {
                release.Set();
                await engine.CloseAsync();
            }
        }

        private static void Check(bool condition, string message)
        {
            if (condition == false)
                throw new InvalidOperationException(message);

            Console.WriteLine("PASS " + message);
        }
    }
}
