using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace GameStudio.App
{
    /// <summary>Persists workspace preferences while preserving sections owned by other Studio features.</summary>
    internal sealed class AppSettings
    {
        private readonly string _file;
        private readonly object _gate = new();

        public AppSettings(string workspaceDirectory)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(workspaceDirectory);
            _file = Path.Combine(Path.GetFullPath(workspaceDirectory), "settings.xml");
        }

        public void EnsureCreated()
        {
            lock (_gate)
            {
                if (File.Exists(_file) == false)
                    SaveDocument(EmptyDocument());
                else
                    ReadDocument();
            }
        }

        public string LoadTheme()
        {
            lock (_gate)
            {
                // The original blue palette used the stored name Default. Keep both existing keys stable.
                var stored = ReadDocument().Root?.Element("Theme")?.Value;

                return string.Equals(stored, "Default", StringComparison.OrdinalIgnoreCase)
                    ? "Midnight"
                    : StudioTheme.Resolve(stored);
            }
        }

        public PromptLayoutEnum LoadPromptLayout()
        {
            try
            {
                lock (_gate)
                {
                    var name = ReadDocument().Root?.Element("PromptLayout")?.Value;

                    return name switch
                    {
                        nameof(PromptLayoutEnum.Classic) => PromptLayoutEnum.Classic,
                        nameof(PromptLayoutEnum.Sidebar) => PromptLayoutEnum.Sidebar,
                        _ => PromptLayoutEnum.Integrated
                    };
                }
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or XmlException)
            {
                return PromptLayoutEnum.Integrated;
            }
        }

        public bool TrySavePromptLayout(PromptLayoutEnum layout)
        {
            try
            {
                lock (_gate)
                {
                    var document = ReadDocument();
                    document.Root!.SetElementValue("PromptLayout", layout.ToString());
                    SaveDocument(document);

                    return true;
                }
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or XmlException)
            {
                // A cosmetic preference must never interrupt editing or reset other settings.
                return false;
            }
        }

        public string? LoadDemoVersion()
        {
            lock (_gate)
                return ReadDocument().Root?.Element("DemoVersion")?.Value;
        }

        public void SaveDemoVersion(string version)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(version);
            lock (_gate)
            {
                var document = ReadDocument();

                var root = document.Root
                    ?? throw new InvalidDataException(
                        "settings.xml has no root.");

                root.SetElementValue("DemoVersion", version);
                SaveDocument(document);
            }
        }

        public void SaveTheme(string name)
        {
            ArgumentNullException.ThrowIfNull(name);
            if (StudioTheme.Names.Contains(name) == false)
                throw new ArgumentException(
                    "Choose an available Studio theme.", nameof(name));

            lock (_gate)
            {
                var document = ReadDocument();

                var root = document.Root
                    ?? throw new InvalidDataException(
                        "settings.xml has no root.");

                root.SetElementValue("Theme", name == "Default"
                    ? "Graphite"
                    : name);
                SaveDocument(document);
            }
        }

        public IReadOnlyDictionary<string, DateTimeOffset> LoadAgentAvailability()
        {
            lock (_gate)
            {
                var result = new Dictionary<string, DateTimeOffset>(StringComparer.OrdinalIgnoreCase);

                var entries = ReadDocument().Root?.Element("AgentAvailability")?.Elements("Agent")
                      ?? Enumerable.Empty<XElement>();

                foreach (var entry in entries)
                {
                    var id = (string?)entry.Attribute("id")
                          ?? "";

                    ValidateAgentId(id);

                    var until = XmlConvert.ToDateTimeOffset((string?)entry.Attribute("availableAtUtc")
                          ?? "").ToUniversalTime();

                    if (result.TryAdd(id, until) == false)
                        throw new InvalidDataException("Duplicate agent availability ID.");
                }
                return new ReadOnlyDictionary<string, DateTimeOffset>(result);
            }
        }

        public string? LoadLastAgent()
        {
            lock (_gate)
            {
                var id = ReadDocument().Root?.Element("LastAgent")?.Value;

                return id != null && Regex.IsMatch(id, "\\A[a-zA-Z0-9_-]{1,64}\\z")
                    ? id
                    : null;
            }
        }

        public void SaveLastAgent(string id)
        {
            ValidateAgentId(id);
            lock (_gate)
            {
                var document = ReadDocument();

                var root = document.Root
                      ?? throw new InvalidDataException("settings.xml has no root.");

                root.SetElementValue("LastAgent", id);
                SaveDocument(document);
            }
        }

        public void SaveAgentAvailability(string id, DateTimeOffset? availableAt)
        {
            ValidateAgentId(id);
            lock (_gate)
            {
                var document = ReadDocument();

                var root = document.Root
                      ?? throw new InvalidDataException("settings.xml has no root.");

                var entries = root.Element("AgentAvailability");
                if (entries == null)
                {
                    entries = new XElement("AgentAvailability");
                    root.Add(entries);
                }
                entries.Elements("Agent").Where(item => string.Equals((string?)item.Attribute("id"), id, StringComparison.OrdinalIgnoreCase)).Remove();
                if (availableAt != null)
                    entries.Add(new XElement("Agent", new XAttribute("id", id), new XAttribute("availableAtUtc", XmlConvert.ToString(availableAt.Value.UtcDateTime, XmlDateTimeSerializationMode.Utc))));
                SaveDocument(document);
            }
        }

        private static void ValidateAgentId(string id)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(id);
            if (Regex.IsMatch(id, "\\A[a-zA-Z0-9_-]{1,64}\\z") == false)
                throw new ArgumentException("Use a valid stable agent ID.", nameof(id));
        }

        public string? LoadLastGame(string folder)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(folder);

            lock (_gate)
            {
                var root = ReadDocument().Root;
                if (MatchesFolder(folder) == false)
                    return null;

                var name = root?.Element("LastGame")?.Value;
                if (string.IsNullOrWhiteSpace(name))
                    return null;

                try
                {
                    NativeWorkspaceAdapter.ValidateName(name);

                    return name;
                }
                catch (ArgumentException)
                {
                    return null;
                }
            }
        }

        public IReadOnlyList<string>? LoadOpenGames(string folder)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(folder);
            lock (_gate)
            {
                var root = ReadDocument().Root;
                if (MatchesFolder(folder) == false || root?.Element("OpenGames") is not XElement games)
                    return null;

                var names = new List<string>();
                foreach (var item in games.Elements("Game").Take(100))
                {
                    try
                    {
                        NativeWorkspaceAdapter.ValidateName(item.Value);
                        if (names.Contains(item.Value, StringComparer.OrdinalIgnoreCase) == false)
                            names.Add(item.Value);
                    }
                    catch (ArgumentException)
                    {
                        // Ignore invalid stored names; opening rechecks directories as well.
                    }
                }
                return names.AsReadOnly();
            }
        }

        public void SaveOpenGames(string folder, IReadOnlyList<string> names, string? active)
        {
            ArgumentNullException.ThrowIfNull(names);
            var snapshot = names.ToArray();
            foreach (var name in snapshot)
                NativeWorkspaceAdapter.ValidateName(name);

            if (snapshot.Length > 100 || snapshot.Distinct(StringComparer.OrdinalIgnoreCase).Count() != snapshot.Length
                || (active != null && snapshot.Contains(active, StringComparer.OrdinalIgnoreCase) == false))
                throw new ArgumentException("Open projects and the active project must be consistent.");

            lock (_gate)
            {
                var document = ReadDocument();
                var root = document.Root;
                if (root == null || MatchesFolder(folder) == false)
                    return;

                root.Element("OpenGames")?.Remove();
                root.Add(new XElement("OpenGames", snapshot.Select(name => new XElement("Game", name))));
                root.SetElementValue("LastGame", active);
                SaveDocument(document);
            }
        }

        public void SaveLastGame(string folder, string name)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(folder);
            NativeWorkspaceAdapter.ValidateName(name);

            lock (_gate)
            {
                var document = ReadDocument();
                var root = document.Root;
                // An old selection must never overwrite a newly selected root's settings.
                if (root == null || MatchesFolder(folder) == false || (string?)root.Element("LastGame") == name)
                    return;

                root.SetElementValue("LastGame", name);
                SaveDocument(document);
            }
        }

        public string? LoadPublishFolder(string workspace, string gameName)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(workspace);
            NativeWorkspaceAdapter.ValidateName(gameName);
            var normalized = Path.TrimEndingDirectorySeparator(Path.GetFullPath(workspace));

            lock (_gate)
            {
                return ReadDocument().Root?.Element("Publishing")?.Elements("Game")
                    .FirstOrDefault(item => MatchesPublishGame(item, normalized, gameName))?.Attribute("folder")?.Value;
            }
        }

        public void SavePublishFolder(string workspace, string gameName, string folder)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(workspace);
            ArgumentException.ThrowIfNullOrWhiteSpace(folder);
            NativeWorkspaceAdapter.ValidateName(gameName);
            var normalized = Path.TrimEndingDirectorySeparator(Path.GetFullPath(workspace));
            var destination = Path.GetFullPath(folder);

            lock (_gate)
            {
                var document = ReadDocument();

                var root = document.Root
                    ?? throw new InvalidDataException(
                        "settings.xml has no root.");

                var entries = root.Element("Publishing");
                if (entries == null)
                {
                    entries = new XElement("Publishing");
                    root.Add(entries);
                }
                entries.Elements("Game").Where(item => MatchesPublishGame(item, normalized, gameName)).Remove();
                entries.Add(new XElement("Game", new XAttribute("workspace", normalized), new XAttribute("name", gameName), new XAttribute("folder", destination)));
                SaveDocument(document);
            }
        }

        public void ForgetGame(string workspace, string name)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(workspace);
            NativeWorkspaceAdapter.ValidateName(name);
            var normalized = Path.TrimEndingDirectorySeparator(Path.GetFullPath(workspace));

            lock (_gate)
            {
                var document = ReadDocument();
                var root = document.Root;
                if (root == null)
                    return;
                if (MatchesFolder(workspace))
                {
                    root.Element("OpenGames")?.Elements("Game")
                        .Where(item => string.Equals(item.Value, name, StringComparison.OrdinalIgnoreCase)).Remove();
                    if (string.Equals((string?)root.Element("LastGame"), name, StringComparison.OrdinalIgnoreCase))
                        root.Element("LastGame")?.Remove();
                }
                root.Element("Publishing")?.Elements("Game").Where(item => MatchesPublishGame(item, normalized, name)).Remove();
                SaveDocument(document);
            }
        }

        public void RenamePublishGame(string workspace, string previous, string name)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(workspace);
            NativeWorkspaceAdapter.ValidateName(previous);
            NativeWorkspaceAdapter.ValidateName(name);
            var normalized = Path.TrimEndingDirectorySeparator(Path.GetFullPath(workspace));

            lock (_gate)
            {
                var document = ReadDocument();
                var entries = document.Root?.Element("Publishing");
                var entry = entries?.Elements("Game").FirstOrDefault(item => MatchesPublishGame(item, normalized, previous));
                if (entries == null || entry == null)
                    return;

                entries.Elements("Game").Where(item => item != entry && MatchesPublishGame(item, normalized, name)).Remove();
                entry.SetAttributeValue("name", name);
                SaveDocument(document);
            }
        }

        private static bool MatchesPublishGame(XElement entry, string workspace, string name)
        {
            return string.Equals((string?)entry.Attribute("workspace"), workspace, StringComparison.OrdinalIgnoreCase)
                && string.Equals((string?)entry.Attribute("name"), name, StringComparison.OrdinalIgnoreCase);
        }

        private XDocument ReadDocument()
        {
            if (File.Exists(_file) == false)
                return EmptyDocument();

            var options = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, IgnoreWhitespace = true, MaxCharactersInDocument = 65536 };
            using var reader = XmlReader.Create(_file, options);

            return XDocument.Load(reader);
        }

        private void SaveDocument(XDocument document)
        {
            var temporary = _file + "." + Guid.NewGuid().ToString("N") + ".tmp";

            try
            {
                using (var writer = XmlWriter.Create(temporary, new XmlWriterSettings
                {
                    Encoding = new UTF8Encoding(false), Indent = true, NewLineHandling = NewLineHandling.Entitize
                }))
                    document.Save(writer);
                File.Move(temporary, _file, true);
            }
            finally
            {
                if (File.Exists(temporary))
                    File.Delete(temporary);
            }
        }

        private static XDocument EmptyDocument()
            => new(new XElement("GameStudioSettings"));

        private bool MatchesFolder(string folder)
        {
            return string.Equals(Path.GetDirectoryName(_file), Path.Combine(Path.GetFullPath(folder), "Workspace"),
                StringComparison.OrdinalIgnoreCase);
        }
    }
}
