using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Xml;
using System.Xml.Linq;

[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("Content.Tests")]

namespace GameStudio.Content
{
    /// <summary>Resolves the active content root and reconciles packaged assets according to the selected launch policy.</summary>
    public sealed class ContentStore
    {
        internal const int MaximumBytes = 64 * 1024 * 1024;
        private static readonly Lazy<XDocument> Manifest = new(ReadManifestDocument);
        private static readonly Lazy<IReadOnlyList<ContentFileDto>> Package = new(ReadManifest);
        private static readonly ConcurrentDictionary<string, object> Gates = new(StringComparer.OrdinalIgnoreCase);
        private readonly ContentPolicyEnum _policy;
        private readonly object _gate;
        private readonly Lazy<DemoInstaller> _demos;

        public StudioFoldersDto Folders { get; }

        public ContentStore(string root, ContentPolicyEnum policy)
            : this(root, policy, null)
        {
        }

        /// <summary>Only Authoring can read live Data outside its own workspace root.</summary>
        public ContentStore(string root, ContentPolicyEnum policy, string? authoredData)
        {
            if (policy != ContentPolicyEnum.Authoring && policy != ContentPolicyEnum.Installed)
                throw new ArgumentOutOfRangeException(nameof(policy));

            if (authoredData != null && policy != ContentPolicyEnum.Authoring)
                throw new ArgumentException("Installed content cannot redirect Data.", nameof(authoredData));

            Folders = new StudioFoldersDto(root, authoredData);
            _policy = policy;
            _demos = new Lazy<DemoInstaller>(() => new DemoInstaller(Folders, Package.Value, Embedded));
            _gate = Gates.GetOrAdd(Folders.Root.TrimEnd(Path.DirectorySeparatorChar), _ => new object());
        }

        internal ContentStore(string root, ContentPolicyEnum policy, IReadOnlyList<ContentFileDto> files, Func<string, byte[]> read)
            : this(root, policy)
        {
            var installer = new DemoInstaller(Folders, files, read);
            _demos = new Lazy<DemoInstaller>(() => installer);
        }

        public string DemoVersion
            => _demos.Value.Version;

        public bool HasMissingDemos()
            => _policy == ContentPolicyEnum.Installed && _demos.Value.HasMissingDemos();

        public Task DeliverDemosAsync(string? previousVersion, Func<byte[], string> identity, CancellationToken cancellation = default)
        {
            if (identity == null)
                throw new ArgumentNullException(nameof(identity));

            if (_policy == ContentPolicyEnum.Authoring || previousVersion == DemoVersion)
                return Task.CompletedTask;

            return InstallAsync(true, identity, cancellation);
        }

        public Task RestoreMissingDemosAsync(CancellationToken cancellation = default)
            => _policy == ContentPolicyEnum.Authoring
                ? Task.CompletedTask
                : InstallAsync(false, null, cancellation);

        private Task InstallAsync(bool updateExisting, Func<byte[], string>? identity, CancellationToken cancellation)
            => Task.Run(() => _demos.Value.Install(updateExisting, identity, WithInstallationLease, cancellation), cancellation);

        private void WithInstallationLease(Action action)
        {
            lock (_gate)
            {
                ProtectAuthoringRoot();
                using var lease = Lease();
                action();
            }
        }

        public Task InitializeAsync(CancellationToken cancellation = default)
        {
            return Task.Run(() =>
            {
                lock (_gate)
                    Initialize(cancellation);
            }, cancellation);
        }

        private void Initialize(CancellationToken cancellation)
        {
            cancellation.ThrowIfCancellationRequested();
            Guard(Folders.Root);
            if (Directory.Exists(Folders.Root) == false)
                throw new DirectoryNotFoundException(
                    "The selected Game Studio folder does not exist.");

            if (_policy == ContentPolicyEnum.Installed)
            {
                ProtectAuthoringRoot();
                using var lease = Lease();
                Reconcile(cancellation);
            }
            else
            {
                foreach (var path in new[] { "index.html", "Agent/Prompt/project-prompt.txt", "Agent/Prompt/resource-prompt.txt",
                    "Agent/Prompt/create-game-prompt.txt", "Agent/Prompt/port-game-prompt.txt",
                    "Agent/agent-reference.txt", "Agent/Patch/v4a.txt", "Agent/Patch/aider.txt", "Template/game-template.html" })
                {
                    cancellation.ThrowIfCancellationRequested();
                    ReadAuthored(path);
                }
            }

            foreach (var path in new[] {
                Folders.Workspace, Path.Combine(Folders.Workspace, "games"),
                Path.Combine(Folders.Workspace, "resource"), Folders.BrowserData, Folders.Logs, Folders.Temp,
                Path.Combine(Folders.Temp, "handoff"), Path.Combine(Folders.Temp, "resource-staging") })
            {
                Guard(path);
                Directory.CreateDirectory(path);
            }

            if (_policy == ContentPolicyEnum.Installed)
                EnsureAgentCatalog(Folders.Workspace);
        }

