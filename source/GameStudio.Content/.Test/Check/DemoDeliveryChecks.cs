using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using GameStudio.Content;

namespace GameStudio.ContentTests
{
    internal static class DemoDeliveryChecks
    {
        public static async Task RunAsync(string root)
        {
            Directory.CreateDirectory(root);
            var folder = Path.Combine(root, "Workspace", "demos");
            var personal = Directory.CreateDirectory(Path.Combine(root, "Workspace", "games", "Circle")).FullName;
            File.WriteAllText(Path.Combine(personal, "game.html"), "private");
            var files = new Dictionary<string, string>();
            var reads = 0;
            void Add(string name, string game, string snap)
            {
                files["Demo/" + name + "/game.html"] = name + "/" + game;
                files["Demo/" + name + "/snap.png"] = snap;
            }

            ContentStore Package(ContentPolicyEnum policy = ContentPolicyEnum.Installed)
                => new(root, policy, files.Select(pair => new ContentFileDto(pair.Key, pair.Key, Digest(pair.Value))).ToArray(),
                    key =>
                    {
                        reads++;
                        return Encoding.UTF8.GetBytes(files[key]);
                    });

            string FileAt(string name, string file = "game.html")
                => Path.Combine(folder, name, file);
            bool Current(string name)
                => new[] { "game.html", "snap.png" }.All(file =>
                File.ReadAllText(FileAt(name, file)) == files["Demo/" + name + "/" + file]);
            var empty = Package();
            await empty.DeliverDemosAsync(null, Identity);
            Check(!empty.HasMissingDemos(), "empty package");

            Add("Circle", "1", "a");
            Add("Square", "1", "b");
            var first = Package();

            Check(first.DemoVersion == "pairs-v1-ac416f23d8827742cb5580fea890f185d0cf8be45dd295fa294a8cd8d5181200",
                "existing package fingerprint stays stable");

            var author = Package(ContentPolicyEnum.Authoring);
            await author.DeliverDemosAsync(null, Identity);

            await author.RestoreMissingDemosAsync();
            Check(!author.HasMissingDemos() && !File.Exists(FileAt("Circle")), "authoring unchanged");
            await first.DeliverDemosAsync(null, Identity);
            Check(Current("Circle") && Current("Square") && !first.HasMissingDemos(), "first delivery");

            Directory.Delete(Path.Combine(folder, "Square"), true);
            var count = reads;
            await Package().DeliverDemosAsync(first.DemoVersion, Identity);
            Check(first.HasMissingDemos() && reads == count, "unchanged package leaves deletion alone without payload reads");

            Add("Circle", "2", "c");
            Add("Triangle", "1", "d");
            var next = Package();
            await next.DeliverDemosAsync(first.DemoVersion, Identity);
            Check(Current("Circle") && Current("Triangle") && Current("Square"), "upgrade replaces pair, adds new and restores missing");
            Add("Circle", "2", "e");
            var preview = Package();
            await preview.DeliverDemosAsync(next.DemoVersion, Identity);
            Check(Current("Circle"), "thumbnail-only update");

            Directory.Delete(Path.Combine(folder, "Triangle"), true);
            Check(preview.HasMissingDemos(), "deleted folder enables manual restore");

            File.WriteAllText(FileAt("Square"), "Other/1");
            await preview.RestoreMissingDemosAsync();
            Check(Current("Triangle") && File.ReadAllText(FileAt("Square")) == "Other/1", "manual restore skips existing folders");
            Add("Square", "2", "f");
            var latest = Package();
            await latest.DeliverDemosAsync(preview.DemoVersion, Identity);
            Check(File.ReadAllText(FileAt("Square")) == "Other/1", "unrelated identity protected");
            Check(File.ReadAllText(Path.Combine(personal, "game.html")) == "private", "editable copy untouched");

            var backup = Path.Combine(latest.Folders.Temp, ".demo-previous-" + Digest("Circle"));
            Directory.Move(Path.Combine(folder, "Circle"), backup);
            await latest.DeliverDemosAsync(preview.DemoVersion, Identity);
            Check(Current("Circle") && !Directory.Exists(backup), "interrupted swap recovered");
            foreach (var name in new[] { "Square", "Circle", "Triangle" })
                Directory.Delete(Path.Combine(folder, name), true);
            await latest.DeliverDemosAsync(latest.DemoVersion, Identity);
            Check(!Directory.EnumerateDirectories(folder).Any() && latest.HasMissingDemos(), "empty demos stays empty");
            await latest.RestoreMissingDemosAsync();
            Check(Current("Square") && Current("Circle") && Current("Triangle") && !latest.HasMissingDemos(), "restore all");

            await VerifyConcurrentDeliveryAsync(Path.Combine(root, "concurrency"));
        }

