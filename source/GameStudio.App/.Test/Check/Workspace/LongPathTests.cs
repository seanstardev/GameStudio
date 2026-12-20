using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace GameStudio.App
{
    internal static class LongPathTests
    {
        internal static async Task RunAsync(string root)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(root);
            if (OperatingSystem.IsWindows() == false)
                return;

            var deep = Path.Combine(root, new string('x', 100), new string('y', 100), "Space " + (char)0x03a9);
            var target = Path.Combine(deep, new string('a', 136) + ".png");
            Directory.CreateDirectory(deep);
            var bytes = new byte[] { 0, 7, 128, 255 };
            string temporary;

            using (var download = new BrowserDownloadPath(target))
            {
                temporary = download.FilePath;
                Check(target.Length > 260 && temporary.Length + ".crdownload".Length < 260, "Browser path fits with the temporary suffix");
                File.WriteAllBytes(temporary, bytes);

                await download.FinishAsync(CancellationToken.None);
            }

            Check(Directory.Exists(Path.GetDirectoryName(temporary)) == false && File.ReadAllBytes(target).AsSpan().SequenceEqual(bytes),
                "Deep download preserves bytes and removes the private staging directory");

            using (var conflict = new BrowserDownloadPath(target))
            {
                File.WriteAllText(conflict.FilePath, "conflicting bytes");
                var refused = false;

                try { await conflict.FinishAsync(CancellationToken.None); }
                catch (IOException) { refused = true; }

                Check(refused && File.ReadAllBytes(target).AsSpan().SequenceEqual(bytes), "A destination collision cannot overwrite the original");
            }

            using (var cancelled = new BrowserDownloadPath(target + ".partial"))
            {
                temporary = cancelled.FilePath;
                File.WriteAllBytes(temporary, bytes);

                try { await cancelled.FinishAsync(new CancellationToken(true)); }
                catch (OperationCanceledException) { }
            }

            Check(File.Exists(temporary) == false && File.Exists(target + ".partial") == false, "Cancelled transfers leave no published file or scratch copy");

            var first = BrowserProfilePath.Resolve(deep, true);
            var second = BrowserProfilePath.Resolve(deep, true);

            Check(first.Length < 260 && first != second, "Deep previews receive separate short profiles");
            Check(BrowserProfilePath.Resolve(root, false) == root, "A regular persistent profile stays in its workspace");
            CheckProfile(deep);
            var local = Directory.CreateTempSubdirectory("GS-Path-");

            try
            {
                var nested = Path.Combine(local.FullName, new string('a', 110), new string('b', 110), "Profile");

                Directory.CreateDirectory(nested);
                CheckProfile(nested);
            }
            finally
            {
                local.Delete(true);
            }
        }

        private static void CheckProfile(string directory)
        {
            var identity = Guid.NewGuid().ToString("N");

            File.WriteAllText(Path.Combine(directory, "identity.txt"), identity);

            try
            {
                var profile = BrowserProfilePath.Resolve(directory, false);

                Check(profile.Length < 260 && File.ReadAllText(Path.Combine(profile, "identity.txt")) == identity,
                    "The Windows alias reads the original profile identity");
            }
            catch (PathTooLongException)
            {
                Check(GameStudio.Platform.WindowsShellPath.ExistingDirectory(directory).Length >= 260
                    && File.ReadAllText(Path.Combine(directory, "identity.txt")) == identity,
                    "Without an alias an unsupported persistent profile cannot silently switch identity");
            }
        }

        private static void Check(bool success, string message)
        {
            if (success == false)
                throw new InvalidOperationException(message);

            Console.WriteLine("PASS " + message);
        }
    }
}
