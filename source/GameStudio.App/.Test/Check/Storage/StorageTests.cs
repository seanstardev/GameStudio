using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using GameStudio.Engine;

namespace GameStudio.App
{
    internal static class StorageTests
    {
        public static async Task RunAsync(string root)
        {
            var folder = NativeProjectFixture.Create(root, "storage-fixture");
            using var files = new ProjectFilesProxy(folder);
            NativeProjectFixture.Connect(files);
            var engine = files.Engine!;
            var original = File.ReadAllBytes(files.ActiveGamePath);
            var records = engine.PrivateRecords;
            var first = await records.WriteAsync("user", "slot-1", "{\"text\":\"private-player\"}", null);
            var target = Path.Combine(folder, "user", "slot-1.json");
            var firstBytes = File.ReadAllBytes(target);

            Check(first.Record != null, "Player record creates atomically through the native store");
            NativeProjectFixture.Rejects<RecordConflictException>(
                () => records.WriteAsync("user", "slot-1", "{}", null).GetAwaiter().GetResult(),
                "Stale private-record revision is rejected");
            Check(File.ReadAllBytes(target).SequenceEqual(firstBytes), "Conflict preserves exact player bytes");

            var second = await records.WriteAsync("user", "slot-1", "{\"text\":\"next-progress\"}", first.Record!.Revision);

            Check(second.Record!.Revision != first.Record.Revision, "Player update assigns a new revision");
            Check(File.ReadAllBytes(target + ".bak").SequenceEqual(firstBytes), "Last good player copy is retained");
            Check((await engine.Session.ReadHistoryAsync()).Count == 0, "Player autosaves create no history entries");
            Check(File.ReadAllBytes(files.ActiveGamePath).SequenceEqual(original), "Player autosaves preserve authoritative game bytes");
            NativeProjectFixture.Rejects<ArgumentException>(
                () => records.WriteAsync("user", "con", "{}", null), "Reserved player keys are rejected");
            NativeProjectFixture.Rejects<ArgumentException>(
                () => records.WriteAsync("user", "../escape", "{}", null), "Private record traversal is rejected");
            NativeProjectFixture.Rejects<ArgumentException>(
                () => records.WriteAsync("data", "layout", "{}", null), "Private store cannot write authored data");

            var captured = files.CaptureSource();
            var copy = captured.CopyHtml();
            copy[0] = 0;

            Check(captured.CopyHtml().SequenceEqual(original), "Handoff source owns an exact immutable game snapshot");
            Check((await records.ReadAsync("user", "slot-1"))!.Revision == second.Record.Revision,
                "Rejected operations preserve the latest player revision");
        }

        private static void Check(bool passed, string message)
        {
            if (passed == false)
                throw new InvalidOperationException(message);

            Console.WriteLine("PASS " + message);
        }
    }
}