        // A catalogue belongs to the user from first launch. Never reconcile it like supplied Data.
        public static void EnsureAgentCatalog(string workspace)
        {
            if (string.IsNullOrWhiteSpace(workspace) || PortableSession.IsFullyQualified(workspace) == false)
                throw new ArgumentException("A full workspace path is required.", nameof(workspace));

            var path = Path.Combine(workspace, "agents.xml");
            Guard(path);
            if (File.Exists(path))
                return;

            using var seed = typeof(ContentStore).Assembly.GetManifestResourceStream("GameStudio.Content.DefaultAgents.xml")
                ?? throw new InvalidDataException("The embedded agent catalogue is missing.");

            Directory.CreateDirectory(workspace);

            var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";

            try
            {
                using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    seed.CopyTo(output);
                    output.Flush(true);
                }

                // A second instance may have created its own catalogue in the meantime.
                File.Move(temporary, path);
            }
            catch (IOException) when (File.Exists(path))
            {
                Guard(path);
            }
            finally
            {
                File.Delete(temporary);
            }
        }

        public byte[] ReadBytes(string relative)
        {
            ValidateRelative(relative);
            if (_policy == ContentPolicyEnum.Authoring)
                return ReadAuthored(relative);

            lock (_gate)
            {
                ProtectAuthoringRoot();
                using var lease = Lease();

                var entry = Package.Value.SingleOrDefault(item => item.Path == relative)
                    ?? throw new FileNotFoundException(
                        "The requested file is not supplied by this Studio build.", relative);

                return Repair(entry);
            }
        }

        public string ReadText(string relative)
        {
            var text = new UTF8Encoding(false, true).GetString(ReadBytes(relative));

            return text.Length > 0 && text[0] == '\uFEFF'
                ? text.Substring(1)
                : text;
        }

        private byte[] ReadAuthored(string relative)
        {
            var path = Resolve(relative);
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (stream.Length > MaximumBytes)
                throw new IOException(
                    "The supplied content exceeds its 64 MiB limit.");

            using var bytes = new MemoryStream();
            stream.CopyTo(bytes);

            return bytes.ToArray();
        }

        public static bool IsAuthoringRoot(string root)
            => File.Exists(Path.Combine(root, "GameStudio.Content.csproj"))
                || File.Exists(Path.Combine(root, "GameStudioAuthoring.sln"));

        private void ProtectAuthoringRoot()
        {
            Guard(Folders.Root);
            if (IsAuthoringRoot(Folders.Root))
                throw new IOException(
                    "An installed Studio build cannot reconcile a content authoring project. Use its authoring build or choose a separate folder.");
        }

        private FileStream Lease()
        {
            var file = Path.Combine(Folders.Root, ".gamestudio-content.lock");
            Guard(file);

            return new FileStream(file, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        }

        private void Reconcile(CancellationToken cancellation)
        {
            Guard(Folders.Data);
            Directory.CreateDirectory(Folders.Data);
            var entries = new List<string>();
            var pending = new Stack<string>();
            pending.Push(Folders.Data);

            while (pending.Count > 0)
            {
                var directory = pending.Pop();
                foreach (var entry in Directory.EnumerateFileSystemEntries(directory))
                {
                    cancellation.ThrowIfCancellationRequested();
                    Guard(entry);
                    entries.Add(entry);
                    if (entries.Count > 20000 || entry.Length - Folders.Data.Length > 1024)
                        throw new IOException(
                            "The Data directory exceeds its bounded reconciliation allowance.");
                    if (Directory.Exists(entry))
                        pending.Push(entry);
                }
            }

            var files = new HashSet<string>(Package.Value.Select(item => Resolve(item.Path)), StringComparer.OrdinalIgnoreCase);
            var directories = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { Folders.Data };
            foreach (var entry in Manifest.Value.Root!.Elements("Directory"))
            {
                var relative = (string?)entry.Attribute("path")
                    ?? throw new InvalidDataException(
                        "The content directory manifest is invalid.");

                directories.Add(Resolve(relative));
            }
            foreach (var file in files)
            {
                var directory = Path.GetDirectoryName(file);
                while (directory != null && directory.Length >= Folders.Data.Length)
                {
                    directories.Add(directory);
                    directory = Path.GetDirectoryName(directory);
                }
            }

            // Validate the entire deletion set before changing anything; never follow links.
            foreach (var entry in entries.OrderByDescending(path => path.Length))
            {
                cancellation.ThrowIfCancellationRequested();
                Guard(entry);
                if (Directory.Exists(entry))
                {
                    if (directories.Contains(entry) == false)
                        Directory.Delete(entry, false);
                }
                else if (files.Contains(entry) == false)
                    File.Delete(entry);
            }

            foreach (var entry in Package.Value)
            {
                cancellation.ThrowIfCancellationRequested();
                Repair(entry);
            }
            foreach (var directory in directories.OrderBy(path => path.Length))
            {
                Guard(directory);
                Directory.CreateDirectory(directory);
            }
        }

        private byte[] Repair(ContentFileDto entry)
        {
            var path = Resolve(entry.Path);
            if (File.Exists(path) && new FileInfo(path).Length <= MaximumBytes)
            {
                var bytes = ReadAuthored(entry.Path);
                if (Hash(bytes) == entry.Hash)
                    return bytes;
            }

            var expected = Embedded(entry.Resource);
            if (Hash(expected) != entry.Hash)
                throw new InvalidDataException(
                    "The embedded Studio content does not match its trusted manifest.");

            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            Guard(path);
            var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";

            try
            {
                using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    stream.Write(expected, 0, expected.Length);
                    stream.Flush(true);
                }
                if (File.Exists(path))
                    File.Replace(temporary, path, null);
                else
                    File.Move(temporary, path);
            }
            finally
            {
                if (File.Exists(temporary))
                    File.Delete(temporary);
            }

            return expected;
        }

