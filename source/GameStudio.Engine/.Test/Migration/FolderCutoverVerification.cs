using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using GameStudio.Engine;
using GameStudio.History;

namespace GameStudio.EngineTests
{
    internal static class FolderCutoverVerification
    {
        internal static async Task RunAsync(string projects, string evidence, bool exercise)
        {
            Directory.CreateDirectory(evidence);
            var results = new List<object>();

            foreach (var folder in Directory.GetDirectories(Path.GetFullPath(projects)).OrderBy(path => path, StringComparer.Ordinal))
            {
                if (File.Exists(Path.Combine(folder, "game.html")) == false)
                    continue;

                var name = Path.GetFileName(folder);
                Console.WriteLine("Verifying current folder history: " + name);
                var original = await File.ReadAllBytesAsync(Path.Combine(folder, "game.html"));

                var records = Directory.Exists(Path.Combine(folder, "state/applied"))
                    ? Directory.GetFiles(Path.Combine(folder, "state/applied"), "*.xml", SearchOption.AllDirectories)
                        .ToDictionary(path => Path.GetFileName(path), path => File.ReadAllBytes(path), StringComparer.Ordinal)
                    : new Dictionary<string, byte[]>(StringComparer.Ordinal);

                var protectedFiles = Directory.GetFiles(folder, "*", SearchOption.AllDirectories)
                    .Where(path => Path.GetRelativePath(folder, path).Replace('\\', '/').StartsWith("state/applied", StringComparison.Ordinal) == false)
                    .Where(path => Path.GetFileName(path) != ".gamestudio-engine.lock")
                    .ToDictionary(path => path, path => ContentIdentity.Hash(File.ReadAllBytes(path)), StringComparer.Ordinal);

                var timer = Stopwatch.StartNew();
                var session = await ProjectSession.OpenAsync(new FileProjectStorage(folder));
                var migrationMs = timer.Elapsed.TotalMilliseconds;
                var rows = await session.ReadHistoryAsync();
                var active = rows.Select(row => row.Name).ToArray();
                Program.Check(File.Exists(Path.Combine(folder, "history-state.xml")) == false, name + " no permanent cursor file");

                foreach (var record in records)
                {
                    var path = Directory.GetFiles(Path.Combine(folder, "state/applied"), record.Key, SearchOption.AllDirectories).Single();
                    Program.Check(File.ReadAllBytes(path).SequenceEqual(record.Value), name + " original XML bytes preserved: " + record.Key);
                    using var input = new MemoryStream(record.Value, false);
                    var archived = HistoryXml.Read(input);

                    if (exercise)
                    {
                        var detail = await session.ReadHistoryDetailAsync(record.Key)
                            ?? throw new InvalidDataException("Record unavailable after folder migration: " + record.Key);

                        Program.Check(detail.SourceText == archived.SourceText, name + " original patch text preserved");
                        Program.Check(archived.UndoGame(detail.CopyAfterHtml()).SequenceEqual(detail.CopyBeforeHtml()), name + " exact archived inverse");
                        Program.Check(archived.RedoGame(detail.CopyBeforeHtml()).SequenceEqual(detail.CopyAfterHtml()), name + " exact archived forward");
                    }
                    else
                    {
                        var preview = await session.ReadHistoryPreviewAsync(record.Key)
                            ?? throw new InvalidDataException("Record preview unavailable after folder migration: " + record.Key);

                        Program.Check(preview.SourceText == archived.SourceText, name + " original patch preview preserved");
                    }
                }

                Program.Check(File.ReadAllBytes(Path.Combine(folder, "game.html")).SequenceEqual(original), name + " migration left game identical");
                foreach (var file in protectedFiles)
                    Program.Check(ContentIdentity.Hash(File.ReadAllBytes(file.Key)) == file.Value, name + " protected project file retained");

                await session.CloseAsync();
                session = await ProjectSession.OpenAsync(new FileProjectStorage(folder));
                Program.Check((await session.ReadHistoryAsync()).Select(row => row.Name).SequenceEqual(active), name + " restart preserves exact active chain");
                double? undoMs = null;
                double? redoMs = null;

                if (exercise && active.Length != 0)
                {
                    rows = await session.ReadHistoryAsync();
                    var undo = HistoryQuery.Range(rows, HistoryDirectionEnum.Undo, rows.Last(row => row.State == HistoryStateEnum.Applied).Name);
                    timer.Restart();
                    await session.ChangeHistoryAsync(HistoryDirectionEnum.Undo, undo);
                    undoMs = timer.Elapsed.TotalMilliseconds;
                    await session.CloseAsync();
                    session = await ProjectSession.OpenAsync(new FileProjectStorage(folder));
                    rows = await session.ReadHistoryAsync();
                    var redo = HistoryQuery.Range(rows, HistoryDirectionEnum.Redo, undo[0]);
                    Program.Check(redo.Count == undo.Count, name + " full redo range survives restart");
                    timer.Restart();
                    await session.ChangeHistoryAsync(HistoryDirectionEnum.Redo, redo);
                    redoMs = timer.Elapsed.TotalMilliseconds;
                    Program.Check(File.ReadAllBytes(Path.Combine(folder, "game.html")).SequenceEqual(original), name + " full history round trip restored exact game");
                }

                await session.CloseAsync();
                Program.Check(File.Exists(Path.Combine(folder, "state/transition.xml")) == false
                    && File.Exists(Path.Combine(folder, "state/stage.xml")) == false, name + " temporary recovery files cleaned");

                Program.Check(Directory.Exists(Path.Combine(folder, "history/retained")) == false
                    && Directory.Exists(Path.Combine(folder, "history/cleared")) == false, name + " no obsolete archive folders");

                results.Add(new { game = name, records = records.Count, active = active.Length,
                    originalSha256 = ContentIdentity.Hash(original), migrationMs, undoMs, redoMs, exercise, passed = true });
                await File.WriteAllTextAsync(Path.Combine(evidence, "verification.json"),
                    JsonSerializer.Serialize(results, new JsonSerializerOptions { WriteIndented = true }));
                Console.WriteLine("PASS " + name + ": " + records.Count + " exact records; " + active.Length + " active.");
            }
        }
    }
}
