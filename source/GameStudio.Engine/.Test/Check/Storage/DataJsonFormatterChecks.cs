using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using GameStudio.Engine;

namespace GameStudio.EngineTests
{
    internal static class DataJsonFormatterChecks
    {
        internal static async Task RunAsync()
        {
            var cases = new[]
            {
                "null", "[]", "{}",
                "{\"n\":[1e-30,90071992547409931234567890,1.230000000000000000000001,-0]}",
                "[{\"z\":1,\"a\":2},{\"a\":3,\"z\":4},{\"only\":5}]",
                "{\"x\":1,\"x\":2,\"unicode\":\"\u96ea \ud83d\ude00 \\u0061 </script> \\\\ \\\" \\n\"}",
                "{\"long\":\"" + new string('x', 600) + "\"}",
                "{\"items\":[" + string.Join(",", Enumerable.Range(0, 100).Select(index => "{\"x\":" + index + ",\"label\":\"sample\"}")) + "]}"
            };

            foreach (var json in cases)
            {
                var formatted = DataJsonFormatter.Format(json);

                Program.Check(Tokens(json).SequenceEqual(Tokens(formatted)),
                    "Data formatting preserves token order, duplicate keys, number spellings and escaped strings");
                Program.Check(DataJsonFormatter.Format(formatted) == formatted,
                    "Data formatting is idempotent");
                Program.Check(formatted.EndsWith("\n", StringComparison.Ordinal) && formatted.Contains('\r') == false,
                    "Data formatting uses LF and a final newline");

                if (json.Contains(new string('x', 600), StringComparison.Ordinal) == false)
                {
                    Program.Check(formatted.Split('\n').All(line => line.Length <= 160),
                        "Ordinary Data tokens wrap at the tested 160-character target");
                }
            }

            var deep = new string('[', 10000) + "0" + new string(']', 10000);

            Program.Check(DataJsonFormatter.FormatSource(deep, "data/deep.json") == deep,
                "Deep source JSON stays valid and verbatim without entering the recursive formatter");

            await PersistenceAsync();
        }

