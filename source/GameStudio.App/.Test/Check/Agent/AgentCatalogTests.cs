using System;
using System.IO;
using System.Linq;
using System.Xml;
using System.Xml.Linq;
using GameStudio.Content;

namespace GameStudio.App
{
    internal static class AgentCatalogTests
    {
        public static void Run()
        {
            var directory = Path.Combine(Path.GetTempPath(), "agent-catalog-" + Guid.NewGuid());
            Directory.CreateDirectory(directory);

            try
            {
                var store = new AgentCatalogStore(directory);
                var defaults = store.LoadOrCreate();
                var file = Path.Combine(directory, "agents.xml");

                using var seed = typeof(ContentStore).Assembly.GetManifestResourceStream("GameStudio.Content.DefaultAgents.xml")
                    ?? throw new InvalidDataException("Missing embedded catalogue");

                var supplied = XDocument.Load(seed).Descendants("agent").ToArray();
                Check(supplied.Length > 0 && defaults.Agents.Select(agent => agent.Id).SequenceEqual(supplied.Select(agent => (string?)agent.Attribute("id"))),
                    "Cold start loads every supplied agent in published order");
                Check(defaults.Agents.Select(agent => agent.Disabled).SequenceEqual(supplied.Select(agent => (bool?)agent.Attribute("disabled")
                    ?? false)),
                    "Published disabled states survive first launch");
                Check(defaults.Agents.Select(agent => agent.DiffFormat).SequenceEqual(supplied.Select(agent => AgentDiffFormats.Read((string?)agent.Element("diffFormat")))),
                    "Published patch preferences survive first launch");
                Check(AgentDiffFormats.Resolve(AgentDiffFormatEnum.Default) == "aider", "Default format resolves to Aider");

                // Exercise editing with stable user records independent of the changing release catalogue.
                var original = defaults.Agents[0];
                var custom = new AgentDefinitionDto("local-test", "Custom", "favicon", "https://example.invalid/", "", false, "", Array.Empty<string>());

                var edited = new AgentDefinitionDto(original.Id, "Renamed", "https://example.com/icon.png", original.Url,
                    "Custom description", true, "Paused by user", new[] { "Coder" }, "Enable Think", "Reliable uploads", new AgentRatingsDto(5, 4, 3, 2), AgentDiffFormatEnum.V4A);

                var catalog = new AgentCatalogDto(new[] { custom, edited }, new[] { "Coder" });
                store.Save(catalog);
                var userBytes = File.ReadAllBytes(file);
                var restored = new AgentCatalogStore(directory).LoadOrCreate();
                Check(File.ReadAllBytes(file).SequenceEqual(userBytes) && restored.Agents.Count == 2 && restored.Agents[0].Id == custom.Id,
                    "Reopening preserves custom agents, edits, order and removals byte for byte");
                var last = restored.Agents[^1];
                Check(last.DiffFormat == AgentDiffFormatEnum.V4A && restored.Agents[0].DiffFormat == AgentDiffFormatEnum.Default,
                    "Explicit diff format and inherited Default round-trip independently in agents.xml");
                Check(last.Id == original.Id && last.Name == "Renamed" && last.Disabled && last.DisabledReason == "Paused by user", "Agent order, identity and availability round-trip");

                var expectedTags = DevelopmentSwitches.GlobalAgentTagsEnabled
                    ? edited.Tags
                    : Array.Empty<string>();

                Check(last.IconSource == edited.IconSource && last.Description == edited.Description && last.Tags.SequenceEqual(expectedTags),
                    "Agent description and manual icon override round-trip; tags follow the configured feature policy");
                Check(last.UsageInstruction == "Enable Think" && last.Notes == "Reliable uploads"
                    && last.Ratings == new AgentRatingsDto(5, 4, 3, 2), "Usage instruction, notes and all four ratings survive a new store instance");
                Check(restored.Agents.First().UsageInstruction == "" && restored.Agents.First().Notes == ""
                    && restored.Agents.First().Ratings == new AgentRatingsDto(), "New optional metadata defaults empty and ratings default Unknown");
                var legacy = XDocument.Load(file);
                legacy.Descendants("diffFormat").First().Remove();
                legacy.Root!.Element("agents")!.Elements("agent").Last().Add(new XElement("newChatUrl", "not a valid URL"));
                legacy.Save(file);
                var legacyBytes = File.ReadAllBytes(file);
                var migrated = new AgentCatalogStore(directory).LoadOrCreate();
                Check(migrated.Agents[0].DiffFormat == AgentDiffFormatEnum.Default && migrated.Agents[^1].DiffFormat == AgentDiffFormatEnum.V4A,
                    "Missing legacy diff preference inherits the default without erasing another agent's explicit choice");
                Check(File.ReadAllBytes(file).SequenceEqual(legacyBytes) && migrated.Agents.Last().Ratings == last.Ratings,
                    "Reading a legacy catalogue never rewrites it");
                Check(File.Exists(file + ".bak"), "Saving agents retains the previous XML as a backup");
                var document = XDocument.Load(file);
                document.Root!.Add(new XElement("futureRoot", "preserve"));
                document.Root.Element("agents")!.Elements("agent").Last().Add(new XElement("futureAgent", "preserve"));
                document.Save(file);
                var extensibleStore = new AgentCatalogStore(directory);
                var extensible = extensibleStore.LoadOrCreate();
                extensibleStore.Save(extensible);
                var preserved = XDocument.Load(file);
                Check(preserved.Descendants("newChatUrl").Any() == false, "An explicit save omits obsolete fresh-chat settings");
                Check(preserved.Root!.Element("futureRoot")?.Value == "preserve" && preserved.Descendants("futureAgent").Single().Value == "preserve", "Unknown future XML elements survive settings changes");
                Reject(() => store.Save(new AgentCatalogDto(new[] { original, original }, defaults.Tags)), "Duplicate agent IDs are rejected");
                var unsafeAgent = new AgentDefinitionDto("bad", "Bad", "favicon", "file:///C:/secret", "", false, "", Array.Empty<string>());
                Reject(() => store.Save(new AgentCatalogDto(new[] { unsafeAgent }, defaults.Tags)), "Non-HTTPS agent destinations are rejected");
                var beforeLimit = File.ReadAllBytes(file);

                var tooLarge = Enumerable.Range(0, 90).Select(index => new AgentDefinitionDto("limit-" + index, "Limit", "favicon",
                    "https://example.invalid/", "", false, "", Array.Empty<string>(), "", new string('中', 4000), null));

                Reject(() => store.Save(new AgentCatalogDto(tooLarge, Array.Empty<string>())), "Catalog byte limit rejects oversized serialized notes before replacing the file");
                Check(File.ReadAllBytes(file).SequenceEqual(beforeLimit) && Directory.GetFiles(directory, "*.tmp").Length == 0,
                    "Oversized save preserves the original catalog and cleans its owned temporary file");
                var invalidRating = XDocument.Load(file);
                invalidRating.Root!.Element("agents")!.Elements("agent").Last().Element("ratings")!.SetElementValue("integration", 6);
                invalidRating.Save(file);
                var invalidBytes = File.ReadAllBytes(file);
                Reject(() => new AgentCatalogStore(directory).LoadOrCreate(), "Out-of-range persisted ratings are rejected without inventing a score");
                Check(File.ReadAllBytes(file).SequenceEqual(invalidBytes), "Invalid ratings leave the existing XML untouched");
                store.Save(catalog);

                var empty = new AgentCatalogDto(Array.Empty<AgentDefinitionDto>(), defaults.Tags);
                var badFormat = XDocument.Load(file);
                badFormat.Descendants("diffFormat").First().Value = "unsupported";
                badFormat.Save(file);
                var badFormatBytes = File.ReadAllBytes(file);
                Reject(() => new AgentCatalogStore(directory).LoadOrCreate(), "Unknown persisted diff formats are reported without silently changing syntax");
                Check(File.ReadAllBytes(file).SequenceEqual(badFormatBytes), "Invalid diff preferences preserve the original catalog");
                store.Save(empty);
                Check(new AgentCatalogStore(directory).LoadOrCreate().Agents.Count == 0, "All agents can be disabled or removed without losing the settings entry point");
                var formats = Enum.GetValues<AgentDiffFormatEnum>();

                var formatAgents = formats.Select(format => new AgentDefinitionDto("format-" + format, format.ToString(), "favicon", "https://example.invalid/",
                    "", false, "", Array.Empty<string>(), "", "", null, format));

                store.Save(new AgentCatalogDto(formatAgents, Array.Empty<string>()));
                Check(new AgentCatalogStore(directory).LoadOrCreate().Agents.Select(agent => agent.DiffFormat).SequenceEqual(formats),
                    "Default, V4A, Aider and Aider Explicit all survive fresh XML loading as distinct preferences");
                File.WriteAllText(file, "<!DOCTYPE x [<!ENTITY e SYSTEM 'file:///x'>]><x>&e;</x>");
                var before = File.ReadAllBytes(file);

                try
                {
                    new AgentCatalogStore(directory).LoadOrCreate();

                    throw new InvalidOperationException(
                        "Unsafe agents XML was accepted.");
                }
                catch (XmlException)
                {
                    Check(File.ReadAllBytes(file).SequenceEqual(before), "Unsafe XML is rejected without overwriting the user's file");
                }
            }
            finally
            {
                Directory.Delete(directory, true);
            }
        }

        private static void Reject(Action action, string message)
        {
            try
            {
                action();

                throw new InvalidOperationException(
                    "Invalid agent catalog was accepted.");
            }
            catch (InvalidDataException)
            {
                Console.WriteLine("PASS " + message);
            }
        }

        private static void Check(bool condition, string message)
        {
            if (condition == false)
                throw new InvalidOperationException(message);

            Console.WriteLine("PASS " + message);
        }
    }
}
