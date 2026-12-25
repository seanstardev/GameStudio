using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Xml;
using System.Xml.Linq;
using GameStudio.Engine;
using GameStudio.History;

namespace GameStudio.App
{
    // Only opaque keys cross the browser boundary. No request supplies a filesystem path.
    /// <summary>Maps opaque Explorer keys to native readers so the browser cannot choose arbitrary filesystem paths.</summary>
    internal sealed class ExplorerCatalog
    {
        private static readonly HttpClient IconClient = new(new HttpClientHandler
        {
            UseCookies = false,
            AutomaticDecompression = DecompressionMethods.All,
            MaxConnectionsPerServer = 2
        }) { Timeout = TimeSpan.FromSeconds(6) };

        private readonly Dictionary<string, Func<Task<byte[]>>> _readers = new();
        private readonly List<object> _entries = new();

        public IReadOnlyList<object> Entries
            => _entries;

        public ExplorerCatalog(string root, string? active, Func<Task<byte[]>>? readActive)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(root);
            var workspace = Path.Combine(root, "Workspace");
            if (active != null)
            {
                ArgumentException.ThrowIfNullOrWhiteSpace(active);
                ArgumentNullException.ThrowIfNull(readActive);
                var parent = Path.Combine(workspace, "games");
                if (active == Path.GetFileName(active) && !active.StartsWith('.'))
                    AddGame(workspace, parent, Path.Combine(parent, active), "Games", readActive);
                else
                    Add("Games", active, readActive);
            }

            AddFolder(workspace, "games", "Games", active);
            AddFolder(workspace, "demos", "Demos", null);
            var content = StudioRuntime.Create(root);
            Add("Template", "Game template", () => Task.FromResult(content.ReadBytes("Template/game-template.html")));

            // Resolve the same content as request composition. The browser only receives opaque read keys.
            foreach (var path in new[]
            {
                "agent-reference.txt",
                "Patch/aider-common.txt",
                "Patch/aider-explicit.txt",
                "Patch/aider.txt",
                "Patch/v4a.txt",
                "Prompt/create-game-prompt.txt",
                "Prompt/port-game-prompt.txt",
                "Prompt/project-prompt.txt"
            })
            {
                Add("Reference", path, () => Task.FromResult(content.ReadBytes("Agent/" + path)));
            }

            AddAgentIcons(workspace);
            var logs = Path.Combine(workspace, "logs");
            if (!RegularDirectory(workspace) || !RegularDirectory(logs))
                return;

            foreach (var file in Directory.EnumerateFiles(logs, "log-rejected-*.txt"))
            {
                var name = Path.GetFileName(file);
                if (Regex.IsMatch(name, @"^log-rejected-[0-9]{8}-[0-9]{6}-[0-9]{3}-[a-f0-9]{32}\.txt$"))
                    Add("Diagnostics", name, () => ReadAsync(workspace, logs, file, 8));
            }
        }

