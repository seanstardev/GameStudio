using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace GameStudio.App
{
    /// <summary>Loads and validates the agent catalogue and persists workspace-specific agent settings.</summary>
    internal sealed class AgentCatalogStore
    {
        private readonly string _path;
        private XDocument? _document;

        public AgentCatalogStore(string workspaceDirectory)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(workspaceDirectory);
            _path = Path.Combine(Path.GetFullPath(workspaceDirectory), "agents.xml");
        }

        public AgentCatalogDto LoadOrCreate()
        {
            if (File.Exists(_path) == false)
            {
                var defaults = Defaults();
                Save(defaults);

                return defaults;
            }

            var options = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, IgnoreWhitespace = true, MaxCharactersInDocument = 1024 * 1024 };
            XDocument document;
            using (var reader = XmlReader.Create(_path, options))
                document = XDocument.Load(reader);
            var root = document.Root;
            if (root?.Name != "GameStudioAgents" || (string?)root.Attribute("version") != "1")
                throw new InvalidDataException(
                    "agents.xml has an unsupported root or version.");

            var entries = root.Element("agents")?.Elements("agent")
                ?? Enumerable.Empty<XElement>();

            var tags = DevelopmentSwitches.GlobalAgentTagsEnabled
                ? root.Element("tags")?.Elements("tag").Select(tag => tag.Value)
                    ?? Array.Empty<string>()
                : Array.Empty<string>();

            var catalog = new AgentCatalogDto(entries.Select(ReadAgent), tags);

            Validate(catalog);
            _document = new XDocument(document);
            if (entries.Any(entry => entry.Elements("newChatUrl").Any()))
                Save(catalog);

            return catalog;
        }

        public void Save(AgentCatalogDto catalog)
        {
            ArgumentNullException.ThrowIfNull(catalog);
            Validate(catalog);

            var document = _document == null
                ? new XDocument(new XElement("GameStudioAgents", new XAttribute("version", "1")))
                : new XDocument(_document);

            var root = document.Root

                    ?? throw new InvalidDataException(
                    "Agent catalog has no root.");

            var oldAgents = root.Element("agents");
            var agents = new XElement("agents");
            var tagsEnabled = DevelopmentSwitches.GlobalAgentTagsEnabled;
            foreach (var agent in catalog.Agents)
            {
                var old = oldAgents?.Elements("agent").FirstOrDefault(element => (string?)element.Attribute("id") == agent.Id);

                var element = old == null
                    ? new XElement("agent")
                    : new XElement(old);

                element.SetAttributeValue("id", agent.Id);
                element.SetAttributeValue("disabled", agent.Disabled);
                element.SetElementValue("name", agent.Name);
                element.SetElementValue("iconSource", agent.IconSource);
                element.SetElementValue("url", agent.Url);
                element.Elements("newChatUrl").Remove();
                element.SetElementValue("description", agent.Description);
                element.SetElementValue("disabledReason", agent.DisabledReason);
                element.SetElementValue("usageInstruction", agent.UsageInstruction);
                element.SetElementValue("notes", agent.Notes);
                element.SetElementValue("diffFormat", AgentDiffFormats.Write(agent.DiffFormat));
                element.SetElementValue("maxProjectPartBytes", agent.MaxProjectPartBytes);
                element.SetElementValue("preferForResources", agent.PreferForResources
                    ? true
                    : null);
                var ratings = element.Element("ratings");
                if (ratings == null)
                {
                    ratings = new XElement("ratings");
                    element.Add(ratings);
                }
                foreach (var category in Enum.GetValues<AgentRatingEnum>())
                    ratings.SetElementValue(category.ToString().ToLowerInvariant(), agent.Ratings.Get(category));
                ratings.Elements("tools").Remove();
                if (tagsEnabled)
                    Replace(element, "tags", new XElement("tags", agent.Tags.Select(tag => new XElement("tag", tag))));
                else
                    element.Elements("tags").Remove();
                agents.Add(element);
            }

            Replace(root, "agents", agents);
            if (tagsEnabled)
                Replace(root, "tags", new XElement("tags", catalog.Tags.Select(tag => new XElement("tag", tag))));
            else
                root.Elements("tags").Remove();
            var temporary = _path + "." + Guid.NewGuid().ToString("N") + ".tmp";

            try
            {
                document.Save(temporary);
                if (new FileInfo(temporary).Length > 1024 * 1024)
                    throw new InvalidDataException(
                        "Keep agents.xml within 1 MiB.");
                if (File.Exists(_path))
                    File.Copy(_path, _path + ".bak", true);

                File.Move(temporary, _path, true);
                _document = document;
            }
            finally
            {
                if (File.Exists(temporary))
                    File.Delete(temporary);
            }
        }

        public static void Validate(AgentCatalogDto catalog)
        {
            ArgumentNullException.ThrowIfNull(catalog);
            if (catalog.Agents.Count > 100 || catalog.Tags.Count > 100)
                throw new InvalidDataException(
                    "Keep the agent catalog within 100 agents and 100 tags.");

            var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var tags = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var tag in catalog.Tags)
            {
                if (tag != tag.Trim() || tag.Length > 48 || tags.Add(tag) == false)
                    throw new InvalidDataException(
                        "Tags must be unique, trimmed and at most 48 characters.");
            }

            foreach (var agent in catalog.Agents)
            {
                if (Regex.IsMatch(agent.Id, "\\A[a-zA-Z0-9_-]{1,64}\\z") == false || ids.Add(agent.Id) == false
                    || string.IsNullOrWhiteSpace(agent.Name) || agent.Name.Length > 100
                    || agent.Description.Length > 4000 || agent.DisabledReason.Length > 1000
                    || agent.UsageInstruction.Length > 4000 || agent.Notes.Length > 4000)
                    throw new InvalidDataException(
                        "Agents require unique stable IDs, a short name and bounded descriptions.");

                RequireHttps(agent.Url);
                if (agent.IconSource != "favicon")
                    RequireHttps(agent.IconSource);

                if (agent.Tags.Any(tag => tags.Contains(tag) == false) || agent.Tags.Distinct(StringComparer.OrdinalIgnoreCase).Count() != agent.Tags.Count)
                    throw new InvalidDataException(
                        "Assign only unique tags defined in the catalog.");
            }
        }

        public static AgentCatalogDto Defaults()
        {
            return new AgentCatalogDto(new[]
            {
                Agent("chatgpt", "ChatGPT", "https://chatgpt.com/", "General reasoning, coding and creative work."),
                Agent("gemini", "Gemini", "https://gemini.google.com/", "Google's general-purpose AI assistant."),
                Agent("claude", "Claude", "https://claude.ai/", "Coding, analysis and writing."),
                Agent("google-ai-studio", "Google AI Studio", "https://aistudio.google.com/", "Workspace for Google's AI models."),
                Agent("arena", "Arena", "https://arena.ai/", "Explore and compare AI models."),
                Agent("qwen", "Qwen", "https://chat.qwen.ai/", "General-purpose Qwen assistant."),
                Agent("grok", "Grok", "https://grok.com/", "General-purpose Grok assistant."),
                Agent("copilot", "Copilot", "https://copilot.microsoft.com/", "Microsoft's AI assistant."),
                Agent("deepseek", "DeepSeek", "https://chat.deepseek.com/", "Reasoning and coding assistant."),
                Agent("kimi", "Kimi", "https://www.kimi.ai/", "General-purpose Kimi assistant."),
                Agent("minimax-agent", "MiniMax Agent", "https://agent.minimax.io/", "MiniMax agent workspace."),
                Agent("meta-ai", "Meta AI", "https://www.meta.ai/", "Meta's AI assistant."),
                Agent("z-ai", "Z.ai", "https://chat.z.ai/", "Z.ai chat."),
                Agent("mistral", "Mistral", "https://chat.mistral.ai/work", "Mistral AI chat."),
                Agent("dola", "Dola", "https://www.dola.com/chat", "Dola AI chat.")
            }, new[]
            {
                "Coder",
                "Artist",
                "Midi",
                "Story"
            });
        }

        private static AgentDefinitionDto ReadAgent(XElement element)
        {
            var tags = DevelopmentSwitches.GlobalAgentTagsEnabled
                ? element.Element("tags")?.Elements("tag").Select(tag => tag.Value)
                    ?? Array.Empty<string>()
                : Array.Empty<string>();

            return new AgentDefinitionDto(
                (string?)element.Attribute("id")
                    ?? "",
                (string?)element.Element("name")
                    ?? "",
                (string?)element.Element("iconSource")
                    ?? "favicon",
                (string?)element.Element("url")
                    ?? "",
                (string?)element.Element("description")
                    ?? "",
                (bool?)element.Attribute("disabled")
                    ?? false,
                (string?)element.Element("disabledReason")
                    ?? "",
                tags,
                (string?)element.Element("usageInstruction")
                    ?? "",
                (string?)element.Element("notes")
                    ?? "",
                new AgentRatingsDto(ReadRating(element, "availability"), ReadRating(element, "intelligence"),
                    ReadRating(element, "speed"), ReadRating(element, "integration")), AgentDiffFormats.Read((string?)element.Element("diffFormat")), (int?)element.Element("maxProjectPartBytes"))
            {
                PreferForResources = (bool?)element.Element("preferForResources")
                    ?? false
            };
        }

        private static int ReadRating(XElement element, string category)
        {
            var text = (string?)element.Element("ratings")?.Element(category);
            if (text == null)
                return 0;
            if (int.TryParse(text, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var value)
                && value is >= 0 and <= 5)
                return value;

            throw new InvalidDataException(
                "Agent rating " + category + " must be Unknown (0) or between 1 and 5.");
        }

        private static AgentDefinitionDto Agent(string id, string name, string url, string description)
            => new(id, name, "favicon", url, description, false, "", Array.Empty<string>());

        private static void RequireHttps(string text)
        {
            if (Uri.TryCreate(text, UriKind.Absolute, out var uri) == false || uri.Scheme != "https" || uri.UserInfo.Length != 0)
                throw new InvalidDataException(
                    "Agent and icon URLs must be absolute HTTPS URLs without embedded credentials.");
        }

        private static void Replace(XElement parent, string name, XElement replacement)
        {
            var old = parent.Element(name);
            if (old == null)
                parent.Add(replacement);
            else
                old.ReplaceWith(replacement);
        }
    }
}
