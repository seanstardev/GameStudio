using System;
using System.IO;
using System.Linq;
using System.Xml;
using System.Xml.Linq;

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
                Check(File.Exists(file) && defaults.Agents.Count == 15, "Cold start creates agents.xml beside the executable");
                var z = defaults.Agents.Single(agent => agent.Id == "z-ai");
                Check(z.Name == "Z.ai" && z.Url == "https://chat.z.ai/" && z.IconSource == "favicon", "Z.ai supports fresh startup icons and new chat navigation");
                var mistral = defaults.Agents.Single(agent => agent.Id == "mistral");
                Check(mistral.Name == "Mistral" && mistral.Url == "https://chat.mistral.ai/work"
                    && mistral.IconSource == "favicon" && mistral.Disabled == false,
                    "Mistral uses the supplied workspace URL, generic fresh favicon and enabled default");

                var dola = defaults.Agents.Single(agent => agent.Id == "dola");
                Check(dola.Name == "Dola" && dola.Url == "https://www.dola.com/chat"
                    && dola.IconSource == "favicon" && dola.Disabled == false,
                    "Dola uses the supplied chat URL, generic fresh favicon and enabled default");
                var original = defaults.Agents[0];
                Check(defaults.Agents.All(agent => agent.DiffFormat == AgentDiffFormatEnum.Default)
                    && AgentDiffFormats.Resolve(AgentDiffFormatEnum.Default) == "aider",
                    "Agents inherit today's Aider default until given an explicit format");

                var edited = new AgentDefinitionDto(original.Id, "Renamed", "https://example.com/icon.png", original.Url,
                    "Custom description", true, "Paused by user", new[] { "Coder" }, "Enable Think", "Reliable uploads", new AgentRatingsDto(5, 4, 3, 2), AgentDiffFormatEnum.V4A);

                var catalog = new AgentCatalogDto(defaults.Agents.Skip(1).Append(edited), defaults.Tags);
                store.Save(catalog);
                var restored = new AgentCatalogStore(directory).LoadOrCreate();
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
                var migrated = new AgentCatalogStore(directory).LoadOrCreate();
                Check(migrated.Agents[0].DiffFormat == AgentDiffFormatEnum.Default && migrated.Agents[^1].DiffFormat == AgentDiffFormatEnum.V4A,
                    "Missing legacy diff preference inherits the default without erasing another agent's explicit choice");
                Check(XDocument.Load(file).Descendants("newChatUrl").Any() == false
                    && migrated.Agents.Last().Id == last.Id && migrated.Agents.Last().Ratings == last.Ratings,
                    "Legacy fresh-chat configuration is removed atomically without losing identity or ratings");
                Check(File.Exists(file + ".bak"), "Saving agents retains the previous XML as a backup");
                var document = XDocument.Load(file);
                document.Root!.Add(new XElement("futureRoot", "preserve"));
                document.Root.Element("agents")!.Elements("agent").Last().Add(new XElement("futureAgent", "preserve"));
                document.Save(file);
                var extensibleStore = new AgentCatalogStore(directory);
                var extensible = extensibleStore.LoadOrCreate();
                extensibleStore.Save(extensible);
                var preserved = XDocument.Load(file);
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
