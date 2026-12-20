using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace GameStudio.App
{
    internal static class DiffWatchProgressTests
    {
        public static async Task RunAsync(string root)
        {
            var folder = Path.Combine(root, "progress-logs");
            Directory.CreateDirectory(folder);
            var log = new AppLog(folder);
            var trace = new DiffWatchLog(log, "binding", "Provider", "Game");
            var clock = new Clock();

            var progress = new DiffWatchProgress(log, trace.WatchId, "activity", "binding", "Game", "Provider",
                clock, TimeSpan.FromMilliseconds(10));

            for (var i = 0; i < 40; i++)
                await trace.RecordAsync("scan", "{\"nodes\":" + i + "}", "scan-" + i);

            for (var i = 0; i < 100; i++)
            {
                var number = progress.BeginRead();
                progress.EndRead(number, "partial", 0, "source-" + number, "{\"artifactIncomplete\":1}");
            }

            progress.SetState("Waiting", "acquiring-response");
            var pending = progress.BeginRead();
            clock.Advance(TimeSpan.FromMinutes(2));
            var path = Path.Combine(folder, "logs", "log-watch-" + trace.WatchId + ".txt");

            await WaitForAsync(path, value => value.GetProperty("progress").GetProperty("pendingMilliseconds").ValueKind == JsonValueKind.Number
                && value.GetProperty("progress").GetProperty("pendingMilliseconds").GetDouble() >= 120000, clock);

            using (var snapshot = Read(path))
            {
                var value = snapshot.RootElement.GetProperty("progress");
                Check(value.GetProperty("readsCompleted").GetInt32() == 100
                    && value.GetProperty("pendingRead").GetInt64() == pending,
                    "Progress continues after 32 detailed scans and identifies a stuck browser read");
                Check(value.GetProperty("lastCandidateCount").GetInt32() == 0
                    && value.GetProperty("lastSourceReadId").GetString() == "source-100",
                    "The prior completed read is retained independently of the pending read");
                Check(snapshot.RootElement.GetProperty("lastCompletedScan").GetProperty("artifactIncomplete").GetInt32() == 1,
                    "The latest bounded scanner counters remain available after detailed trace exhaustion");
            }

            progress.EndRead(pending, "candidate", 1, "source-101", "{\"candidates\":1}");
            progress.SetState("Processing", "validating-candidates");

            await WaitForAsync(path, value => value.GetProperty("progress").GetProperty("lastResult").GetString() == "candidate", clock);

            using (var snapshot = Read(path))
            {
                var value = snapshot.RootElement.GetProperty("progress");
                Check(value.GetProperty("pendingRead").ValueKind == JsonValueKind.Null
                    && value.GetProperty("readsCompleted").GetInt32() == 101
                    && value.GetProperty("stage").GetString() == "validating-candidates",
                    "A completed browser read and subsequent validation wait are distinguishable");
            }

            var stop = progress.StopAsync();
            Check(ReferenceEquals(stop, progress.StopAsync()), "Repeated progress shutdown retains one completion task");
            await stop.WaitAsync(TimeSpan.FromSeconds(3));

            using (var final = Read(path))
            {
                if (final.RootElement.GetProperty("progress").GetProperty("finished").GetBoolean() == false)
                    throw new InvalidOperationException(
                        "Missing final progress checkpoint: " + final.RootElement.GetRawText());
            }

            using (var snapshot = Read(path))
                Check(snapshot.RootElement.GetProperty("progress").GetProperty("finished").GetBoolean(),
                    "Shutdown writes a final progress snapshot and stops the heartbeat");

            var stamp = File.GetLastWriteTimeUtc(path);
            await Task.Delay(40);
            Check(File.GetLastWriteTimeUtc(path) == stamp, "A stopped activity does not keep writing heartbeats");
            Check(Directory.GetFiles(Path.Combine(folder, "logs"), "log-watch-*.txt").Length == 1
                && new FileInfo(path).Length <= 8192
                && Directory.GetFiles(Path.Combine(folder, "logs"), "*.tmp").Length == 0,
                "Heartbeat replacement retains one bounded file and no temporary-file buildup");

            var before = File.ReadAllBytes(path);
            Check(log.TryWriteProgress(trace.WatchId, new string('x', 8193)) == null
                && File.ReadAllBytes(path).SequenceEqual(before),
                "An oversized heartbeat cannot replace the previous diagnostic snapshot");

            using (var held = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None))
                Check(log.TryWriteProgress(trace.WatchId, "blocked replacement") == null,
                    "A locked progress file fails safely without touching the existing file");

            Check(Directory.GetFiles(Path.Combine(folder, "logs"), "*.tmp").Length == 0,
                "A failed replacement removes only its owned temporary file");

            var finalClock = new Clock();
            var finalId = Guid.NewGuid().ToString("N");
            var finalPath = Path.Combine(folder, "logs", "log-watch-" + finalId + ".txt");

            var finalProgress = new DiffWatchProgress(log, finalId, "final", "binding", "Game", "Provider",
                finalClock, TimeSpan.FromMilliseconds(10));

            await WaitForAsync(finalPath, _ => true, finalClock);

            using (var held = await HoldExclusiveAsync(finalPath))
            {
                var deadline = Stopwatch.StartNew();

                var backoff = typeof(DiffWatchProgress).GetField("_unavailableUntil",
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;

                while ((DateTimeOffset)backoff.GetValue(finalProgress)! <= finalClock.GetUtcNow())
                {
                    if (deadline.Elapsed > TimeSpan.FromSeconds(3))
                        throw new TimeoutException(
                            "The locked checkpoint did not enter its documented IO backoff.");

                    await Task.Delay(10);
                }
            }

            await finalProgress.StopAsync().WaitAsync(TimeSpan.FromSeconds(3));

            using (var finalSnapshot = Read(finalPath))
                Check(finalSnapshot.RootElement.GetProperty("progress").GetProperty("finished").GetBoolean(),
                    "Completion attempts its final checkpoint immediately after a transient outage, even during backoff");

            var previousContext = SynchronizationContext.Current;
            Task stopped;

            try
            {
                SynchronizationContext.SetSynchronizationContext(new NoDispatchContext());
                var other = new DiffWatchProgress(log, Guid.NewGuid().ToString("N"), "other", "binding", "Game", "Provider");
                var number = other.BeginRead();
                other.EndRead(number, "completed", 0, null, null);
                stopped = other.StopAsync();
            }
            finally
            {
                SynchronizationContext.SetSynchronizationContext(previousContext);
            }

            await stopped.WaitAsync(TimeSpan.FromSeconds(3));
            Console.WriteLine("PASS Progress serialization, file writes and shutdown do not require UI dispatch.");
        }

        private static JsonDocument Read(string path)
        {
            var deadline = Stopwatch.StartNew();
            while (true)
            {
                try
                {
                    using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);

                    return JsonDocument.Parse(stream);
                }
                catch (IOException error) when ((error.HResult & 0xffff) is 32 or 33 && deadline.ElapsedMilliseconds < 1000)
                {
                    // An atomic replacement may briefly hold a Windows sharing reservation.
                    Thread.Sleep(5);
                }
            }
        }

        private static async Task<FileStream> HoldExclusiveAsync(string path)
        {
            var deadline = Stopwatch.StartNew();
            while (true)
            {
                try
                {
                    return new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None);
                }
                catch (IOException error) when ((error.HResult & 0xffff) is 32 or 33 && deadline.ElapsedMilliseconds < 1000)
                {
                    // Acquire the deliberate outage between the worker's atomic replacements.
                    await Task.Delay(5);
                }
            }
        }

        private static async Task WaitForAsync(string path, Func<JsonElement, bool> condition, Clock clock)
        {
            var deadline = Stopwatch.StartNew();

            while (deadline.Elapsed < TimeSpan.FromSeconds(3))
            {
                if (File.Exists(path))
                {
                    using var snapshot = Read(path);
                    if (condition(snapshot.RootElement))
                        return;
                }

                // Advance simulated time through the real one-minute IO-failure backoff.
                // A fixed fake clock would make one transient Windows sharing failure permanent.
                clock.Advance(TimeSpan.FromSeconds(1));
                await Task.Delay(10);
            }

            throw new InvalidOperationException(
                "A background progress snapshot did not arrive. Latest: " + (File.Exists(path)
                    ? File.ReadAllText(path)
                    : "no file"));
        }

        private static void Check(bool value, string message)
        {
            if (value == false)
                throw new InvalidOperationException(message);

            Console.WriteLine("PASS " + message);
        }

        private sealed class Clock : TimeProvider
        {
            private long _ticks = DateTimeOffset.UtcNow.UtcTicks;

            public override long TimestampFrequency
                => TimeSpan.TicksPerSecond;

            public override DateTimeOffset GetUtcNow()
                => new(Interlocked.Read(ref _ticks), TimeSpan.Zero);

            public override long GetTimestamp()
                => Interlocked.Read(ref _ticks);

            public void Advance(TimeSpan duration)
                => Interlocked.Add(ref _ticks, duration.Ticks);
        }

        private sealed class NoDispatchContext : SynchronizationContext
        {
            public override void Post(SendOrPostCallback callback, object? state)
                => throw new InvalidOperationException(
                    "Progress logging attempted to resume on the UI.");
        }
    }
}
