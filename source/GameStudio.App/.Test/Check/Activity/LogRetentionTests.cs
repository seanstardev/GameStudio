using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace GameStudio.App
{
    internal static class LogRetentionTests
    {
        public static async Task RunAsync(string root)
        {
            var folder = Path.Combine(root, "log-retention");
            var logs = Path.Combine(folder, "logs");
            Directory.CreateDirectory(logs);

            for (var i = 0; i < 10; i++)
            {
                var path = Path.Combine(logs, "log-fixture-" + i + ".txt");
                File.WriteAllText(path, "old diagnostic");
                File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddMinutes(i - 20));
            }

            File.WriteAllText(Path.Combine(logs, "keep-notes.txt"), "User document");
            Directory.CreateDirectory(Path.Combine(logs, "nested"));
            File.WriteAllText(Path.Combine(logs, "nested", "log-do-not-touch.txt"), "Nested file");
            var retention = new LogRetention(folder, 4, interval: TimeSpan.FromMilliseconds(30));
            var first = await retention.StartupCompletion.WaitAsync(TimeSpan.FromSeconds(3));
            Check(first.DeletedFiles == 7 && first.Error == null, "Startup retention removes the oldest logs to the file-count cap");

            await WaitForAsync(() => Directory.GetFiles(logs, "log-*.txt").Length <= 4);
            Check(File.Exists(Path.Combine(logs, "log-fixture-9.txt"))
                && File.Exists(Path.Combine(logs, "log-fixture-0.txt")) == false,
                "Newest logs survive oldest-first deletion");
            Check(File.ReadAllText(Path.Combine(logs, "keep-notes.txt")) == "User document"
                && File.Exists(Path.Combine(logs, "nested", "log-do-not-touch.txt")),
                "Retention never recurses or deletes unrelated documents");

            for (var i = 0; i < 4; i++)
                File.WriteAllText(Path.Combine(logs, "log-runtime-" + i + ".txt"), "New diagnostic");

            await WaitForAsync(() => Directory.GetFiles(logs, "log-*.txt").Length <= 4);
            Check(File.Exists(Path.Combine(logs, "log-fixture-9.txt")) == false,
                "Periodic retention handles logs created after startup");

            var stop = retention.StopAsync();
            Check(ReferenceEquals(stop, retention.StopAsync()), "Repeated retention shutdown shares one task");
            await stop.WaitAsync(TimeSpan.FromSeconds(3));

            var largeFolder = Path.Combine(root, "log-retention-bytes");
            var largeLogs = Path.Combine(largeFolder, "logs");
            Directory.CreateDirectory(largeLogs);

            for (var i = 0; i < 5; i++)
            {
                var path = Path.Combine(largeLogs, "log-large-" + i + ".txt");
                File.WriteAllBytes(path, new byte[25000]);
                File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddMinutes(i - 20));
            }

            var sized = new LogRetention(largeFolder, 100, 50000);
            var sizedResult = await sized.StartupCompletion.WaitAsync(TimeSpan.FromSeconds(3));
            await sized.StopAsync();
            Check(sizedResult.DeletedFiles == 4
                && Directory.GetFiles(largeLogs, "log-*.txt").Sum(path => new FileInfo(path).Length) <= 50000,
                "Byte cap is enforced independently of file count, including the cleanup report");
            Check(File.Exists(Path.Combine(largeLogs, "log-large-4.txt")), "Byte pruning preserves the newest large log");

            var idle = new LogRetention(largeFolder, 100, 50000);
            var idleResult = await idle.StartupCompletion.WaitAsync(TimeSpan.FromSeconds(3));
            await idle.StopAsync();
            Check(idleResult.DeletedFiles == 0, "A healthy pass performs no deletes or extra report writes");

            var blocked = Path.Combine(root, "log-retention-blocked");
            Directory.CreateDirectory(blocked);
            File.WriteAllText(Path.Combine(blocked, "logs"), "Not a directory");
            var unavailable = new LogRetention(blocked);
            var unavailableResult = await unavailable.StartupCompletion.WaitAsync(TimeSpan.FromSeconds(3));
            await unavailable.StopAsync();
            Check(unavailableResult.DeletedFiles == 0 && unavailableResult.Error == "not-directory",
                "An unavailable log directory reports the cause without widening cleanup scope");
        }

        private static async Task WaitForAsync(Func<bool> condition)
        {
            for (var i = 0; i < 100; i++)
            {
                if (condition())
                    return;

                await Task.Delay(20);
            }

            throw new InvalidOperationException(
                "Background log retention did not reach its cap.");
        }

        private static void Check(bool condition, string message)
        {
            if (condition == false)
                throw new InvalidOperationException(message);

            Console.WriteLine("PASS " + message);
        }
    }
}