        private string Resolve(string relative)
        {
            ValidateRelative(relative);
            var path = Path.GetFullPath(Path.Combine(Folders.Data, relative.Replace('/', Path.DirectorySeparatorChar)));
            if (path.StartsWith(Folders.Data + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) == false)
                throw new UnauthorizedAccessException(
                    "Content paths must remain inside Data.");

            Guard(path);

            return path;
        }

        private static void ValidateRelative(string relative)
        {
            if (relative == null)
                throw new ArgumentNullException(nameof(relative));
            if (relative.Length == 0 || relative.Length > 240 || relative.IndexOfAny(new[] { '\\', ':', '\0' }) >= 0
                || relative.Split('/').Any(part => part.Length == 0 || part == "." || part == ".."))
                throw new ArgumentException(
                    "Content requires a safe relative manifest path.", nameof(relative));
        }

        internal static void Guard(string path)
        {
            string? current = Path.GetFullPath(path);
            while (current != null)
            {
                if ((File.Exists(current) || Directory.Exists(current))
                    && (File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
                    throw new UnauthorizedAccessException(
                        "Game Studio content and workspace paths cannot traverse links or junctions.");

                current = Path.GetDirectoryName(current);
            }
        }

        private static IReadOnlyList<ContentFileDto> ReadManifest()
        {
            var document = Manifest.Value;

            var files = document.Root?.Elements("File").Select(entry => new ContentFileDto(
                Attribute(entry, "path"), Attribute(entry, "resource"), Attribute(entry, "sha256"))).ToArray()
                ?? throw new InvalidDataException(
                    "The Studio content manifest is empty.");

            if (files.Length == 0 || files.Length > 4096 || files.Select(file => file.Path).Distinct(StringComparer.OrdinalIgnoreCase).Count() != files.Length)
                throw new InvalidDataException(
                    "The Studio content manifest has an invalid file inventory.");
            foreach (var file in files)
                ValidateRelative(file.Path);

            return Array.AsReadOnly(files);
        }

        private static string Attribute(XElement entry, string name)
            => (string?)entry.Attribute(name)
                ?? throw new InvalidDataException(
                    "A required Studio content manifest attribute is missing.");

        private static XDocument ReadManifestDocument()
        {
            using var stream = typeof(ContentStore).Assembly.GetManifestResourceStream("GameStudio.Content.Manifest")
                ?? throw new InvalidDataException(
                    "The Studio content manifest is missing.");

            using var reader = XmlReader.Create(stream, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 2 * 1024 * 1024 });

            return XDocument.Load(reader);
        }

        private static byte[] Embedded(string resource)
        {
            using var stream = typeof(ContentStore).Assembly.GetManifestResourceStream(resource)
                ?? throw new InvalidDataException(
                    "An embedded Studio content file is missing.");

            using var result = new MemoryStream();
            stream.CopyTo(result);

            return result.ToArray();
        }

        internal static string Hash(byte[] bytes)
        {
            using var sha = SHA256.Create();

            return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", "").ToLowerInvariant();
        }
    }
}
