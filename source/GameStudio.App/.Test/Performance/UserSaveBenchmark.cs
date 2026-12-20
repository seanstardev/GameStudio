using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using GameStudio.Engine;

namespace GameStudio.App
{
    internal static class UserSaveBenchmark
    {
        internal static async Task RunAsync(string root, string snapshot, string report)
        {
            var folder = NativeProjectFixture.Create(root, "user-save-benchmark");
            var contentRoot = Directory.GetParent(folder)!.Parent!.Parent!.FullName;
            var game = await File.ReadAllBytesAsync(Path.Combine(snapshot, "game.html"));
            await File.WriteAllBytesAsync(Path.Combine(folder, "game.html"), game);

            Directory.CreateDirectory(Path.Combine(folder, "state"));
            await File.WriteAllBytesAsync(Path.Combine(folder, "state", "base.html"), game);
            using var engine = await NativeProjectEngine.OpenAsync(contentRoot, "Game");
            var timings = new List<double>();
            string? revision = null;

            for (var index = 0; index < 100; index++)
            {
                var timer = Stopwatch.StartNew();
                var request = Request("autosave", index, revision);
                var reply = await NativeEngineWire.StorageAsync(engine, request, true, false, index % 2 == 0);
                using var parsed = JsonDocument.Parse(JsonSerializer.Serialize(reply));
                revision = parsed.RootElement.GetProperty("revision").GetString();
                timings.Add(timer.Elapsed.TotalMilliseconds);
            }

            var burst = Stopwatch.StartNew();

            var jobs = Enumerable.Range(0, 24).Select(index => NativeEngineWire.StorageAsync(
                engine, Request("burst-" + index, index, null), true, false, false)).ToArray();

            await Task.WhenAll(jobs);
            var burstMilliseconds = burst.Elapsed.TotalMilliseconds;
            var records = await engine.PrivateRecords.ListAsync("user");
            var current = await engine.PrivateRecords.ReadAsync("user", "autosave");
            using var payload = JsonDocument.Parse(current!.PayloadJson);

            if (payload.RootElement.GetProperty("sequence").GetInt32() != 99 || records.Count != 25
                || (await engine.Session.ReadHistoryAsync()).Count != 0
                || File.ReadAllBytes(Path.Combine(folder, "game.html")).SequenceEqual(game) == false)
                throw new InvalidDataException(
                    "User autosaves lost a committed value or changed authored state.");

            foreach (var record in records.Where(item => item.Key.StartsWith("burst-", StringComparison.Ordinal)))
            {
                using var value = JsonDocument.Parse(record.PayloadJson);

                if (value.RootElement.GetProperty("sequence").GetInt32() != int.Parse(record.Key.Substring(6))
                    || value.RootElement.GetProperty("text").GetString() != new string('x', 4096))
                    throw new InvalidDataException(
                        "An acknowledged burst write lost its exact payload.");
            }

            await engine.CloseAsync();
            using var reopened = await NativeProjectEngine.OpenAsync(contentRoot, "Game");
            var restored = await reopened.PrivateRecords.ReadAsync("user", "autosave");

            if (restored == null || restored.Revision != revision || restored.PayloadJson != current.PayloadJson)
                throw new InvalidDataException(
                    "Acknowledged User data did not survive reopening.");

            var reopenedRecords = await reopened.PrivateRecords.ListAsync("user");

            if (reopenedRecords.Count != records.Count || reopenedRecords.Any(record =>
                records.Single(original => original.Key == record.Key).EnvelopeJson != record.EnvelopeJson))
                throw new InvalidDataException(
                    "An acknowledged burst record changed after reopening.");

            await reopened.CloseAsync();
            var sorted = timings.OrderBy(value => value).ToArray();

            var result = new
            {
                gameBytes = game.Length, payloadBytes = 4096, writes = timings.Count,
                firstMilliseconds = timings[0], medianMilliseconds = sorted[50], p95Milliseconds = sorted[94],
                maxMilliseconds = sorted[^1], totalMilliseconds = timings.Sum(), burstWrites = jobs.Length,
                burstMilliseconds, acknowledgedValuesRestored = true, authoredGameUnchanged = true, historyEntries = 0
            };

            File.WriteAllText(report, JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true }));
            Console.WriteLine(JsonSerializer.Serialize(result));
        }

        private static StorageRequestDto Request(string key, int index, string? revision)
        {
            var json = JsonSerializer.Serialize(new
            {
                channel = StorageRequestPolicy.Channel, sessionId = "benchmark", requestId = "save-" + key + index,
                action = "save", kind = "user", key, expectedRevision = revision,
                payload = new { sequence = index, text = new string('x', 4096) }
            });

            return StorageRequestPolicy.Parse(json, "benchmark")!;
        }
    }
}
