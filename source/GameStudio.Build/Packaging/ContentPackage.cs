using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using static GameStudio.Build.BuildFiles;

namespace GameStudio.Build
{
    /// <summary>Produces a private immutable snapshot for one Content compilation.</summary>
    internal sealed class ContentPackage
    {
        private const string Data = Content + "/Data";
        private const string Defaults = Content + "/Defaults";
        private const int MaximumFile = 64 * 1024 * 1024;
        private static readonly StringComparer Order = StringComparer.Create(CultureInfo.GetCultureInfo("en"), false);

        private readonly HashSet<string> _seen = new(StringComparer.OrdinalIgnoreCase);
        private readonly List<string> _directories = [];
        private readonly List<(string Name, string Path, string Hash, byte[] Bytes)> _files = [];
        private long _size;

        internal void Generate(string output)
        {
            var root = Path.GetFullPath(BuildRoot + "/Generated");
            if (Path.GetDirectoryName(output) == null || output.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) == false
                || Path.Exists(output))
                throw new InvalidDataException("Expected a new content snapshot under Build/Generated.");

            Guard(output);
            Guard(Data + "/index.html");
            Guard(Data + "/Template/game-template.html");
            var artwork = new Artwork();
            Write(Data + "/index.html", ShellPage.Editor(artwork));
            artwork.UpdateStarter();
            Guard(Data + "/version.json");
            Write(Data + "/version.json", Json(new { version = StudioVersion() }) + "\n");
            Inventory(Data);
            if (_seen.Contains("Demo"))
                throw new InvalidDataException("Data/Demo is reserved for release payloads.");

            // Hold the same lease as the Authoring publisher so a build cannot mix two publications.
            var gate = BuildRoot + "/Generated/defaults.lock";
            Guard(gate);
            Directory.CreateDirectory(Path.GetDirectoryName(gate)!);
            using var lease = new FileStream(gate, FileMode.OpenOrCreate, FileAccess.Read, FileShare.Read);
            if (Path.Exists(Content + "/.gsc-previous") || Path.Exists(Content + "/.gsc-stage"))
                throw new IOException("Resolve the interrupted Authoring publication before building.");

            var demos = Children(Defaults + "/Demos").ToArray();
            if (demos.Length > 0)
                Register("Demo", true);

            foreach (var path in demos)
            {
                var name = "Demo/" + Path.GetFileName(path);
                Register(name, true);
                Add(name + "/game.html", Path.Combine(path, "game.html"));
                Add(name + "/snap.png", Path.Combine(path, "snap.png"));
            }

            CheckRequired();
            var agents = ReadDefaultAgents();
            Snapshot(output);
            File.WriteAllBytes(Path.Combine(output, "agents.xml"), agents);
        }

        // Validate the exact bytes being embedded. An empty user catalogue is valid,
        // but a release must provide agents for a new installation.
        private static byte[] ReadDefaultAgents()
        {
            const string path = Defaults + "/agents.xml";
            Guard(path);
            if (File.Exists(path) == false || new FileInfo(path).Length is 0 or > 1024 * 1024)
                throw new InvalidDataException("Defaults/agents.xml is required and must fit within 1 MiB.");

            var bytes = File.ReadAllBytes(path);
            using var input = new MemoryStream(bytes);

            using var reader = XmlReader.Create(input, new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 1024 * 1024
            });

            var root = XElement.Load(reader);
            var agents = root.Element("agents")?.Elements("agent").ToArray();
            if (root.Name != "GameStudioAgents" || (string?)root.Attribute("version") != "1" || agents == null || agents.Length is 0 or > 100)
                throw new InvalidDataException("Defaults/agents.xml must contain a version 1 catalogue with 1 to 100 agents.");

