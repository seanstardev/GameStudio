using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using GameStudio.Engine;

namespace GameStudio.App
{
    internal static class SaveLatencyChecks
    {
        private static void CopyHistory(string snapshot, string folder)
        {
            if (File.Exists(Path.Combine(snapshot, "state/transition.xml")))
                throw new InvalidOperationException(
                    "Benchmark requires a coherent, inactive history copy.");

            if (File.Exists(Path.Combine(snapshot, "state/base.html")))
            {
                foreach (var file in new[] { "state/base.html" })
                {
                    if (File.Exists(Path.Combine(snapshot, file)))
                    {
                        Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(folder, file))!);
                        File.Copy(Path.Combine(snapshot, file), Path.Combine(folder, file));
                    }
                }

                foreach (var directory in new[] { "state/applied", "state/redo" })
                {
                    var destination = Path.Combine(folder, directory);
                    Directory.CreateDirectory(destination);
                    var source = Path.Combine(snapshot, directory);

                    if (Directory.Exists(source))
                        foreach (var file in Directory.EnumerateFiles(source, "*.xml"))
                            File.Copy(file, Path.Combine(destination, Path.GetFileName(file)));
                }

                return;
            }

            throw new InvalidDataException(
                "Benchmark requires the current state/base.html layout.");
        }

        internal static async Task ProfileAsync(string root, string snapshot, string report)
        {
            var folder = NativeProjectFixture.Create(root, "save-profile");
            File.Copy(Path.Combine(snapshot, "game.html"), Path.Combine(folder, "game.html"), true);
            CopyHistory(snapshot, folder);
            var probe = new SaveStorageProbe(new FileProjectStorage(folder));
            using var session = await ProjectSession.OpenAsync(probe);
            session.DataPlanner = TestUserPlanner.Instance;
            var record = (await session.ReadAuthoredAsync()).First(item => item.Key.EndsWith("-layout", StringComparison.Ordinal));
            var payload = JsonNode.Parse(record.PayloadJson)!.AsObject();
            payload["saveLatencyProbe"] = 123;
            probe.Reset();
            var clock = Stopwatch.StartNew();
            var prepared = await session.PrepareAuthoredAsync(record.Key, payload.ToJsonString(), record.Revision);
            var preparationMilliseconds = clock.ElapsedMilliseconds;
            var preparationIo = probe.Snapshot();
            probe.Reset();
            clock.Restart();

            try
            {
                await prepared.CommitAsync();
                var commitMilliseconds = clock.ElapsedMilliseconds;

                var result = new
                {
                    preparationMilliseconds, preparationIo, commitMilliseconds, commitIo = probe.Snapshot(),
                    diagnostics = session.DrainDiagnostics()
                };

                File.WriteAllText(report, JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true }));
                Console.WriteLine(JsonSerializer.Serialize(result));
            }
            finally
            {
                prepared.Dispose();
                await prepared.Completion;
            }
        }

        internal static async Task MeasureAsync(string root, string snapshot, string report)
        {
            var results = new List<object>();
            for (var run = 0; run < 3; run++)
            {
                var folder = NativeProjectFixture.Create(root, "save-latency-" + run);
                File.Copy(Path.Combine(snapshot, "game.html"), Path.Combine(folder, "game.html"), true);
                CopyHistory(snapshot, folder);
                var contentRoot = Directory.GetParent(folder)!.Parent!.Parent!.FullName;
                using var engine = await NativeProjectEngine.OpenAsync(contentRoot, "Game");

                try
                {
                    var record = (await engine.Session.ReadAuthoredAsync()).First(item => item.Key.EndsWith("-layout", StringComparison.Ordinal));
                    var payload = JsonNode.Parse(record.PayloadJson)!.AsObject();
                    payload["saveLatencyProbe"] = run;

                    var request = StorageRequestPolicy.Parse(JsonSerializer.Serialize(new
                    {
                        channel = StorageRequestPolicy.Channel, sessionId = "benchmark", requestId = "save",
                        action = "save", kind = "data", key = record.Key, expectedRevision = record.Revision,
                        receipt = true, payload
                    }), "benchmark")!;

                    var clock = Stopwatch.StartNew();
                    var reply = await NativeEngineWire.StorageAsync(engine, request, true, false, true);
                    var confirmationMilliseconds = clock.ElapsedMilliseconds;
                    await engine.FollowUpCompletion;

                    var committed = (await engine.Session.ReadAuthoredAsync()).Single(item => item.Key == record.Key);
                    if (committed.Revision == record.Revision || reply == null)
                        throw new InvalidOperationException(
                            "The benchmark did not commit an authored change.");

                    // Closing also measures/drains owned background follow-up work after the optimisation.
                    await engine.CloseAsync();

                    results.Add(new { run, confirmationMilliseconds, drainedMilliseconds = clock.ElapsedMilliseconds });
                    Console.WriteLine(JsonSerializer.Serialize(results.Last()));
                }
                finally
                {
                    await engine.CloseAsync();
                }
            }
            File.WriteAllText(report, JsonSerializer.Serialize(results, new JsonSerializerOptions { WriteIndented = true }));
        }
    }
}
