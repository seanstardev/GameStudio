using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using GameStudio.Engine;

namespace GameStudio.App
{
    internal static class DiagnosticIsolationTests
    {
        private static int _checks;

        internal static async Task RunAsync(string root)
        {
            await SavesAsync(root);

            await PublicationFailureAsync(root);

            await LoggerFailuresAsync(root);
            Console.WriteLine("PASS " + _checks + " diagnostic-isolation checks.");
        }

        private static async Task SavesAsync(string root)
        {
            var folder = NativeProjectFixture.Create(root, "diagnostic-saves");
            var content = Directory.GetParent(folder)!.Parent!.Parent!.FullName;
            var before = File.ReadAllBytes(Path.Combine(folder, "game.html"));
            using var engine = await NativeProjectEngine.OpenAsync(content, "Game");
            var failures = DiagnosticFailureReporter.Failures;
            var fallbackFailures = DiagnosticFailureReporter.FallbackFailures;
            using var listener = new ThrowingListener();
            Trace.Listeners.Add(listener);

            // The logs path is a file: actual diagnostic IO fails, while game/state/user remain writable.
            File.WriteAllText(Path.Combine(content, "Workspace", "logs"), "blocked logs");

            try
            {
                var data = await SaveAsync(engine, Request("data", "layout", "{\"x\":1}", null));
                var revision = data.GetProperty("revision").GetString()!;
                Check(data.GetProperty("saved").GetBoolean(), "Data save remains successful with failed logging and fallback");
                await engine.FollowUpCompletion.WaitAsync(TimeSpan.FromSeconds(30));
                var saved = File.ReadAllBytes(Path.Combine(folder, "game.html"));
                Check(saved.SequenceEqual(before) == false && (await engine.Session.ReadAuthoredAsync()).Single().Revision == revision,
                    "Accepted Data publishes its exact revision despite diagnostic failures");
                Check((await engine.Session.ReadHistoryAsync()).Count == 1, "Successful Data save creates exactly one history record");

                var noop = await SaveAsync(engine, Request("data", "layout", "{\"x\":1}", revision));
                Check(noop.GetProperty("saved").GetBoolean() == false && File.ReadAllBytes(Path.Combine(folder, "game.html")).SequenceEqual(saved),
                    "Logging failures do not turn a no-op into a write or failure");
                var user = await SaveAsync(engine, Request("user", "slot", "{\"score\":3}", null));
                var userRevision = user.GetProperty("revision").GetString()!;
                Check((await engine.PrivateRecords.ReadAsync("user", "slot"))!.Revision == userRevision
                    && File.ReadAllBytes(Path.Combine(folder, "game.html")).SequenceEqual(saved),
                    "User save succeeds without altering authored HTML");

                await RejectAsync<RecordConflictException>(engine, Request("data", "layout", "{}", null));

                await RejectAsync<RecordConflictException>(engine, Request("user", "slot", "{}", null));

                await RejectAsync<JsonException>(engine, Request("data", "layout", "{\"x\":1e999}", revision));

                await RejectAsync<UnauthorizedAccessException>(engine, Request("data", "layout", "{}", revision), false);
                Check(File.ReadAllBytes(Path.Combine(folder, "game.html")).SequenceEqual(saved)
                    && (await engine.Session.ReadHistoryAsync()).Count == 1,
                    "Actual rejected saves remain rejected and cannot mutate HTML or history");

                using (var cancelled = new CancellationTokenSource())
                {
                    cancelled.Cancel();
                    Exception? original = null;

                    try
                    {
                        await using var watch = new EngineDiagnosticWatch(engine);

                        try
                        {
                            await engine.Session.WriteAuthoredAsync("layout", "{}", revision, cancellation: cancelled.Token);
                        }
                        catch (OperationCanceledException error)
                        {
                            original = error;
                            PoisonObservations(engine);

                            throw;
                        }
                    }
                    catch (OperationCanceledException error)
                    {
                        Check(ReferenceEquals(original, error), "Observer cleanup preserves the actual caller cancellation");
                    }

                    Check(original != null, "Cancelled save cannot be mistaken for success");
                }

                var removed = await SaveAsync(engine, Request("data", "layout", null, revision, "delete"));
                await engine.FollowUpCompletion.WaitAsync(TimeSpan.FromSeconds(30));
                Check(removed.GetProperty("deleted").GetBoolean(), "Authored deletion succeeds despite failed diagnostics");
                var deleted = File.ReadAllBytes(Path.Combine(folder, "game.html"));
                var rows = await engine.Session.ReadHistoryAsync();

                await using (var watch = new EngineDiagnosticWatch(engine))
                {
                    await engine.Session.ChangeHistoryAsync(HistoryDirectionEnum.Undo, new[] { rows[0].Name });
                    PoisonObservations(engine);
                }

                Check(File.ReadAllBytes(Path.Combine(folder, "game.html")).SequenceEqual(saved), "Undo remains byte-exact with failing final diagnostics");

                await using (var watch = new EngineDiagnosticWatch(engine))
                {
                    await engine.Session.ChangeHistoryAsync(HistoryDirectionEnum.Redo, new[] { rows[0].Name });
                    PoisonObservations(engine);
                }

                Check(File.ReadAllBytes(Path.Combine(folder, "game.html")).SequenceEqual(deleted), "Redo remains byte-exact with failing final diagnostics");
                await SaveAsync(engine, Request("user", "slot", null, userRevision, "delete"));
                Check(await engine.PrivateRecords.ReadAsync("user", "slot") == null, "User deletion is unaffected");

                var watchWithBadCancellation = new EngineDiagnosticWatch(engine);
                var stop = (CancellationTokenSource)typeof(EngineDiagnosticWatch).GetField("_stop", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(watchWithBadCancellation)!;
                using var registration = stop.Token.Register(() => throw new InvalidOperationException("Injected observer cancellation failure"));
                await watchWithBadCancellation.DisposeAsync();
                Check(true, "A failing observer cancellation callback cannot fault diagnostic cleanup");

                var watchWithBadWorker = new EngineDiagnosticWatch(engine);
                var workerField = typeof(EngineDiagnosticWatch).GetField("_worker", BindingFlags.Instance | BindingFlags.NonPublic)!;
                var originalWorker = (Task)workerField.GetValue(watchWithBadWorker)!;
                workerField.SetValue(watchWithBadWorker, Task.FromException(new IOException("Injected observer worker failure")));
                await watchWithBadWorker.DisposeAsync();

                await originalWorker.WaitAsync(TimeSpan.FromSeconds(10));
                Check(true, "A faulted diagnostic worker drains without replacing the operation outcome");
                Check(DiagnosticFailureReporter.Failures > failures && DiagnosticFailureReporter.FallbackFailures > fallbackFailures,
                    "Diagnostic and fallback failures remain observable without recursive logging");
            }
            finally
            {
                Trace.Listeners.Remove(listener);
                await engine.CloseAsync();
            }

            Check(engine.Completion.IsCompletedSuccessfully, "Shutdown drains the owned work despite diagnostic failures");
        }

        private static async Task<JsonElement> SaveAsync(NativeProjectEngine engine, StorageRequestDto request, bool editor = true)
        {
            await using var watch = new EngineDiagnosticWatch(engine);
            var result = await NativeEngineWire.StorageAsync(engine, request, true, false, editor);
            await engine.FollowUpCompletion.WaitAsync(TimeSpan.FromSeconds(30));
            PoisonObservations(engine);

            return JsonSerializer.SerializeToElement(result);
        }

        private static async Task RejectAsync<T>(NativeProjectEngine engine, StorageRequestDto request, bool editor = true) where T : Exception
        {
            Exception? original = null;

            try
            {
                await using var watch = new EngineDiagnosticWatch(engine);

                try
                {
                    await NativeEngineWire.StorageAsync(engine, request, true, false, editor);
                }
                catch (T error)
                {
                    original = error;
                    PoisonObservations(engine);

                    throw;
                }
            }
            catch (T error)
            {
                Check(ReferenceEquals(error, original), "Diagnostic cleanup preserves original " + typeof(T).Name);

                return;
            }

            throw new InvalidOperationException(
                "Expected a rejected save: " + typeof(T).Name);
        }

        private static async Task PublicationFailureAsync(string root)
        {
            var folder = NativeProjectFixture.Create(root, "diagnostic-publication");
            var content = Directory.GetParent(folder)!.Parent!.Parent!.FullName;
            using var engine = await NativeProjectEngine.OpenAsync(content, "Game");
            File.WriteAllText(Path.Combine(content, "Workspace", "logs"), "blocked logs");
            var before = File.ReadAllBytes(Path.Combine(folder, "game.html"));
            // A real sharing violation must fail the original save even if diagnostic logging also fails.
            using (var locked = new FileStream(Path.Combine(folder, "game.html"), FileMode.Open, FileAccess.Read, FileShare.Read))
                await RejectAsync<ProjectMutationException>(engine, Request("data", "layout", "{\"x\":9}", null));

            try
            {
                await engine.Session.CaptureSourceAsync();
                throw new InvalidOperationException(
                    "Failed publication unexpectedly allowed another operation.");
            }
            catch (InvalidOperationException error) when (error.Message.Contains("blocked", StringComparison.OrdinalIgnoreCase)
                || error.Message.Contains("reopen", StringComparison.OrdinalIgnoreCase))
            {
                Check(true, "Failed publication still blocks the session until recovery");
            }

            Check(File.ReadAllBytes(Path.Combine(folder, "game.html")).SequenceEqual(before)
                && File.Exists(Path.Combine(folder, "state/transition.xml")),
                "Failed publication preserves original bytes and durable recovery evidence");
            await engine.CloseAsync();
            using var recovered = await NativeProjectEngine.OpenAsync(content, "Game");
            Check((await recovered.Session.ReadAuthoredAsync()).Single().PayloadJson == "{\"x\":9}",
                "Reopen recovers the staged edit after logging/publication failure");
            await recovered.CloseAsync();
        }

        private static async Task LoggerFailuresAsync(string root)
        {
            var folder = Path.Combine(root, "diagnostic-logging");
            Directory.CreateDirectory(folder);
            var log = new AppLog(folder);
            File.WriteAllText(Path.Combine(folder, "logs"), "blocked logs");
            Check(log.TryWrite("", "message") == null && log.TryWrite("test", "") == null,
                "Malformed ordinary log arguments cannot escape the best-effort writer");
            Check(log.TryWrite("test", "message") == null, "Unavailable diagnostic storage is a failed log, not an operation exception");
            Check(await log.RecordAsync("test", "message") == null, "Queued log IO failure does not fault its completion");
            Check(await log.RecordErrorAsync("test", new IOException("primary failure")) == null,
                "Error logging failure does not replace the original error");
            await log.ErrorCompletion;
            Check(log.ErrorCompletion.IsCompletedSuccessfully, "Queued diagnostic shutdown drain completes successfully");

            var report = (FailureReportDto)typeof(FailureReportDto).GetConstructors(BindingFlags.NonPublic | BindingFlags.Instance).Single(item => item.GetParameters().Length == 3)
                .Invoke(new object?[] { "test", "not JSON", null });

            Check(log.TryWriteFailure(report, "watch", null, null, "diff-test", "test", "test") == null,
                "Malformed diagnostic JSON is isolated before file IO");
            File.Delete(Path.Combine(folder, "logs"));
            Check(log.TryWrite("test", "recovered") != null, "Normal logging can recover after the IO failure clears");
            using (var listener = new ReentrantListener())
            {
                Trace.Listeners.Add(listener);

                try
                {
                    DiagnosticFailureReporter.Report("reentrancy-test", new IOException("diagnostic failure"));
                    Check(listener.Calls == 1, "A fallback listener cannot recursively re-enter diagnostic reporting");
                }
                finally
                {
                    Trace.Listeners.Remove(listener);
                }
            }

            Check(DiagnosticFailureReporter.LastOrigin.Length <= 128 && DiagnosticFailureReporter.LastExceptionType.Length <= 256,
                "The nonrecursive failure signal remains bounded");
        }

        private static StorageRequestDto Request(string kind, string key, string? payload, string? revision, string action = "save")
        {
            var json = "{\"channel\":\"" + StorageRequestPolicy.Channel + "\",\"sessionId\":\"fixture\",\"requestId\":\"save\",\"action\":\""
                + action + "\",\"kind\":\"" + kind + "\",\"key\":\"" + key + "\",\"expectedRevision\":"
                + JsonSerializer.Serialize(revision) + ",\"receipt\":true"
                + (payload == null
                    ? ""
                    : ",\"payload\":" + payload) + "}";

            return StorageRequestPolicy.Parse(json, "fixture")!;
        }

        private static void PoisonObservations(NativeProjectEngine engine)
        {
            var diagnostics = (OperationDiagnostics)typeof(ProjectSession).GetField("_diagnostics", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(engine.Session)!;
            var queue = (Queue<OperationObservationDto>)typeof(OperationDiagnostics).GetField("_pending", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(diagnostics)!;
            var gate = typeof(OperationDiagnostics).GetField("_gate", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(diagnostics)!;

            lock (gate)
                queue.Enqueue(null!);
        }

        private static void Check(bool value, string message)
        {
            if (value == false)
                throw new InvalidOperationException(message);

            _checks++;
            Console.WriteLine("PASS " + message);
        }

        private sealed class ReentrantListener : TraceListener
        {
            internal int Calls { get; private set; }

            public override void Write(string? message)
            {
                Calls++;
                DiagnosticFailureReporter.Report("recursive-fallback", new IOException());
            }

            public override void WriteLine(string? message)
                => Write(message);
        }

        private sealed class ThrowingListener : TraceListener
        {
            public override void Write(string? message)
                => throw new InvalidOperationException(
                    "Injected fallback failure");

            public override void WriteLine(string? message)
                => throw new InvalidOperationException(
                    "Injected fallback failure");
        }
    }
}
