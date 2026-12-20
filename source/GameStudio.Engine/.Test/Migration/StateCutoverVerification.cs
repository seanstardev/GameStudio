using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using GameStudio.Engine;

namespace GameStudio.EngineTests
{
    internal static class StateCutoverVerification
    {
        internal static async Task RunAsync(string projects, string expectedPath, string evidence)
        {
            using var expected = JsonDocument.Parse(File.ReadAllBytes(expectedPath));
            Directory.CreateDirectory(evidence);
            var results = new List<object>();

            foreach (var state in expected.RootElement.EnumerateArray())
            {
                var relative = state.GetProperty("Path").GetString()!;
                var source = Path.Combine(projects, relative);
                var folder = Path.Combine(evidence, "work", relative.Replace('/', '_'));
                if (Directory.Exists(folder))
                    throw new IOException(
                        "Verification requires a fresh fixture directory.");

                Directory.CreateDirectory(Path.Combine(folder, "state", "applied"));
                File.Copy(Path.Combine(source, "game.html"), Path.Combine(folder, "game.html"));
                File.Copy(Path.Combine(source, "state", "base.html"), Path.Combine(folder, "state", "base.html"));
                var rows = state.GetProperty("Rows").EnumerateArray().ToArray();
                foreach (var row in rows)
                {
                    var name = row.GetProperty("Id").GetString()! + ".xml";
                    var bytes = File.ReadAllBytes(Path.Combine(source, "state", "applied", name));
                    Program.Check(ContentIdentity.Hash(bytes) == row.GetProperty("XmlSha256").GetString(), "Converted XML preserved byte for byte: " + name);
                    File.WriteAllBytes(Path.Combine(folder, "state", "applied", name), bytes);
                }

                var timings = new List<object>();
                var session = await ProjectSession.OpenAsync(new FileProjectStorage(folder));

                try
                {
                    VerifyImage(folder, state.GetProperty("GameSha256").GetString()!);
                    for (var index = rows.Length - 1; index >= 0; index--)
                    {
                        var row = rows[index];
                        var id = row.GetProperty("Id").GetString()!;
                        var timer = Stopwatch.StartNew();
                        await session.ChangeHistoryAsync(HistoryDirectionEnum.Undo, new[] { id + ".xml" });
                        VerifyImage(folder, row.GetProperty("Before").GetString()!);
                        timings.Add(new { Id = id, Direction = "undo", Milliseconds = timer.Elapsed.TotalMilliseconds });
                        Console.WriteLine(relative + " Undo " + (rows.Length-index) + "/" + rows.Length + " exact");
                        if (index % 13 == 0)
                        {
                            await session.CloseAsync();
                            session.Dispose();
                            session = await ProjectSession.OpenAsync(new FileProjectStorage(folder));
                            VerifyImage(folder, row.GetProperty("Before").GetString()!);
                        }
                    }
                    Program.Check(File.ReadAllBytes(Path.Combine(folder, "game.html")).SequenceEqual(File.ReadAllBytes(Path.Combine(folder, "state/base.html"))), "Whole chain reaches the exact raw HTML baseline");
                    for (var index = 0; index < rows.Length; index++)
                    {
                        var row = rows[index];
                        var id = row.GetProperty("Id").GetString()!;
                        var timer = Stopwatch.StartNew();
                        await session.ChangeHistoryAsync(HistoryDirectionEnum.Redo, new[] { id + ".xml" });
                        VerifyImage(folder, row.GetProperty("After").GetString()!);
                        timings.Add(new { Id = id, Direction = "redo", Milliseconds = timer.Elapsed.TotalMilliseconds });
                        Console.WriteLine(relative + " Redo " + (index+1) + "/" + rows.Length + " exact");
                        if (index % 13 == 0)
                        {
                            await session.CloseAsync();
                            session.Dispose();
                            session = await ProjectSession.OpenAsync(new FileProjectStorage(folder));
                            VerifyImage(folder, row.GetProperty("After").GetString()!);
                        }
                    }
                    VerifyImage(folder, state.GetProperty("GameSha256").GetString()!);
                    var history = await session.ReadHistoryAsync();
                    Program.Check(history.Count == rows.Length && history.All(row => row.State == HistoryStateEnum.Applied), "Complete chain is applied after exact restoration");
                    foreach (var row in rows)
                    {
                        var preview = await session.ReadHistoryPreviewAsync(row.GetProperty("Id").GetString()! + ".xml");
                        Program.Check(preview != null && ContentIdentity.Hash(System.Text.Encoding.UTF8.GetBytes(preview.SourceText)) == row.GetProperty("PatchSha256").GetString(), "Original patch text survives all moves");
                    }
                    Program.Check(File.Exists(Path.Combine(folder, "state/transition.xml")) == false && File.Exists(Path.Combine(folder, "state/stage.xml")) == false, "No completed recovery evidence remains");
                    results.Add(new { State = relative, Entries = rows.Length, Exact = true, Timings = timings });
                    File.WriteAllText(Path.Combine(evidence, "verification.json"), JsonSerializer.Serialize(results, new JsonSerializerOptions { WriteIndented = true }));
                }
                finally
                {
                    await session.CloseAsync();
                    session.Dispose();
                }
            }
            Console.WriteLine("PASS complete raw-HTML baseline Undo/Redo chains and original patch preservation.");
        }

        private static void VerifyImage(string folder, string hash)
            => Program.Check(ContentIdentity.Hash(File.ReadAllBytes(Path.Combine(folder, "game.html"))) == hash, "Exact image agrees with frozen pre-cutover reconstruction");
    }
}