        // Expose only a read key. The browser cannot supply a URL or read the agent catalogue.
        private void AddAgentIcons(string workspace)
        {
            var file = Path.Combine(workspace, "agents.xml");

            try
            {
                if (!RegularDirectory(workspace) || !File.Exists(file) || File.GetAttributes(file).HasFlag(FileAttributes.ReparsePoint))
                    return;

                var options = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 1024 * 1024 };
                using var reader = XmlReader.Create(file, options);
                var agents = XElement.Load(reader).Element("agents")?.Elements("agent");
                if (agents == null)
                    return;

                var keys = new Dictionary<(string Origin, string? Custom), string>();
                foreach (var group in agents.GroupBy(item => ((string?)item.Element("name"))?.Trim(), StringComparer.OrdinalIgnoreCase))
                {
                    if (string.IsNullOrWhiteSpace(group.Key) || group.Count() != 1)
                        continue;

                    var agent = group.First();
                    if (!Uri.TryCreate((string?)agent.Element("url"), UriKind.Absolute, out var url)
                        || url.Scheme != Uri.UriSchemeHttps || url.UserInfo.Length != 0)
                        continue;

                    var source = ((string?)agent.Element("iconSource"))?.Trim();
                    Uri? custom = null;
                    if (source is not (null or "favicon") && (!Uri.TryCreate(source, UriKind.Absolute, out custom)
                        || custom.Scheme != Uri.UriSchemeHttps || custom.UserInfo.Length != 0))
                        continue;

                    var identity = (url.GetLeftPart(UriPartial.Authority), custom?.AbsoluteUri);
                    if (!keys.TryGetValue(identity, out var key))
                    {
                        key = Register(() => ReadAgentIconAsync(url, custom));
                        keys.Add(identity, key);
                    }

                    _entries.Add(new { key, group = "AgentIcon", name = group.Key });
                }
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or XmlException)
            {
                // Diagnostic records remain readable without optional icons.
            }
        }

        private static async Task<byte[]> ReadAgentIconAsync(Uri provider, Uri? custom)
        {
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(18));

            var image = custom == null
                ? await ProviderFaviconLoader.DownloadAsync(IconClient, provider, deadline.Token).ConfigureAwait(false)
                : await ProviderFaviconLoader.DownloadImageAsync(IconClient, custom, deadline.Token).ConfigureAwait(false);

            return image
                ?? throw new IOException("Agent artwork is unavailable.");
        }

        private void AddFolder(string workspace, string folder, string group, string? active)
        {
            var parent = Path.Combine(workspace, folder);
            if (!RegularDirectory(workspace) || !RegularDirectory(parent))
                return;

            foreach (var directory in Directory.EnumerateDirectories(parent).OrderBy(path => path, StringComparer.OrdinalIgnoreCase))
            {
                var name = Path.GetFileName(directory);
                var file = Path.Combine(directory, "game.html");
                if (name.StartsWith('.') || string.Equals(name, active, StringComparison.OrdinalIgnoreCase)
                    || !RegularDirectory(directory) || !File.Exists(file))
                    continue;

                AddGame(workspace, parent, directory, group, () => ReadAsync(workspace, parent, file, 64));
            }
        }

        private void AddGame(string workspace, string parent, string directory, string group, Func<Task<byte[]>> read)
        {
            var name = Path.GetFileName(directory);

            try
            {
                if (RegularDirectory(workspace) && RegularDirectory(parent) && RegularDirectory(directory))
                {
                    var file = new FileInfo(Path.Combine(directory, "game.html"));
                    if (file.Exists && !file.Attributes.HasFlag(FileAttributes.ReparsePoint))
                    {
                        var size = file.Length;
                        var created = new DateTimeOffset(Directory.GetCreationTimeUtc(directory)).ToUnixTimeMilliseconds();
                        var edited = new DateTimeOffset(file.LastWriteTimeUtc).ToUnixTimeMilliseconds();
                        var snap = new FileInfo(Path.Combine(directory, "snap.png"));

                        var snapKey = snap.Exists && !snap.Attributes.HasFlag(FileAttributes.ReparsePoint)
                            ? Register(() => ReadAsync(workspace, parent, snap.FullName, 32))
                            : null;

                        var intentKey = group == "Games"
                            ? Register(() => ReadIntentAsync(directory))
                            : null;

                        _entries.Add(new { key = Register(read), group, name, size, created, edited, snapKey, intentKey });
                        return;
                    }
                }
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                // Optional preview metadata must not prevent opening a game.
            }

            Add(group, name, read);
        }

        // Return only the action. Never expose Studio state, history or the prototype to Explorer.
        private static async Task<byte[]> ReadIntentAsync(string directory)
        {
            var storage = new FileProjectStorage(directory);
            using var state = await storage.OpenReadAsync("studio/studio-state.xml").ConfigureAwait(false);

            var creation = state == null
                ? null
                : XElement.Load(state).Element("Creation");

            if (creation == null || (bool?)creation.Attribute("baselineCreated") == true)
                return "change"u8.ToArray();

            foreach (var name in await storage.ListAsync("state/applied").ConfigureAwait(false))
            {
                if (!name.EndsWith(".xml", StringComparison.OrdinalIgnoreCase))
                    continue;

                using var stream = await storage.OpenReadAsync("state/applied/" + name).ConfigureAwait(false);
                if (stream != null && HistoryXml.ReadMetadata(stream).Kind == "regular")
                    return "change"u8.ToArray();
            }

            return (string?)creation.Attribute("origin") switch
            {
                "empty" => "create"u8.ToArray(),
                "resource" or "import" => "port"u8.ToArray(),
                _ => throw new InvalidDataException("Unknown game creation state.")
            };
        }

        private static bool RegularDirectory(string directory)
            => Directory.Exists(directory) && !File.GetAttributes(directory).HasFlag(FileAttributes.ReparsePoint);

        private static async Task<byte[]> ReadAsync(string workspace, string parent, string file, int limit)
        {
            var directory = Path.GetDirectoryName(file);
            if (directory == null || !RegularDirectory(workspace) || !RegularDirectory(parent) || !RegularDirectory(directory)
                || File.GetAttributes(file).HasFlag(FileAttributes.ReparsePoint))
                throw new IOException("Explorer cannot read a linked file.");

            await using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete, 8192, true);
            if (stream.Length > limit * 1024 * 1024)
                throw new IOException("The file exceeds the Explorer size limit.");

            var bytes = new byte[checked((int)stream.Length)];
            await stream.ReadExactlyAsync(bytes).ConfigureAwait(false);

            return bytes;
        }

        private void Add(string group, string name, Func<Task<byte[]>> read)
            => _entries.Add(new { key = Register(read), group, name });

        private string Register(Func<Task<byte[]>> read)
        {
            var key = Guid.NewGuid().ToString("N");
            _readers.Add(key, read);
            return key;
        }

        public Task<byte[]>? Read(string key)
        {
            ArgumentNullException.ThrowIfNull(key);

            return _readers.TryGetValue(key, out var read)
                ? Task.Run(read)
                : null;
        }
    }
}
