using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using GameStudio.Engine;

namespace GameStudio.App
{
    internal static class HistoryCacheTests
    {
        public static async Task RunAsync(string root)
        {
            var folder = NativeProjectFixture.Create(root, "history-refresh");
            using var files = new ProjectFilesProxy(folder);
            NativeProjectFixture.Connect(files);
            var engine = files.Engine!;
            var events = 0;
            engine.HistoryChangedEvt += _ => events++;
            await engine.Session.ApplyAsync("diff-refresh", "*** Begin Patch\n*** Add File: agents_docs/refresh.md\n+First\n*** End Patch\nGAMESTUDIO_DIFF_SUMMARY: First");

            var beforeNotification = files.ChangeVersion;
            engine.QueueAfterCommit();
            Check(files.ChangeVersion > beforeNotification, "Native commit notification invalidates history without a filesystem watcher");
            await engine.FollowUpCompletion;

            await engine.RefreshHistoryIfChangedAsync(files.ChangeVersion);
            var initial = engine.CurrentHistory.Entries;
            var count = events;

            for (var index = 0; index < 100; index++)
                await engine.RefreshHistoryIfChangedAsync(files.ChangeVersion);

            Check(events == count && initial.Single().Fingerprint == engine.CurrentHistory.Entries.Single().Fingerprint,
                "Idle native refresh preserves the history snapshot without republishing cards");
            var stableVersion = files.ChangeVersion;
            await engine.Session.ChangeHistoryAsync(HistoryDirectionEnum.Undo, new[] { initial.Single().Name });

            await engine.RefreshHistoryIfChangedAsync(stableVersion);

            Check(engine.CurrentHistory.Entries.Single().State == HistoryStateEnum.Undone,
                "Native history publishes the moved record as eligible Redo");
            var redoPath = Path.Combine(folder, "state/redo", initial.Single().Name);
            var redoText = File.ReadAllText(redoPath);
            File.WriteAllText(redoPath, redoText.Replace("First", "Redo summary changed", StringComparison.Ordinal));
            await engine.RefreshHistoryIfChangedAsync(stableVersion);

            Check(engine.CurrentHistory.Entries.Single().Summary == "Redo summary changed",
                "Native refresh detects Redo-folder metadata changes even with an unchanged native operation version");
            File.WriteAllText(redoPath, redoText);

            // The restored bytes differ from the last snapshot. Redo must reject stale input.
            try
            {
                await engine.Session.ChangeHistoryAsync(HistoryDirectionEnum.Redo, new[] { initial.Single().Name });
                throw new InvalidOperationException(
                    "Redo accepted an externally changed record.");
            }
            catch (InvalidDataException)
            {
                Check(File.Exists(redoPath), "Rejected stale Redo preserves the original branch");
            }

            await engine.RefreshHistoryIfChangedAsync(stableVersion);
            Check(engine.CurrentHistory.Entries.Single().Summary == "First", "Refresh pins the restored record");
            await engine.Session.ChangeHistoryAsync(HistoryDirectionEnum.Redo, new[] { initial.Single().Name });

            await engine.RefreshHistoryIfChangedAsync(stableVersion);

            Check(engine.CurrentHistory.Entries.Single().State == HistoryStateEnum.Applied && File.Exists(redoPath) == false,
                "Native history publishes Redo completion and the empty Redo folder");
            var journal = Path.Combine(folder, "state/applied", initial.Single().Name);
            var stamp = File.GetLastWriteTimeUtc(journal);
            var text = File.ReadAllText(journal);
            Check(text.Contains("First", StringComparison.Ordinal), "Fixture journal retains its summary text");
            var version = files.ChangeVersion;
            File.WriteAllText(journal, text.Replace("First", "Other", StringComparison.Ordinal));
            File.SetLastWriteTimeUtc(journal, stamp);

            Check(files.ChangeVersion == version, "No history filesystem watcher remains");
            await engine.Session.ReadHistoryAsync();

            await engine.RefreshHistoryAsync();

            Check(engine.CurrentHistory.Entries.Single().Summary == "Other"
                && initial.Single().Fingerprint != engine.CurrentHistory.Entries.Single().Fingerprint,
                "Explicit refresh rereads a same-size same-timestamp externally edited journal");
            var captured = files.CaptureSource().CopyHtml();
            File.AppendAllText(files.ActiveGamePath, "\n<!-- external edit -->");

            Check(files.CaptureSource().CopyHtml().Length > captured.Length,
                "Authoritative game capture bypasses presentation caching");
        }

        private static void Check(bool passed, string message)
        {
            if (passed == false)
                throw new InvalidOperationException(message);

            Console.WriteLine("PASS " + message);
        }
    }
}