        // Identity validation can wait on the browser. Other Studio instances must remain
        // free to install content, and a late result must never replace their newer pair.
        private static async Task VerifyConcurrentDeliveryAsync(string root)
        {
            Directory.CreateDirectory(root);
            var folder = Path.Combine(root, "Workspace", "demos", "Circle");
            var game = Path.Combine(folder, "game.html");
            var snap = Path.Combine(folder, "snap.png");

            ContentStore Package(string version)
            {
                var files = new[]
                {
                    new ContentFileDto("Demo/Circle/game.html", "game", Digest("Circle/" + version)),
                    new ContentFileDto("Demo/Circle/snap.png", "snap", Digest(version))
                };

                return new ContentStore(root, ContentPolicyEnum.Installed, files,
                    key => Encoding.UTF8.GetBytes(key == "game"
                        ? "Circle/" + version
                        : version));
            }

            var first = Package("1");
            var second = Package("2");
            await first.DeliverDemosAsync(null, Identity);
            using var entered = new ManualResetEventSlim();
            using var resume = new ManualResetEventSlim();

            string WaitForBrowser(byte[] bytes)
            {
                entered.Set();
                if (resume.Wait(TimeSpan.FromSeconds(15)) == false)
                    throw new TimeoutException("Demo identity validation did not resume.");

                return Identity(bytes);
            }

            var delayed = second.DeliverDemosAsync(first.DemoVersion, WaitForBrowser);

            try
            {
                if (entered.Wait(TimeSpan.FromSeconds(10)) == false)
                    throw new TimeoutException("Demo validation did not start.");

                using (var lease = File.Open(Path.Combine(root, ".gamestudio-content.lock"), FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                    Check(lease.CanWrite, "browser validation releases the installation lease");

                await Package("3").DeliverDemosAsync(first.DemoVersion, Identity).WaitAsync(TimeSpan.FromSeconds(10));
            }
            finally
            {
                resume.Set();
                await delayed;
            }

            Check(File.ReadAllText(game) == "Circle/3" && File.ReadAllText(snap) == "3", "stale validation cannot overwrite another delivery");

            await second.DeliverDemosAsync(null, bytes =>
            {
                File.WriteAllText(snap, "changed");
                return Identity(bytes);
            });
            Check(File.ReadAllText(game) == "Circle/3" && File.ReadAllText(snap) == "changed", "concurrent preview change preserved");

            using var cancellation = new CancellationTokenSource();

            try
            {
                await second.DeliverDemosAsync(null, bytes =>
                {
                    cancellation.Cancel();
                    return Identity(bytes);
                }, cancellation.Token);
                throw new InvalidOperationException("Demo delivery ignored cancellation.");
            }
            catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
            {
                Check(File.ReadAllText(game) == "Circle/3" && File.ReadAllText(snap) == "changed", "cancelled validation preserves both files");
            }
        }

        private static string Digest(string value)
            => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(value)));

        private static string Identity(byte[] data)
            => Encoding.UTF8.GetString(data).Split('/')[0];

        private static void Check(bool condition, string label)
        {
            if (!condition)
                throw new InvalidOperationException(label);

            Console.WriteLine("PASS demo " + label);
        }
    }
}

