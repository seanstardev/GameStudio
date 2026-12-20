using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using GameStudio.Engine;

namespace GameStudio.EngineTests
{
    internal static class GoldenPlanChecks
    {
        internal static JsonObject Execute(string command, JsonElement args)
        {
            var catalog = args[0].GetRawText();
            var container = ContainerCodec.ReadCatalog(catalog);
            var original = container.CatalogJson;
            var body = args[1].GetString()!;

            if (command == "applySearchReplace")
                AiderParser.Parse(body);
            else
                V4aParser.Parse(body);

            var plan = new PatchPlanner().Plan(container, body);

            Program.Check(container.CatalogJson == original, "Whole-container planning leaves its input unchanged");

            var operations = new JsonArray();

            foreach (var operation in plan.Operations)
            {
                var entry = new JsonObject
                {
                    ["op"] = operation.Operation,
                    ["path"] = operation.Path,
                    ["description"] = operation.Description
                };

                if (operation.Uid != null)
                    entry["uid"] = operation.Uid;

                operations.Add(entry);
            }

            return new JsonObject
            {
                ["bundle"] = JsonNode.Parse(plan.Container.CatalogJson),
                ["operations"] = operations,
                ["summary"] = plan.Summary
            };
        }

        internal static JsonNode Normalize(JsonNode result, JsonElement original)
        {
            var copy = result.DeepClone();
            var bundle = copy["bundle"]!.AsObject();
            var entries = bundle["entries"]!.AsArray();

            var retained = new HashSet<string>(original.GetProperty("entries").EnumerateArray()
                .Select(entry => entry.GetProperty("uid").GetString()!), StringComparer.Ordinal);

            retained.Add(original.GetProperty("gameUid").GetString()!);
            var fresh = new Dictionary<string, string>(StringComparer.Ordinal);
            var ordered = entries.Select(entry => entry!.DeepClone()).OrderBy(entry => entry["path"]!.GetValue<string>(), StringComparer.Ordinal).ToArray();

            foreach (var entry in ordered)
            {
                var uid = entry["uid"]!.GetValue<string>();

                if (retained.Contains(uid) == false)
                    fresh.Add(uid, "fresh:" + entry["path"]!.GetValue<string>());
            }

            var normalized = new JsonArray();

            foreach (var entry in ordered)
            {
                var uid = entry["uid"]!.GetValue<string>();

                if (fresh.TryGetValue(uid, out var replacement))
                    entry["uid"] = replacement;

                // Frozen patch vectors retain the earlier generated loader. Its source is Engine-owned,
                // not agent-editable; validate it independently before comparing patch semantics.
                if (entry["path"]!.GetValue<string>() == "host/bridge.js")
                {
                    var current = ContainerCodec.Read(ContainerCodec.Write(ContainerCodec.ReadCatalog(original.GetRawText())))
                        .Resources.Single(resource => resource.Path == "host/bridge.js");

                    var lines = entry["lines"]!.AsArray();

                    var originalBridge = original.GetProperty("entries").EnumerateArray()
                        .Single(resource => resource.GetProperty("path").GetString() == "host/bridge.js");

                    var originalLines = JsonNode.Parse(originalBridge.GetProperty("lines").GetRawText());

                    Program.Check(JsonNode.DeepEquals(lines, originalLines)
                        || string.Join("\n", lines.Select(line => line!.GetValue<string>())) == current.Text,
                        "Golden generated bridge is the pinned original or current verified loader");

                    entry["lines"] = originalLines;
                }

                if (entry["path"]!.GetValue<string>() == "project-manifest.json")
                {
                    var text = string.Join("\n", entry["lines"]!.AsArray().Select(line => line!.GetValue<string>()));
                    var manifest = JsonNode.Parse(text)!;

                    ReplaceUids(manifest, fresh);
                    entry["lines"] = manifest;
                }

                normalized.Add(entry);
            }

            bundle["entries"] = normalized;
            ReplaceUids(copy["operations"]!, fresh);

            return copy;
        }

        // The frozen oracle predates the name cutover. Only adapt its expected output.
        // A writer that restores either field must still fail the full comparison.
        internal static void ApplyNameCutover(JsonNode expected, JsonElement original)
        {
            var bundle = expected["bundle"]!.AsObject();

            var manifest = bundle["entries"]!.AsArray()
                .Single(entry => entry!["path"]!.GetValue<string>() == "project-manifest.json")!["lines"]!.AsObject();

            var name = original.GetProperty("projectName").GetString();
            Program.Check(bundle["projectName"]!.GetValue<string>() == name && manifest["project"]!.GetValue<string>() == name,
                "Both retired names in the frozen expectation match the input");
            bundle.Remove("projectName");
            manifest.Remove("project");
        }

        private static void ReplaceUids(JsonNode node, IReadOnlyDictionary<string, string> replacements)
        {
            if (node is JsonObject item)
            {
                foreach (var key in item.Select(pair => pair.Key).ToArray())
                {
                    if (key == "uid" && item[key] is JsonValue value && value.TryGetValue<string>(out var text)
                        && replacements.TryGetValue(text, out var replacement))
                        item[key] = replacement;
                    else if (item[key] != null)
                        ReplaceUids(item[key]!, replacements);
                }
            }
            else if (node is JsonArray array)
            {
                foreach (var child in array)
                {
                    if (child != null)
                        ReplaceUids(child, replacements);
                }
            }
        }
    }
}
