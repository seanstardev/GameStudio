using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using GameStudio.Engine;

namespace GameStudio.EngineTests
{
    internal static class AcceptedSaveProcessChecks
    {
        internal static async Task StageAsync(string source, string fixture, string receiptPath)
        {
            Guard(source);
            Guard(fixture);
            Guard(receiptPath);

            if (Directory.Exists(fixture) || File.Exists(receiptPath))
                throw new InvalidOperationException(
                    "Use fresh isolated process-test destinations.");

            Directory.CreateDirectory(fixture);
            foreach (var path in new[] { "game.html", "state/base.html" })
                Copy(source, fixture, path);

            foreach (var folder in new[] { "state/applied", "state/redo", "user" })
            {
                var directory = Path.Combine(source, folder);
                if (Directory.Exists(directory))
                    foreach (var path in Directory.GetFiles(directory))
                        if (path.EndsWith(".xml", StringComparison.Ordinal) || path.EndsWith(".json", StringComparison.Ordinal))
                            Copy(source, fixture, folder + "/" + Path.GetFileName(path));
            }

            var before = Hash(Path.Combine(fixture, "game.html"));
            var storage = new AcceptedSaveStorage(new FileProjectStorage(fixture), "game.html");
            using var session = await ProjectSession.OpenAsync(storage);
            session.DataPlanner = TestUserPlanner.Instance;
            var history = await session.ReadHistoryAsync();
            var record = (await session.ReadAuthoredAsync()).Single(item => item.Key.EndsWith("-layout", StringComparison.Ordinal));
            var payload = JsonNode.Parse(record.PayloadJson)!.AsObject();

            if (record.Key == "village-layout")
            {
                var item = payload["items"]![0]!;
                item["x"] = item["x"]!.GetValue<double>() + 0.25;
            }
            else
            {
                var item = payload["layout"]!["trees"]![0]!;
                item["x"] = item["x"]!.GetValue<double>() + 15;
            }

            using var prepared = await session.PrepareAuthoredAsync(record.Key, payload.ToJsonString(), record.Revision);
            var commit = prepared.CommitAsync();
            await storage.Entered.Task.WaitAsync(TimeSpan.FromSeconds(15));
            Program.Check(!commit.IsCompleted, "Child save waits for HTML publication");

            var report = JsonSerializer.SerializeToUtf8Bytes(new
            {
                processId = Environment.ProcessId, beforeHash = before, expectedHistory = history.Count + 1,
                key = record.Key, revision = prepared.DataRecord!.Revision, payloadJson = prepared.DataRecord.PayloadJson
            }, new JsonSerializerOptions { WriteIndented = true });

            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(receiptPath))!);
            using (var stream = new FileStream(receiptPath, FileMode.CreateNew, FileAccess.Write, FileShare.Read))
            {
                stream.Write(report);
                stream.Flush(true);
            }

            Console.WriteLine("Durable staged save evidence published; private child awaits publication.");
            await commit;

            throw new InvalidOperationException(
                "The parent was expected to terminate its owned paused child.");
        }

        internal static async Task RecoverAsync(string fixture, string receiptPath)
        {
            Guard(fixture);
            Guard(receiptPath);
            using var report = JsonDocument.Parse(File.ReadAllText(receiptPath));
            var expected = report.RootElement;
            var workspace = new ProjectWorkspace(Directory.GetParent(Directory.GetParent(fixture)!.FullName)!.FullName);
            using var opened = await workspace.OpenAsync(Path.GetFileName(fixture));
            var session = opened.Session;
            var record = (await session.ReadAuthoredAsync()).Single(item => item.Key == expected.GetProperty("key").GetString());
            var history = await session.ReadHistoryAsync();
            var after = Hash(Path.Combine(fixture, "game.html"));

            Program.Check(string.Equals(opened.InitialSourceHash, after, StringComparison.OrdinalIgnoreCase),
                "Workspace opens on the recovered source identity, not its pre-recovery HTML");
            Program.Check(record.Revision == expected.GetProperty("revision").GetString()
                && record.PayloadJson == expected.GetProperty("payloadJson").GetString(),
                "Process termination preserves the exact acknowledged payload and revision");
            Program.Check(history.Count == expected.GetProperty("expectedHistory").GetInt32(),
                "Process restart produces exactly one recovered History entry");
            await session.ChangeHistoryAsync(HistoryDirectionEnum.Undo, new[] { history[0].Name });

            Program.Check(Hash(Path.Combine(fixture, "game.html")) == expected.GetProperty("beforeHash").GetString(),
                "Process-recovered accepted save has exact Undo");
            await session.ChangeHistoryAsync(HistoryDirectionEnum.Redo, new[] { history[0].Name });

            Program.Check(Hash(Path.Combine(fixture, "game.html")) == after, "Process-recovered accepted save has exact Redo");
            Program.Check(File.Exists(Path.Combine(fixture, "state/stage.xml")) == false
                && File.Exists(Path.Combine(fixture, "state/transition.xml")) == false,
                "Process recovery cleans both existing temporary XML files");
            await opened.CloseAsync();

            using var second = await workspace.OpenAsync(Path.GetFileName(fixture));
            Program.Check((await second.Session.ReadHistoryAsync()).Count == history.Count, "Repeated process recovery never duplicates the save");
            await second.CloseAsync();
            Console.WriteLine("PASS process-kill recovery, exact payload/revision, one History entry, exact Undo/Redo and repeat reopen.");
        }

        private static string Hash(string path)
            => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));

        private static void Copy(string source, string destination, string path)
        {
            var original = Path.Combine(source, path);
            var target = Path.Combine(destination, path);
            Guard(original);
            Guard(target);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(original, target);
        }

        private static void Guard(string path)
        {
            DirectoryInfo? check = new DirectoryInfo(AppContext.BaseDirectory);
            while (check != null && (check.Name != "check" || check.Parent?.Name != "artifacts"))
                check = check.Parent;

            var full = Path.GetFullPath(path);
            if (check == null || full.StartsWith(check.FullName + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) == false)
                throw new InvalidOperationException(
                    "Process crash fixtures and receipts must remain inside this build's artifacts/check tree.");

            for (var current = full; current != null; current = Path.GetDirectoryName(current))
                if ((File.Exists(current) || Directory.Exists(current)) && (File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
                    throw new IOException(
                        "Process crash fixtures cannot use filesystem links.");
        }
    }
}