        private static async Task PersistenceAsync()
        {
            const string legacy = "{\r\n  \"x\": 1,\r\n  \"y\": 2\r\n}\r\n";
            var root = ContainerChecks.Fixture().CopyCatalog();
            var entries = root["entries"]!.AsArray();

            foreach (var key in new[] { "layout", "untouched" })
            {
                entries.Add(new JsonObject
                {
                    ["uid"] = "uid_format_" + key,
                    ["path"] = "data/" + key + ".json",
                    ["mediaType"] = "application/json",
                    ["lines"] = ContainerCodec.Lines(legacy)
                });
            }

            var original = ContainerCodec.WriteCatalog(root);
            var storage = new MemoryProjectStorage();
            storage.Seed("game.html", original);
            var session = await ProjectSession.OpenAsync(storage);
            session.DataPlanner = TestUserPlanner.Instance;

            try
            {
                Program.Check(storage.Text("game.html") == original, "Opening does not reformat legacy Data");
                var user = TestUserPlanner.Create(storage);

                await user.WriteAsync("user", "slot", "{\"score\":1}", null);

                Program.Check(storage.Text("game.html") == original, "User saves do not reformat embedded Data");
                var before = (await session.ReadAuthoredAsync()).Single(item => item.Key == "layout");
                var other = (await session.ReadAuthoredAsync()).Single(item => item.Key == "untouched");
                var noop = await session.WriteAuthoredAsync("layout", "{\"x\":1,\"y\":2}", before.Revision);

                Program.Check(noop.Saved == false && storage.Text("game.html") == original,
                    "Equivalent Data saves leave pre-existing bytes unchanged");
                await session.WriteAuthoredAsync("layout", "{\"x\":3,\"y\":2}", before.Revision);
                var changed = storage.Text("game.html")!;
                var container = ContainerCodec.Read(changed);

                Program.Check(container.Resources.Single(item => item.Path == "data/layout.json").Text == "{\"x\":3,\"y\":2}\n",
                    "A changed runtime Data save uses the approved compact profile");
                Program.Check(container.Resources.Single(item => item.Path == "data/untouched.json").Text == legacy
                    && (await session.ReadAuthoredAsync()).Single(item => item.Key == "untouched").Revision == other.Revision,
                    "Saving one document preserves unrelated Data bytes and revisions");
                var export = await SourceExport.PrepareAsync(Encoding.UTF8.GetBytes(changed), "Reference");

                Program.Check(export.Corpus.Contains("{\"x\":3,\"y\":2}\n", StringComparison.Ordinal),
                    "Agent corpus contains exactly the compact stored Data text");
                var rows = await session.ReadHistoryAsync();

                await session.ChangeHistoryAsync(HistoryDirectionEnum.Undo, new[] { rows[0].Name });

                Program.Check(storage.Text("game.html") == original, "Undo restores exact old Data formatting");

                await session.CloseAsync();

                session = await ProjectSession.OpenAsync(storage);

                await session.ChangeHistoryAsync(HistoryDirectionEnum.Redo, new[] { rows[0].Name });

                Program.Check(storage.Text("game.html") == changed, "Redo after reopen restores exact formatted image");

                foreach (var format in new[] { "v4a", "aider" })
                {
                    var input = ContainerCodec.Read(original);
                    var planner = new PatchPlanner();
                    var patch = Patch(format, "data/layout.json", legacy, "{\n \"x\": 4,\n \"y\": 2\n}\n");
                    var plan = planner.Plan(input, patch);

                    Program.Check(plan.Container.Resources.Single(item => item.Path == "data/layout.json").Text == "{\"x\":4,\"y\":2}\n",
                        "Both source patch formats compact changed Data after matching original lines");
                    Program.Check(plan.Container.Resources.Single(item => item.Path == "data/untouched.json").Text == legacy,
                        "Source patch does not reformat unrelated Data");
                    var unrelated = planner.Plan(input, Patch(format, "x.js", "a\nb\nc\n", "a\nB\nc\n"));

                    Program.Check(unrelated.Container.Resources.Single(item => item.Path == "data/layout.json").Text == legacy,
                        "Unrelated source patches leave Data unchanged");
                    var added = planner.Plan(input, Patch(format, "data/new.json", "", "{\n \"new\": true\n}\n"));

                    Program.Check(added.Container.Resources.Single(item => item.Path == "data/new.json").Text == "{\"new\":true}\n",
                        "Added Data JSON receives the same profile");

                    foreach (var invalid in new[] { "", " ", "{\"x\":}", "[1,]", "/*comment*/{}", "{} {}", new string('[', 1000) + "x" })
                    {
                        var error = Program.Rejected(() => planner.Plan(input, Patch(format, "data/layout.json", legacy, invalid)));

                        Program.Check(error.Diagnostic.Code == "module-invalid" && error.Diagnostic.Path == "data/layout.json"
                            && error.Message.Contains("Invalid JSON document", StringComparison.Ordinal),
                            "Malformed Data patch retains normal path-bound JSON diagnostics in both formats");
                        Program.Check(storage.Text("game.html") == changed && (await session.ReadHistoryAsync()).Count == 1,
                            "Rejected patch planning cannot mutate live storage or History");
                    }
                }

                var moved = new PatchPlanner().Plan(ContainerCodec.Read(original),
                    "*** Begin Patch\n*** Update File: data/layout.json\n*** Move to: data/moved.json\n@@\n-  \"x\": 1,\n+  \"x\": 5,\n*** End Patch\n");

                Program.Check(moved.Container.Resources.Single(item => item.Path == "data/moved.json").Text == "{\"x\":5,\"y\":2}\n",
                    "Moved Data JSON formats at its final path");
            }
            finally
            {
                await session.CloseAsync();
            }
        }

        private static string Patch(string format, string path, string before, string after)
        {
            if (format == "aider")
                return path + "\n<<<<<<< SEARCH\n" + before + "=======\n" + after + "\n>>>>>>> REPLACE\n";

            if (before.Length == 0)
                return "*** Begin Patch\n*** Add File: " + path + "\n" + string.Join("\n", after.TrimEnd('\n').Split('\n').Select(line => "+" + line)) + "\n*** End Patch\n";

            return "*** Begin Patch\n*** Update File: " + path + "\n@@\n"
                + string.Join("\n", before.Replace("\r\n", "\n").TrimEnd('\n').Split('\n').Select(line => "-" + line)) + "\n"
                + string.Join("\n", after.TrimEnd('\n').Split('\n').Select(line => "+" + line)) + "\n*** End Patch\n";
        }

        private static IReadOnlyList<string> Tokens(string json)
        {
            var reader = new Utf8JsonReader(Encoding.UTF8.GetBytes(json));
            var tokens = new List<string>();

            while (reader.Read())
                tokens.Add(reader.TokenType + ":" + Encoding.UTF8.GetString(reader.ValueSpan));

            return tokens;
        }
    }
}
