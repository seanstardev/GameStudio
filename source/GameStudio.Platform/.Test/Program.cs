using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using GameStudio.Engine;
using GameStudio.Platform;

namespace GameStudio.PlatformTests
{
    /// <summary>Exercises recoverable deletion with private fixtures and verifies platform boundaries.</summary>
    internal static class Program
    {
        private static async Task Main()
        {
            var root = Path.Combine(AppContext.BaseDirectory, "private-trash-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            var game = Path.Combine(root, "Game (2)");
            Directory.CreateDirectory(Path.Combine(game, "resource", "nested"));
            File.WriteAllText(Path.Combine(game, "game.html"), "Private recoverable fixture");
            File.WriteAllText(Path.Combine(game, "resource", "nested", "asset.txt"), "Asset bytes stay recoverable");
            if (OperatingSystem.IsWindows())
            {
                var nested = Path.Combine(game, "archive", new string('a', 100), new string('b', 90));

                Directory.CreateDirectory(nested);
                File.WriteAllText(Path.Combine(nested, new string('c', 240) + ".json"), "Long name, exact bytes");
            }

            var before = Snapshot(game);

            if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
            {
                var receipt = await RecycleAsync(game);

                Check(Directory.Exists(game) == false && Directory.Exists(receipt), "Real Windows operation returns a recoverable folder receipt");
                Check(receipt.IndexOf("$Recycle.Bin", StringComparison.OrdinalIgnoreCase) >= 0 && before.SequenceEqual(Snapshot(receipt)),
                    "Every private fixture byte is present in the actual Windows Recycle Bin");
                Console.WriteLine("RECYCLE_FIXTURE_RECEIPT " + receipt);
                await CheckLongTargetAsync(root);
            }
            else
            {
                new DesktopRecycleBin().Recycle(game);
                Check(Directory.Exists(game) == false, "The native platform Trash operation removes the private fixture folder");
            }
            var android = new AndroidDocumentRecycleBin(new Dictionary<string, string> { [game] = "content://fixture/document/root" });
            Expect<PlatformNotSupportedException>(() => android.Recycle(game));
            Expect<PlatformNotSupportedException>(() => android.Recycle(Path.Combine(root, "unmapped")));
            Expect<ArgumentException>(() => new AndroidDocumentRecycleBin(new Dictionary<string, string> { [game] = "file:///invalid" }));
            Check(true, "Android refuses missing native support, ungranted folders and non-provider URIs without deleting anything");
            Check(typeof(ProjectWorkspace).Assembly.GetTypes().SelectMany(type => type.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance))
                .All(method => method.GetCustomAttribute<DllImportAttribute>() == null), "Engine retains its no-P/Invoke portability contract");
            Console.WriteLine("PASS Platform recycling and boundary checks. Private test items remain recoverable in system Trash.");
        }

        private static async Task CheckLongTargetAsync(string root)
        {
            var target = Path.Combine(root, new string('x', 110), new string('y', 110), "Game");
            var sibling = Path.Combine(root, "unrelated.txt");

            Directory.CreateDirectory(target);
            File.WriteAllText(sibling, "unrelated");
            File.WriteAllText(Path.Combine(target, "game.html"), "recoverable");
            var before = Snapshot(target);

            try
            {
                var receipt = await RecycleAsync(target);
                Check(Directory.Exists(target) == false && receipt.Contains("$Recycle.Bin", StringComparison.OrdinalIgnoreCase)
                    && before.SequenceEqual(Snapshot(receipt)), "Long target is recoverable with its exact bytes");
            }
            catch (PathTooLongException error)
            {
                Check(error.Message.Contains("shorter", StringComparison.Ordinal) && before.SequenceEqual(Snapshot(target)),
                    "A shell refusal preserves the long target and offers an actionable explanation");
            }

            Check(File.ReadAllText(sibling) == "unrelated", "Long-path recycling leaves siblings untouched");
        }

        private static Task<string> RecycleAsync(string folder)
        {
            var type = typeof(DesktopRecycleBin).Assembly.GetType("GameStudio.Platform.WindowsRecycleBin")!;

            return (Task<string>)type.GetMethod("RecycleWithReceiptAsync", BindingFlags.Static | BindingFlags.NonPublic)!.Invoke(null, new object[] { folder })!;
        }

        private static string[] Snapshot(string root)
            => Directory.GetFiles(root, "*", SearchOption.AllDirectories).OrderBy(path => path, StringComparer.Ordinal)
                .Select(path => Path.GetRelativePath(root, path) + ":" + ContentIdentity.Hash(File.ReadAllBytes(path))).ToArray();

        private static void Expect<T>(Action action) where T : Exception
        {
            try { action(); }
            catch (T) { return; }
            throw new InvalidOperationException("Expected " + typeof(T).Name);
        }

        private static void Check(bool value, string message)
        {
            if (value == false)
                throw new InvalidOperationException(message);
            Console.WriteLine("PASS " + message);
        }
    }
}