            var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var agent in agents)
            {
                var id = (string?)agent.Attribute("id");
                if (string.IsNullOrWhiteSpace(id) || ids.Add(id) == false || string.IsNullOrWhiteSpace((string?)agent.Element("name"))
                    || Uri.TryCreate((string?)agent.Element("url"), UriKind.Absolute, out var url) == false
                    || url.Scheme != Uri.UriSchemeHttps || url.UserInfo.Length != 0)
                    throw new InvalidDataException("Defaults/agents.xml requires unique agent IDs, names and HTTPS destinations.");
            }

            return bytes;
        }

        internal static void Guard(string path)
        {
            for (var current = Path.GetFullPath(path); current != null; current = Path.GetDirectoryName(current))
            {
                var info = new FileInfo(current);
                if (info.LinkTarget != null || (info.Attributes != (FileAttributes)(-1) && info.Attributes.HasFlag(FileAttributes.ReparsePoint)))
                    throw new InvalidDataException("Content cannot use linked paths. Check " + path);
            }
        }

        internal static IEnumerable<string> Children(string path)
        {
            Guard(path);
            if (Path.Exists(path) == false)
                return [];

            var entries = Directory.EnumerateFileSystemEntries(path).Take(4097).ToArray();
            if (entries.Length > 4096)
                throw new InvalidDataException("Too many demo entries under " + path);

            foreach (var entry in entries)
                Guard(entry);

            return entries.Where(Directory.Exists).OrderBy(entry => Path.GetFileName(entry), Order);
        }

        private void Inventory(string path)
        {
            foreach (var entry in Directory.EnumerateFileSystemEntries(path).OrderBy(entry => Path.GetFileName(entry), Order))
            {
                Guard(entry);
                var relative = Path.GetRelativePath(Data, entry).Replace(Path.DirectorySeparatorChar, '/');
                if (Directory.Exists(entry))
                {
                    Register(relative, true);
                    Inventory(entry);
                }
                else
                    Add(relative, entry);
            }
        }

        private void Register(string name, bool directory)
        {
            if (name.Length > 240 || name.Contains(':') || name.Contains('\\') || name.Any(char.IsControl)
                || _seen.Add(name) == false || _seen.Count > 20000)
                throw new InvalidDataException("Unsafe, duplicate or excessive package path " + name);

            if (directory)
                _directories.Add(name);
        }

        private void Add(string name, string path)
        {
            Register(name, false);
            Guard(path);
            var length = new FileInfo(path).Length;
            if (length > MaximumFile || _files.Count >= 4096)
                throw new InvalidDataException("Package file limit exceeded at " + name);

            var bytes = File.ReadAllBytes(path);
            var hash = Hash(bytes);
            if (length != bytes.Length)
                throw new InvalidDataException("Content changed during packaging. Check " + name);

            if (name.StartsWith("Demo/", StringComparison.Ordinal))
            {
                if (name.EndsWith("/game.html", StringComparison.Ordinal))
                    DemoReader.Validate(bytes);
                else if (bytes.AsSpan().StartsWith(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }) == false)
                    throw new InvalidDataException("Invalid PNG preview " + name);
            }

            _size += bytes.Length;
            if (_size > 256L * 1024 * 1024 || bytes.Length > MaximumFile)
                throw new InvalidDataException("Content exceeds the package size limits.");

            _files.Add((name, path, hash, bytes));
        }

        private void CheckRequired()
        {
            string[] required = ["index.html", "Agent/Prompt/project-prompt.txt", "Agent/Prompt/resource-prompt.txt",
                "Agent/Prompt/create-game-prompt.txt", "Agent/Prompt/port-game-prompt.txt", "Agent/agent-reference.txt",
                "Agent/Patch/v4a.txt", "Agent/Patch/aider.txt", "Agent/Patch/aider-common.txt",
                "Agent/Patch/aider-explicit.txt", "Template/game-template.html"];

            foreach (var name in required)
            {
                if (_files.Any(file => file.Name == name && file.Bytes.Length > 0) == false)
                    throw new InvalidDataException("Missing required authored content " + name);
            }
        }

        private void Snapshot(string output)
        {
            Directory.CreateDirectory(output);
            var manifest = new StringBuilder("<Content version=\"1\">\n");
            foreach (var directory in _directories)
                manifest.Append("  ").Append(new XElement("Directory", new XAttribute("path", directory))).Append('\n');

            for (var i = 0; i < _files.Count; i++)
            {
                var file = _files[i];
                Guard(file.Path);
                if (Hash(File.ReadAllBytes(file.Path)) != file.Hash)
                    throw new InvalidDataException("Content changed during packaging. Rebuild.");

                using var stream = new FileStream(Path.Combine(output, i + ".bin"), FileMode.CreateNew);
                stream.Write(file.Bytes);

                var entry = new XElement("File", new XAttribute("path", file.Name),
                    new XAttribute("resource", "GameStudio.Content.Payload." + i), new XAttribute("sha256", Hash(file.Bytes)));

                manifest.Append("  ").Append(entry).Append('\n');
            }

            var xml = Utf8.GetBytes(manifest.Append("</Content>\n").ToString());
            if (xml.Length > 2 * 1024 * 1024)
                throw new InvalidDataException("Content manifest exceeds the deployment reader limit.");

            using var result = new FileStream(Path.Combine(output, "manifest.xml"), FileMode.CreateNew);
            result.Write(xml);
        }
    }
}
