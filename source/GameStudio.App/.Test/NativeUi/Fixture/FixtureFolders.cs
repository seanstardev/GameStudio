using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json.Nodes;
using System.Threading;
using GameStudio.Content;
using GameStudio.Engine;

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

        /// <summary>Only real-library probes may require a separately supplied workspace.</summary>
        public static string? SampleWorkspace
        {
            get
            {
                var path = Environment.GetEnvironmentVariable("GAMESTUDIO_TEST_WORKSPACE");
                if (string.IsNullOrWhiteSpace(path))
                    return null;

                if (Path.IsPathFullyQualified(path) == false || Directory.Exists(Path.Combine(path, "games")) == false)
                    throw new DirectoryNotFoundException("GAMESTUDIO_TEST_WORKSPACE must identify a workspace containing games.");

                return path;
            }
        }

        public static string RequireSampleWorkspace()
            => SampleWorkspace
                ?? throw new InvalidOperationException(
                    "This real-game probe requires GAMESTUDIO_TEST_WORKSPACE pointing to a separate test workspace.");

        /// <summary>Use a supplied game only on explicit opt-in. Never search the developer's checkout.</summary>
        public static string GameFile(string name)
            => SampleWorkspace is string workspace
                ? Path.Combine(workspace, "games", name, "game.html")
                : Path.Combine(Checkout, "source", "GameStudio.Content", "Data", "Template", "game-template.html");

        /// <summary>Exercise storage startup or an intentionally stalled renderer without loading a private game.</summary>
        public static string StartupGame(string root, bool stall)
        {
            if (SampleWorkspace != null)
                return GameFile(stall
                    ? "Sector Zero"
                    : "Willowmere");

            var starter = Path.Combine(root, "Data", "Template", "game-template.html");
            var catalog = JsonNode.Parse(ContainerCodec.Read(File.ReadAllText(starter)).CatalogJson)!;
            var main = catalog["entries"]!.AsArray().Single(entry => (string?)entry!["path"] == "host/main.js")!;
            var lines = main["lines"]!.AsArray();

            // Hold readiness without burning CPU. The repair path must work with no ready frame.
            if (stall)
            {
                lines.Insert(0, "await new Promise(() => {});");
            }
            else
            {
                lines.Insert(0, "import {gameStorage} from './storage.js';");
                lines.Insert(1, "await gameStorage.ready();");
            }

            var path = Path.Combine(root, "startup-source.html");
            File.WriteAllText(path, ContainerCodec.Write(ContainerCodec.ReadCatalog(catalog.ToJsonString())));

            return path;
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
