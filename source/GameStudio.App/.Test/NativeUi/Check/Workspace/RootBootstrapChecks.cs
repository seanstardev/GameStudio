using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Threading.Tasks;
using System.Xml.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using GameStudio.Content;

namespace GameStudio.App.NativeUiTests
{
    internal static class RootBootstrapChecks
    {
        public static void Installed()
        {
            var assembly = Assembly.Load("GameStudio.App");
            Check(assembly.GetType("GameStudio.App.StudioRuntime")!.GetProperty("IsAuthoring")!.GetValue(null) is false,
                "The actual App assembly uses installed policy without --authoring");
            var root = PortableSession.Resolve(AppContext.BaseDirectory);
            var window = Open();

            try
            {
                Check(((TextBlock)Program.Field(window, "_folderLabel")).Text == new DirectoryInfo(root).Name && (string)Program.Field(window, "_workspaceRoot") == root, "Installed startup uses the resolved portable root");
                Check((string)Program.Field(Program.Field(window, "_settings"), "_file") == Path.Combine(root, "Workspace", "settings.xml"),
                    "Installed settings are pinned inside Workspace");
                Check(File.Exists(Path.Combine(root, "Workspace", "settings.xml")) && File.Exists(Path.Combine(root, "Workspace", "agents.xml")),
                    "First launch creates the settings and agent catalog through their owning stores");

                using var stream = typeof(ContentStore).Assembly.GetManifestResourceStream("GameStudio.Content.Manifest")!;
                var manifest = XDocument.Load(stream);
                var expected = manifest.Root!.Elements("File").ToArray();
                var actual = Directory.GetFiles(Path.Combine(root, "Data"), "*", SearchOption.AllDirectories);
                Check(actual.Length == expected.Length, "Installed startup exports only the supplied Data inventory");
                foreach (var entry in expected)
                {
                    var path = (string)entry.Attribute("path")!;
                    var bytes = File.ReadAllBytes(Path.Combine(root, "Data", path));
                    Check(Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant() == (string)entry.Attribute("sha256")!,
                        "Installed Data matches embedded bytes: " + path);
                }

                using var image = new RenderTargetBitmap(new PixelSize((int)window.ClientSize.Width, (int)window.ClientSize.Height));
                image.Render(window);
                image.Save(Path.Combine(AppContext.BaseDirectory, "installed-startup.png"));
            }
            finally
            {
                Close(window);
            }
        }

        public static void Switch()
        {
            var area = Path.Combine(AppContext.BaseDirectory, "root-switch-" + Guid.NewGuid().ToString("N"));
            var first = Path.Combine(area, "First");
            var second = Path.Combine(area, "Second");
            var corrupt = Path.Combine(area, "Corrupt");
            FixtureFolders.Prepare(first);
            FixtureFolders.Prepare(second);
            FixtureFolders.Prepare(corrupt);
            File.WriteAllText(Path.Combine(first, "Workspace", "private.txt"), "first-only");
            File.WriteAllText(Path.Combine(second, "Workspace", "private.txt"), "second-only");
            var firstSettings = Program.Create("AppSettings", Path.Combine(first, "Workspace"));
            var secondSettings = Program.Create("AppSettings", Path.Combine(second, "Workspace"));
            firstSettings.GetType().GetMethod("SaveTheme")!.Invoke(firstSettings, new object[] { "Forest" });
            secondSettings.GetType().GetMethod("SaveTheme")!.Invoke(secondSettings, new object[] { "Ocean" });
            File.WriteAllText(Path.Combine(corrupt, "Workspace", "settings.xml"), "not XML");
            FixtureFolders.Use(first);
            var firstBrowser = Program.Create("BrowserView", "UnattachedRootProbe");
            var firstProfile = (string)Program.Field(firstBrowser, "_profilePath");
            var window = Open();

            try
            {
                Check(((TextBlock)Program.Field(window, "_folderLabel")).Text == new DirectoryInfo(first).Name && (string)Program.Field(window, "_workspaceRoot") == first, "Root startup opens its own Workspace");
                var change = window.GetType().GetMethod("OpenProjectAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;
                Program.Pump((Task)change.Invoke(window, new object[] { second })!, 60);
                Check(((TextBlock)Program.Field(window, "_folderLabel")).Text == new DirectoryInfo(second).Name && (string)Program.Field(window, "_workspaceRoot") == second, "Folder switching commits the destination root");
                Check((string)Program.Field(Program.Field(window, "_settings"), "_file") == Path.Combine(second, "Workspace", "settings.xml")
                    && (string)Program.Field(Program.Field(window, "_agentCatalog"), "_path") == Path.Combine(second, "Workspace", "agents.xml"),
                    "Settings and catalog rebind together to the destination Workspace");
                Check((string?)Assembly.Load("GameStudio.App").GetType("GameStudio.App.StudioTheme")!.GetProperty("Name")!.GetValue(null) == "Ocean",
                    "The destination's saved theme replaces the previous root's theme");
                var secondBrowser = Program.Create("BrowserView", "UnattachedRootProbe");
                Check((string)Program.Field(secondBrowser, "_profilePath") == Path.Combine(second, "Workspace", "browser-data", "UnattachedRootProbe")
                    && (string)Program.Field(firstBrowser, "_profilePath") == firstProfile,
                    "New browser environments use the new profile root; existing owners retain their captured path");
                Check(File.ReadAllText(Path.Combine(first, "Workspace", "private.txt")) == "first-only"
                    && File.ReadAllText(Path.Combine(second, "Workspace", "private.txt")) == "second-only",
                    "Folder switching never moves or merges private Workspace files");
                var rejected = (Task)change.Invoke(window, new object[] { corrupt })!;

                try
                {
                    Program.Pump(rejected, 60);
                }
                catch (Exception) when (rejected.IsFaulted)
                {
                }

                Check(rejected.IsFaulted && ((TextBlock)Program.Field(window, "_folderLabel")).Text == new DirectoryInfo(second).Name && (string)Program.Field(window, "_workspaceRoot") == second
                    && (string)Program.Field(Program.Field(window, "_settings"), "_file") == Path.Combine(second, "Workspace", "settings.xml"),
                    "Invalid destination metadata fails before closing or rebinding the current Workspace");
            }
            finally
            {
                Close(window);
                FixtureFolders.Delete(area);
            }
        }

        private static Window Open()
        {
            var window = (Window)Program.Create("MainWindowView");
            window.Position = new PixelPoint(-3000, 20);
            window.ShowActivated = false;
            window.Show();
            Program.Pump((Task)Program.Field(window, "_startupTask"), 60);

            return window;
        }

        private static void Close(Window window)
        {
            window.Close();
            for (var attempt = 0; attempt < 750 && (bool)Program.Field(window, "_closeReady") == false; attempt++)
                Program.Pump(Task.Delay(20));
            Check((bool)Program.Field(window, "_closeReady"), "The root's settings and browser owners drain on normal close");
        }

        private static void Check(bool condition, string message)
        {
            if (condition == false)
                throw new InvalidOperationException(message);

            Console.WriteLine("PASS " + message);
        }
    }
}
