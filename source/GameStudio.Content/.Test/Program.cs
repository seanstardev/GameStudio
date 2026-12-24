using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Xml.Linq;
using GameStudio.Content;

namespace GameStudio.ContentTests
{
    /// <summary>Exercises content installation and session selection in private test folders.</summary>
    internal static class Program
    {
        private static int _checks;

        public static async Task Main()
        {
            var root = Path.Combine(AppContext.BaseDirectory, "content-fixture-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);

            try
            {
                await ContentChecks(root);

                DemoInputChecks(root);

                await DemoDeliveryChecks.RunAsync(Path.Combine(root, "demo-delivery"));
                SessionChecks(root);
                await LinkChecks(root);
                Console.WriteLine("PASS " + _checks + " content/session checks.");
            }
            finally
            {
                if (Path.GetFullPath(root).StartsWith(Path.GetFullPath(AppContext.BaseDirectory), StringComparison.OrdinalIgnoreCase) == false)
                    throw new InvalidOperationException(
                        "Fixture cleanup escaped its owning output.");

                Directory.Delete(root, true);
            }
        }

        private static void DemoInputChecks(string root)
        {
            var files = new[] { new ContentFileDto("Demo/Circle/game.html", "game", "hash") };

            static byte[] NoRead(string key)
                => throw new InvalidOperationException(
                    "A version check must not read demo data.");

            const ContentPolicyEnum policy = ContentPolicyEnum.Installed;
            RejectNull(() => new ContentStore(root, policy, null!, NoRead), "files");
            RejectNull(() => new ContentStore(root, policy, files, null!), "read");

            var store = new ContentStore(root, policy, files, NoRead);
            var version = store.DemoVersion;
            files[0] = null!;

            Check(store.DemoVersion == version, "Demo metadata is independent of the caller's list");
            Reject(() => new ContentStore(root, policy, files, NoRead), "Missing demo entries are rejected at construction");
            RejectNull(() => store.DeliverDemosAsync(null, null!), "identity");
        }

        // Exercise the actual build snapshot in addition to the synthetic update and recovery fixtures.
        private static async Task CheckSuppliedDemos(ContentStore installed)
        {
            var assembly = typeof(ContentStore).Assembly;
            using var manifest = assembly.GetManifestResourceStream("GameStudio.Content.Manifest")!;

            var files = XDocument.Load(manifest).Descendants("File")
                .Where(file => ((string)file.Attribute("path")!).StartsWith("Demo/", StringComparison.Ordinal)).ToArray();

            if (files.Length == 0)
                return;

            Check(installed.HasMissingDemos(), "A new workspace needs the supplied demos");
            await installed.DeliverDemosAsync(null, _ => throw new InvalidOperationException("No existing demo needs comparison"));
            Check(installed.HasMissingDemos() == false, "Supplied demos installed on first use");
            foreach (var file in files)
            {
                var relative = ((string)file.Attribute("path")!)["Demo/".Length..];
                using var stream = assembly.GetManifestResourceStream((string)file.Attribute("resource")!)!;
                using var expected = new MemoryStream();
                stream.CopyTo(expected);
                var path = Path.Combine(installed.Folders.Workspace, "demos", relative);
                Check(File.ReadAllBytes(path).SequenceEqual(expected.ToArray()), "Installed supplied file matches package " + relative);
            }
        }

        private static async Task ContentChecks(string root)
        {
            var installedRoot = Path.Combine(root, "installed");
            Directory.CreateDirectory(installedRoot);
            var installed = new ContentStore(installedRoot, ContentPolicyEnum.Installed);
            await installed.InitializeAsync();
            var folders = installed.Folders;
            await CheckSuppliedDemos(installed);
            var agents = Path.Combine(folders.Workspace, "agents.xml");
            using (var seed = typeof(ContentStore).Assembly.GetManifestResourceStream("GameStudio.Content.DefaultAgents.xml"))
            {
                using var expected = new MemoryStream();
                (seed
                    ?? throw new InvalidDataException("Missing embedded agents.xml")).CopyTo(expected);
                Check(expected.Length > 0 && File.ReadAllBytes(agents).SequenceEqual(expected.ToArray()),
                    "Installed catalogue uses the complete embedded seed");
            }

            File.WriteAllText(agents, "private edits");
            await installed.InitializeAsync();
            Check(File.ReadAllText(agents) == "private edits", "Reopening leaves the user's catalogue untouched");
            Check(File.Exists(Path.Combine(folders.Data, "agents.xml")) == false, "Agent defaults are never managed Data");

            var versionFile = Path.Combine(folders.Data, "version.json");
            var version = File.ReadAllText(versionFile);
            using (var metadata = System.Text.Json.JsonDocument.Parse(version))
                Check(Version.TryParse(metadata.RootElement.GetProperty("version").GetString(), out var release)
                    && release.Build >= 0 && release.Revision < 0, "Installed Data carries the Studio release version");

            File.WriteAllText(versionFile, "outdated");
            await installed.InitializeAsync();
            Check(File.ReadAllText(versionFile) == version, "Startup repairs the installed version stamp");

            var original = installed.ReadText("Agent/Prompt/project-prompt.txt");
            Check(original.Contains("{{TASK}}", StringComparison.Ordinal), "Installed content comes from the embedded prompt template");
            Check(Directory.Exists(folders.BrowserData) && Directory.Exists(folders.Logs)
                && Directory.Exists(Path.Combine(folders.Temp, "handoff")), "Workspace establishes the agreed profile, lowercase logs and temporary homes");
            Check(Directory.Exists(Path.Combine(folders.Workspace, "resource"))
                && Directory.Exists(Path.Combine(folders.Workspace, "resources")) == false,
                "Fresh installation creates the singular global resource home only");
            Check(Directory.Exists(Path.Combine(folders.Workspace, "games")) && Directory.Exists(Path.Combine(folders.Workspace, "logs")),
                "Games and logs use their current directory names");
            var privateFile = Path.Combine(folders.Workspace, "private.txt");
            File.WriteAllText(privateFile, "Never package or alter Workspace");
            File.WriteAllText(Path.Combine(folders.Data, "Agent/Prompt/project-prompt.txt"), "tampered");
            Check(installed.ReadText("Agent/Prompt/project-prompt.txt") == original, "A read repairs post-startup modification before consuming bytes");
            File.Delete(Path.Combine(folders.Data, "Agent/Prompt/project-prompt.txt"));
            Check(installed.ReadText("Agent/Prompt/project-prompt.txt") == original, "Missing deployed files are repaired at the read boundary");
            var extra = Path.Combine(folders.Data, "unexpected", "nested");
            Directory.CreateDirectory(extra);
            File.WriteAllText(Path.Combine(extra, "user.txt"), "extra");
            await installed.InitializeAsync();
            Check(Directory.Exists(Path.Combine(folders.Data, "unexpected")) == false, "Installed reconciliation removes extra nested content");
            Check(File.ReadAllText(privateFile) == "Never package or alter Workspace", "Data reconciliation leaves private Workspace byte-for-byte intact");
            Check(Directory.EnumerateFiles(folders.Data, "private.txt", SearchOption.AllDirectories).Any() == false, "Workspace never appears in exported Data");

            var authorRoot = Path.Combine(root, "author");
            Directory.CreateDirectory(authorRoot);
            Copy(folders.Data, Path.Combine(authorRoot, "Data"));
            File.WriteAllText(Path.Combine(authorRoot, "GameStudio.Content.csproj"), "authoring marker");
            var author = new ContentStore(authorRoot, ContentPolicyEnum.Authoring);
            await author.InitializeAsync();
            Check(File.Exists(Path.Combine(author.Folders.Workspace, "agents.xml")) == false, "Authoring never imports the supplied catalogue");
            var authored = Path.Combine(author.Folders.Data, "Agent/Prompt/project-prompt.txt");
            File.WriteAllText(authored, "first live edit");
            Check(author.ReadText("Agent/Prompt/project-prompt.txt") == "first live edit", "Authoring reads edits without rebuilding or restarting");
            var privateRoot = Directory.CreateDirectory(Path.Combine(root, "private author")).FullName;
            File.WriteAllText(Path.Combine(privateRoot, "GameStudioAuthoring.sln"), "authoring marker");
            var separate = new ContentStore(privateRoot, ContentPolicyEnum.Authoring, author.Folders.Data);
            await separate.InitializeAsync();
            Check(Directory.Exists(Path.Combine(privateRoot, "Workspace", "games")) && Directory.Exists(Path.Combine(privateRoot, "Data")) == false,
                "Separate Authoring keeps Workspace private and reads shared Data in place");
            await RejectAsync(() => new ContentStore(privateRoot, ContentPolicyEnum.Installed).InitializeAsync(), "Installed policy rejects the private authoring checkout");

            try
            {
                _ = new ContentStore(installedRoot, ContentPolicyEnum.Installed, author.Folders.Data);
                throw new InvalidOperationException("Installed policy accepted an external Data path");
            }
            catch (ArgumentException error) when (error.ParamName == "authoredData")
            {
                Check(true, "Installed policy rejects an external Data path");
            }

            File.WriteAllText(authored, "second live edit");
            Check(separate.ReadText("Agent/Prompt/project-prompt.txt") == "second live edit", "Separate Authoring reads live changes");
            Check(author.ReadText("Agent/Prompt/project-prompt.txt") == "second live edit", "Subsequent requests read current authored bytes");
            File.WriteAllText(Path.Combine(author.Folders.Data, "new-author-file.txt"), "new source");
            await author.InitializeAsync();
            Check(File.Exists(Path.Combine(author.Folders.Data, "new-author-file.txt")), "Authoring never deletes newly authored files as extras");
            await RejectAsync(() => new ContentStore(authorRoot, ContentPolicyEnum.Installed).InitializeAsync(), "Installed policy rejects an authoring project root");
            Check(File.ReadAllText(authored) == "second live edit", "An old embedded package cannot replace developer source");
            File.Delete(authored);
            await RejectAsync(() => author.InitializeAsync(), "Missing authored content fails rather than restoring embedded defaults");
            Check(File.Exists(authored) == false, "Missing authored input remains missing after the error");

            var otherRoot = Path.Combine(root, "other");
            Directory.CreateDirectory(otherRoot);
            var other = new ContentStore(otherRoot, ContentPolicyEnum.Installed);
            await other.InitializeAsync();
            Check(File.Exists(Path.Combine(other.Folders.Workspace, "private.txt")) == false, "Initialising another root never transfers Workspace");
            await Task.WhenAll(Enumerable.Range(0, 12).Select(_ => Task.Run(() =>
                Check(new ContentStore(installedRoot, ContentPolicyEnum.Installed).ReadText("Agent/Prompt/project-prompt.txt") == original,
                    "Concurrent content owners return verified bytes"))));
            foreach (var path in new[] { "../Workspace/private.txt", "/index.html", "Agent/../index.html", "C:/secret", "Agent\\secret", "" })
                Reject(() => installed.ReadBytes(path), "Unsafe content path is rejected: " + path);
        }

        private static void SessionChecks(string root)
        {
            RejectNull(() => new StudioFoldersDto(null!), "root");
            RejectNull(() => new ContentStore(null!, ContentPolicyEnum.Authoring), "root");
            RejectNull(() => PortableSession.Resolve(null!), "executableDirectory");
            RejectNull(() => PortableSession.Save(null!, root), "executableDirectory");
            RejectNull(() => PortableSession.Save(root, null!), "selectedDirectory");
            var executable = Path.Combine(root, "executable");
            Directory.CreateDirectory(executable);
            var session = Path.Combine(executable, "session");
            Check(PortableSession.Resolve(executable) == executable, "Missing session falls back beside the executable");
            foreach (var value in new[] { "", "   ", ".", "../installed", "C:folder", "\\folder", "first\nsecond", Path.Combine(root, "missing") })
            {
                File.WriteAllText(session, value);
                Check(PortableSession.Resolve(executable) == executable, "Invalid session falls back: " + value.Replace('\n', ' '));
            }
            File.WriteAllBytes(session, new byte[] { 0xff, 0xfe, 0x00 });
            Check(PortableSession.Resolve(executable) == executable, "Invalid encoded session falls back naturally");
            var selected = Path.Combine(root, "installed");
            PortableSession.Save(executable, selected);
            Check(File.ReadAllText(session).Trim() == selected && PortableSession.Resolve(executable) == selected,
                "A saved session contains exactly the fully qualified selected root");
            Reject(() => PortableSession.Save(executable, "."), "Session writes reject relative roots");
            Check(PortableSession.Resolve(executable) == selected, "A rejected selection preserves the previous session");
        }

        private static async Task LinkChecks(string root)
        {
            var external = Path.Combine(root, "external");
            var target = Path.Combine(root, "linked");
            Directory.CreateDirectory(external);
            Directory.CreateDirectory(target);
            var sentinel = Path.Combine(external, "keep.txt");
            File.WriteAllText(sentinel, "outside");
            var link = Path.Combine(target, "Data");
            Directory.CreateSymbolicLink(link, external);

            try
            {
                await RejectAsync(() => new ContentStore(target, ContentPolicyEnum.Installed).InitializeAsync(), "Reconciliation refuses a linked Data tree");
                Check(File.ReadAllText(sentinel) == "outside", "Reconciliation never deletes through a Data link");
            }
            finally
            {
                Directory.Delete(link);
            }
        }

        private static void Copy(string source, string destination)
        {
            Directory.CreateDirectory(destination);
            foreach (var file in Directory.EnumerateFiles(source))
                File.Copy(file, Path.Combine(destination, Path.GetFileName(file)));
            foreach (var directory in Directory.EnumerateDirectories(source))
                Copy(directory, Path.Combine(destination, Path.GetFileName(directory)));
        }

        private static void Reject(Action action, string message)
        {
            try
            {
                action();
            }
            catch (Exception error) when (error is ArgumentException || error is IOException || error is UnauthorizedAccessException)
            {
                Check(true, message);

                return;
            }

            throw new InvalidOperationException(message);
        }

        private static void RejectNull(Action action, string parameter)
        {
            try
            {
                action();
            }
            catch (ArgumentNullException error) when (error.ParamName == parameter)
            {
                Check(true, "Null content/session boundary identifies " + parameter);

                return;
            }

            throw new InvalidOperationException("The content/session null boundary was not rejected: " + parameter);
        }

        private static async Task RejectAsync(Func<Task> action, string message)
        {
            try
            {
                await action();
            }
            catch (Exception error) when (error is ArgumentException || error is IOException || error is UnauthorizedAccessException)
            {
                Check(true, message);

                return;
            }

            throw new InvalidOperationException(message);
        }

        private static void Check(bool condition, string message)
        {
            if (condition == false)
                throw new InvalidOperationException(message);

            System.Threading.Interlocked.Increment(ref _checks);
            Console.WriteLine("PASS " + message);
        }
    }
}
