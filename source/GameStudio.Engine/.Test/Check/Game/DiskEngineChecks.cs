using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using GameStudio.Engine;

namespace GameStudio.EngineTests
{
    internal static class DiskEngineChecks
    {
        internal static async Task RunAsync()
        {
            foreach (var body in new[]
            {
                "*** Begin Patch\n*** Update File: x.js\n@@\n-b\n+B\n*** End Patch\n",
                "x.js\n<<<<<<< SEARCH\nb\n=======\nB\n>>>>>>> REPLACE\n"
            })
            {
                var folder = Path.Combine(AppContext.BaseDirectory, "private-engine-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(folder);

                try
                {
                    var original = ContainerCodec.Write(ContainerChecks.Fixture());

                    await File.WriteAllTextAsync(Path.Combine(folder, "game.html"), original, new UTF8Encoding(false));
                    var storage = new FileProjectStorage(folder);
                    var session = await ProjectSession.OpenAsync(storage);
                    session.DataPlanner = TestUserPlanner.Instance;

                    try
                    {
                        var records = TestUserPlanner.Create(storage);

                        await records.WriteAsync("user", "slot-1", "{\"level\":8}", null);

                        await session.ApplyAsync("diff-disk", body);

                        var authored = await session.WriteAuthoredAsync("layout", "{\"x\":3}", null);
                        var committed = await File.ReadAllBytesAsync(Path.Combine(folder, "game.html"));
                        var names = (await session.ReadHistoryAsync()).Select(row => row.Name).ToArray();
                        var initial = await records.ReadInitialAsync();
                        var rows = await session.ReadHistoryAsync();
                        var sourceEntry = rows.Single(row => row.Kind == "regular");

                        var expectedFormat = body.StartsWith("*** Begin Patch", StringComparison.Ordinal)
                            ? "v4a"
                            : "aider";

                        Program.Check(sourceEntry.SourceFormat == expectedFormat && rows.Single(row => row.Kind == "data").SourceFormat == "none",
                            "History records actual parsed grammar separately from native editor changes");
                        var preview = await session.ReadHistoryPreviewAsync(sourceEntry.Name);
                        Program.Check(preview?.SourceText == PatchParser.ResponseBody(body), "Lightweight preview preserves exact accepted patch text");
                        using var xml = File.OpenRead(Path.Combine(folder, "state/applied", sourceEntry.Name));
                        var archived = GameStudio.History.HistoryXml.Read(xml);
                        Program.Check(archived.Undo.Kind == "vcdiff" && archived.Redo.Kind == "vcdiff",
                            "Production archive contains directional VCDiff payloads");
                        xml.Dispose();


                        Program.Check(initial.Records.Select(record => record.Kind + "/" + record.Key).SequenceEqual(new[] { "data/layout", "user/slot-1" }), "Real disk initial data includes authored and selected player record");
                        await session.ChangeHistoryAsync(HistoryDirectionEnum.Undo, names);

                        Program.Check(await File.ReadAllTextAsync(Path.Combine(folder, "game.html")) == original, "Real disk source/authored Undo restores baseline exactly");
                        Program.Check((await records.ReadAsync("user", "slot-1"))!.PayloadJson == "{\"level\":8}", "Real disk Undo preserves private progress");
                        Program.Check(Directory.GetFiles(Path.Combine(folder, "state/redo"), "*.xml").Length == names.Length
                            && Directory.GetFiles(Path.Combine(folder, "state/applied"), "*.xml").Length == 0
                            && File.Exists(Path.Combine(folder, "history-state.xml")) == false,
                            "Real disk Undo moves every record into the authoritative Redo folder without a permanent cursor");
                        await session.CloseAsync();

                        session = await ProjectSession.OpenAsync(new FileProjectStorage(folder));
                        var restoredRows = await session.ReadHistoryAsync();
                        Program.Check(HistoryQuery.Redo(restoredRows) != null, "Reopened file storage enables persistent Redo");
                        await session.ChangeHistoryAsync(HistoryDirectionEnum.Redo, Enumerable.Reverse(names));

                        Program.Check((await File.ReadAllBytesAsync(Path.Combine(folder, "game.html"))).SequenceEqual(committed), "Real disk Redo restores committed bytes exactly");
                        Program.Check((await session.ReadAuthoredAsync()).Single().Revision == authored.Record!.Revision, "Real disk Redo restores authored revision");
                        var export = await new SourceExportStore(storage).EnsureAsync("read-only reference");

                        Program.Check(export.Corpus.EndsWith("read-only reference", StringComparison.Ordinal)
                            && Directory.Exists(Path.Combine(folder, "source")) == false,
                            "Real disk snapshot after Redo requires no derived folder");
                        var snapshot = await session.CaptureSourceAsync();
                        var output = snapshot.CopyHtml();

                        output[0] = 0;

                        Program.Check(snapshot.CopyHtml().SequenceEqual(committed) && snapshot.SourceHash == ContentIdentity.Hash(committed), "Publication captures owned coherent game bytes without rebuilding them");
                        var binding = await new StudioMetadataStore(storage).GetBindingAsync("meta");

                        Program.Check((await new StudioMetadataStore(new FileProjectStorage(folder)).ReadAsync()).Bindings["meta"] == binding, "Real disk XML metadata survives service recreation");
                    }
                    finally
                    {
                        await session.CloseAsync();
                    }
                }
                finally
                {
                    var parent = Path.GetDirectoryName(Path.GetFullPath(folder));
                    var expected = Path.GetFullPath(AppContext.BaseDirectory).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

                    if (string.Equals(parent, expected, OperatingSystem.IsWindows()
                        ? StringComparison.OrdinalIgnoreCase
                        : StringComparison.Ordinal) == false)
                        throw new InvalidOperationException(
                            "Private engine cleanup escaped its test output.");

                    Directory.Delete(folder, true);
                }
            }
        }
    }
}
