using System;
using System.IO;
using System.Reflection;
using System.Threading;
using GameStudio.Content;

namespace GameStudio.App.NativeUiTests
{
    internal static class FixtureFolders
    {
        public static void Delete(string root)
        {
            var full = Path.GetFullPath(root);
            if (full.StartsWith(Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory) + Path.DirectorySeparatorChar,
                StringComparison.OrdinalIgnoreCase) == false)
                throw new InvalidOperationException(
                    "Fixture cleanup must remain inside its private executable output.");

            for (var attempt = 0; attempt < 100; attempt++)
            {
                try
                {
                    if (Directory.Exists(full) == false)
                        return;
                    Directory.Delete(full, true);

                    return;
                }
                catch (Exception error) when (error is IOException || error is UnauthorizedAccessException)
                {
                    // WebView2 can retain its own metrics briefly after controller disposal.
                    // Do not re-enter the UI dispatcher after the fixture's windows close.
                    Thread.Sleep(100);
                }
            }

            Console.WriteLine("RETAINED private fixture while WebView2 releases its files: " + full);
        }

        public static void Directories(string root)
        {
            foreach (var relative in new[] { "Data/Agent/Prompt", "Data/Agent/Patch", "Data/Template", "Workspace/games" })
                Directory.CreateDirectory(Path.Combine(root, relative));
        }

        public static string Checkout
        {
            get
            {
                var checkout = new DirectoryInfo(AppContext.BaseDirectory);
                while (File.Exists(Path.Combine(checkout.FullName, "GameStudio.sln")) == false)
                    checkout = checkout.Parent
                        ?? throw new DirectoryNotFoundException(
                            "The source checkout is unavailable.");

                return checkout.FullName;
            }
        }

        public static void Prepare(string root)
        {
            Directories(root);
            var source = Path.Combine(Checkout, "source", "GameStudio.Content", "Data");
            foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
            {
                var target = Path.Combine(root, "Data", Path.GetRelativePath(source, file));
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                if (File.Exists(target) == false)
                    File.Copy(file, target);
            }

        }

        public static void Use(string root)
        {
            Prepare(root);
            var content = new ContentStore(root, ContentPolicyEnum.Authoring);
            Assembly.Load("GameStudio.App").GetType("GameStudio.App.StudioRuntime")!
                .GetMethod("Use")!.Invoke(null, new object[] { content });
        }
    }
}
