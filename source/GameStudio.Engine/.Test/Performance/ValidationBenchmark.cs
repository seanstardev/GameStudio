using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using GameStudio.Engine;

namespace GameStudio.EngineTests
{
    internal static class ValidationBenchmark
    {
        internal static async Task RunAsync(string snapshots, string report)
        {
            var reports = new List<object>();
            var output = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(report))!, "work-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(output);

            foreach (var source in Directory.GetDirectories(snapshots).OrderBy(path => path, StringComparer.Ordinal))
            {
                var name = Path.GetFileName(source);
                var bytes = await File.ReadAllBytesAsync(Path.Combine(source, "game.html"));
                var html = Encoding.UTF8.GetString(bytes);
                var clock = Stopwatch.StartNew();
                var container = ContainerCodec.Read(html);
                var readFirst = clock.Elapsed.TotalMilliseconds;
                var reads = new List<double>();
                var modules = new List<double>();
                var writes = new List<double>();
                var exports = new List<double>();

                for (var index = 0; index < 5; index++)
                {
                    clock.Restart();
                    ContainerCodec.Read(html);
                    reads.Add(clock.Elapsed.TotalMilliseconds);
                }

                for (var index = 0; index < 5; index++)
                {
                    clock.Restart();
                    new ModuleValidator().Validate(container.Resources);
                    modules.Add(clock.Elapsed.TotalMilliseconds);
                }

                string? canonical = null;

                for (var index = 0; index < 4; index++)
                {
                    clock.Restart();
                    var rebuilt = ContainerCodec.Write(container);
                    writes.Add(clock.Elapsed.TotalMilliseconds);
                    canonical ??= rebuilt;
                    Program.Check(canonical == rebuilt, "Repeated rebuild is byte-identical: " + name);
                }

                for (var index = 0; index < 3; index++)
                {
                    clock.Restart();
                    await SourceExport.PrepareAsync(bytes, "Benchmark reference");
                    exports.Add(clock.Elapsed.TotalMilliseconds);
                }

                var folder = Path.Combine(output, name);
                Directory.CreateDirectory(folder);

                foreach (var file in Directory.GetFiles(source, "*", SearchOption.AllDirectories))
                {
                    var target = Path.Combine(folder, Path.GetRelativePath(source, file));
                    Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                    File.Copy(file, target);
                }

                var saves = new List<object>();
                var storage = new FileProjectStorage(folder);
                clock.Restart();
                using var session = await ProjectSession.OpenAsync(storage);
                session.DataPlanner = TestUserPlanner.Instance;
                var open = clock.Elapsed.TotalMilliseconds;

                for (var index = 0; index < 4; index++)
                {
                    var record = (await session.ReadAuthoredAsync()).FirstOrDefault(row => row.Key == "scene-layout");

                    var payload = record == null
                        ? new JsonObject()
                        : JsonNode.Parse(record.PayloadJson)!.AsObject();

                    payload["validationReuseBenchmark"] = index;

                    var key = record?.Key
                        ?? "validation-benchmark";

                    clock.Restart();
                    using var prepared = await session.PrepareAuthoredAsync(key, payload.ToJsonString(), record?.Revision);
                    var prepare = clock.Elapsed.TotalMilliseconds;
                    clock.Restart();
                    await prepared.CommitAsync();
                    var commit = clock.Elapsed.TotalMilliseconds;
                    var rows = await session.ReadHistoryAsync();
                    var saved = await File.ReadAllBytesAsync(Path.Combine(folder, "game.html"));
                    await session.ChangeHistoryAsync(HistoryDirectionEnum.Undo, new[] { rows[0].Name });
                    Program.Check((await File.ReadAllBytesAsync(Path.Combine(folder, "game.html"))).SequenceEqual(bytes), "Benchmark save undoes exactly: " + name);
                    await session.ChangeHistoryAsync(HistoryDirectionEnum.Redo, new[] { rows[0].Name });
                    Program.Check((await File.ReadAllBytesAsync(Path.Combine(folder, "game.html"))).SequenceEqual(saved), "Benchmark save redoes exactly: " + name);
                    await session.ChangeHistoryAsync(HistoryDirectionEnum.Undo, new[] { rows[0].Name });
                    saves.Add(new { run = index, preparationMilliseconds = prepare, commitMilliseconds = commit, totalMilliseconds = prepare + commit });
                }

                await session.CloseAsync();
                clock.Restart();
                using var reopened = await ProjectSession.OpenAsync(new FileProjectStorage(folder));
                var reopen = clock.Elapsed.TotalMilliseconds;

                reports.Add(new { game = name, bytes = bytes.Length, resources = container.Resources.Count,
                    sourceSha256 = ContentIdentity.Hash(bytes), readFirstMilliseconds = readFirst, repeatedReads = reads,
                    moduleValidationMilliseconds = modules, rebuildMilliseconds = writes, exportMilliseconds = exports,
                    openMilliseconds = open, reopenMilliseconds = reopen, saves, exactRestoration = true,
                    cache = typeof(ModuleValidator).Assembly.GetType("GameStudio.Engine.ValidationReuse")?
                        .GetMethod("Snapshot", BindingFlags.Static | BindingFlags.NonPublic)?.Invoke(null, null) });

                await File.WriteAllTextAsync(report, JsonSerializer.Serialize(reports, new JsonSerializerOptions { WriteIndented = true }));
                Console.WriteLine("PASS " + name + ": read first " + readFirst.ToString("F1") + " ms, last module check " + modules.Last().ToString("F1") + " ms");
            }
        }
    }
}
