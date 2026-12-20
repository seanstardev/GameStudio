using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using GameStudio.Engine;

namespace GameStudio.EngineTests
{
    internal static class MultipartChecks
    {
        internal static async Task RunAsync(string? output = null, string[]? examples = null)
        {
            var catalog = JsonNode.Parse(ContainerChecks.Fixture().CatalogJson)!.AsObject();
            var large = string.Concat(Enumerable.Range(0, 1700).Select(index => "row-" + index.ToString("D4") + " original value and context\n"));
            Add("large.txt", large);
            Add("empty.txt", "");
            var longLine = new string('x', 10000);
            Add("long.txt", longLine);
            Add("repeat.txt", "first\nsame\nend\nsecond\nsame\nend\n");
            foreach (var number in Enumerable.Range(0, 35))
                Add("small/" + number.ToString("D2") + ".txt", "tiny\n");
            Add("unicode/café.txt", "  café 😀\r\n\rbare\n```text\n## File: pretend.txt\nno final newline");
            var container = ContainerCodec.ReadCatalog(catalog.ToJsonString());
            var export = await SourceExport.PrepareAsync(Encoding.UTF8.GetBytes(ContainerCodec.Write(container)), "# Reference\nRead-only reference\n");
            foreach (var format in new[] { "v4a", "aider", "aider-explicit" })
            {
                var explicitLines = format == "aider-explicit";
                var full = export.ProjectAttachments(explicitLines);
                Program.Check(full.Count == 1 && full[0].Filename == $"project-{full[0].UploadSet!.Value.ToString("N")[..12]}.txt"
                    && full[0].Text == export.Attachment(explicitLines: explicitLines).Text.Replace("# Game Studio project source\n\n",
                        "# Game Studio project source\n\nUpload ID: " + full[0].Filename[8..20] + "\n\n", StringComparison.Ordinal), "Full file identifies this upload: " + format);
                Program.Check(export.ProjectAttachments(explicitLines, 1600000).Count == 1,
                    "A fitting numbered project uses one file without an unnecessary separate index: " + format);
                var parts = export.ProjectAttachments(explicitLines, 4096);
                Program.Check(parts.Count > 3 && parts.All(part => part.CopyBytes().Length <= 4096 || part.Text.Contains(longLine)), "Final serialized parts respect target except the intact oversized source line: " + format);
                Program.Check(parts.Count(part => part.Text.Contains(" | start: ")) > 1, "Large source index is split into bounded leading parts: " + format);
                var restored = Decode(parts);
                Program.Check(restored.Count == export.Documents.Count && export.Documents.All(document => restored[document.Path] == document.Text),
                    "Exact reconstruction, including Unicode, endings and empty documents: " + format);
                Program.Check(parts.Select(part => part.Filename).SequenceEqual(parts.Select(part => part.Filename).OrderBy(name => name, StringComparer.Ordinal)),
                    "Numbered attachments sort in reading order: " + format);
                Program.Check(parts.All(part => part.Text.Contains("Upload set: ")) && restored.ContainsKey("agent-reference.txt") == false,
                    "Upload-set identity and read-only appendix remain transport metadata: " + format);

                var fragments = Fragments(parts).Where(item => item.Path == "large.txt").ToArray();
                var left = fragments[0].Text.Split('\n').Where(line => line.Length > 0).Last();
                var right = fragments[1].Text.Split('\n')[0];
                var search = left + "\n" + right + "\n";
                var replacement = left.Replace("original", "updated") + "\n" + right.Replace("original", "updated") + "\n";
                var body = Patch(format, search, replacement);
                var planned = new PatchPlanner().Plan(container, body);
                Program.Check(planned.Container.Resources.Single(item => item.Path == "large.txt").Text == large.Replace(search, replacement),
                    "Ordinary patch matches across a transport boundary: " + format);
                var first = Patch(format, left + "\n", left.Replace("original", "updated") + "\n");
                var second = Patch(format, right + "\n", right.Replace("original", "updated") + "\n");
                var next = new PatchPlanner().Plan(new PatchPlanner().Plan(container, first).Container, second);
                Program.Check(next.Container.Resources.Single(item => item.Path == "large.txt").Text == large.Replace(search, replacement),
                    "Separate boundary edits preserve normal operation semantics: " + format);
                Program.Rejected(() => new PatchPlanner().Plan(container, body.Replace("large.txt", parts[0].Filename)));
                var repeated = Patch(format, "second\nsame\nend\n", "second\nchanged\nend\n").Replace("large.txt", "repeat.txt");
                Program.Check(new PatchPlanner().Plan(container, repeated).Container.Resources.Single(item => item.Path == "repeat.txt").Text
                    == "first\nsame\nend\nsecond\nchanged\nend\n", "Global context still selects the intended repeated source occurrence: " + format);

                if (output != null)
                    Write(Path.Combine(output, "fixture-" + format), parts);
            }

            if (output != null && examples != null)
            {
                foreach (var path in examples)
                {
                    var reference = File.ReadAllText(Path.Combine(Directory.GetCurrentDirectory(), "source/GameStudio.Content/Data/Agent/agent-reference.txt"));
                    var real = await SourceExport.PrepareAsync(File.ReadAllBytes(path), reference);
                    foreach (var format in new[] { "v4a", "aider", "aider-explicit" })
                    {
                        var parts = real.ProjectAttachments(format == "aider-explicit", SourceUploadSize.RecommendedBytes);
                        var decoded = Decode(parts);
                        Program.Check(real.Documents.All(document => decoded[document.Path] == document.Text), "Real-game multipart reconstruction: " + format);
                        var folder = Path.Combine(output, new DirectoryInfo(Path.GetDirectoryName(path)!).Name + "-" + format);
                        Write(folder, parts);
                        File.WriteAllText(Path.Combine(folder, "expected.json"), JsonSerializer.Serialize(real.Documents.ToDictionary(document => document.Path, document => document.Text)));
                        Console.WriteLine(format + ": " + parts.Count + " project parts; " + parts.Sum(part => part.CopyBytes().Length) + " bytes");
                    }
                }
            }

            void Add(string path, string text)
            {
                catalog["entries"]!.AsArray().Add(new JsonObject
                {
                    ["uid"] = "uid_" + Guid.NewGuid().ToString("N"), ["path"] = path,
                    ["mediaType"] = "text/plain", ["lines"] = new JsonArray(JsonValue.Create(text))
                });
            }
        }

        private static string Patch(string format, string search, string replacement)
        {
            if (format == "v4a")
                return "*** Begin Patch\n*** Update File: large.txt\n@@\n"
                    + string.Concat(search.TrimEnd('\n').Split('\n').Select(line => "-" + line + "\n"))
                    + string.Concat(replacement.TrimEnd('\n').Split('\n').Select(line => "+" + line + "\n")) + "*** End Patch\n";

            return (format == "aider-explicit"
                ? "GAMESTUDIO_PATCH_FORMAT:aider-explicit\n"
                : "")
                + "large.txt\n<<<<<<< SEARCH\n" + Encode(search) + "=======\n" + Encode(replacement) + ">>>>>>> REPLACE\n";

            string Encode(string text)
                => format == "aider-explicit"
                    ? ExplicitSourceFormatter.Lines(text.TrimEnd('\n').Split('\n')) + "\n"
                    : text;
        }

        private static Dictionary<string, string> Decode(IReadOnlyList<SourceAttachmentDto> parts)
            => Fragments(parts).GroupBy(item => item.Path).ToDictionary(group => group.Key, group => string.Concat(group.Select(item => item.Text)));

        private static IEnumerable<(string Path, string Text)> Fragments(IReadOnlyList<SourceAttachmentDto> parts)
        {
            var header = new Regex(@"^Source part \(JSON\): (.+)\n## File: ([^\r\n]+)\n\n(?:Source terminators \(JSON\): (.+?); final newline: (yes|no)\. Metadata is not a patch element\.\n\n)?(`{3,})(text|json)\n", RegexOptions.Multiline);
            foreach (var part in parts)
            {
                var cursor = 0;
                while (header.Match(part.Text, cursor) is { Success: true } match)
                {
                    var end = part.Text.IndexOf("\n" + match.Groups[5].Value + "\n", match.Index + match.Length, StringComparison.Ordinal);
                    Program.Check(end >= 0, "A complete section fence is retained");
                    var text = part.Text.Substring(match.Index + match.Length, end - match.Index - match.Length);
                    using var metadata = JsonDocument.Parse(match.Groups[1].Value);
                    if (match.Groups[6].Value == "json")
                    {
                        var lines = JsonSerializer.Deserialize<string[]>(text)!;
                        using var endings = JsonDocument.Parse(match.Groups[3].Value);

                        var terms = endings.RootElement.ValueKind == JsonValueKind.String
                            ? Enumerable.Repeat(endings.RootElement.GetString()!, lines.Length).ToArray()
                            : endings.RootElement.EnumerateArray().Select(value => value.GetString()!).ToArray();

                        if (terms.Length > 0 && match.Groups[4].Value == "no")
                            terms[terms.Length - 1] = "";
                        text = string.Concat(lines.Select((line, index) => line + terms[index]));
                    }

                    if (metadata.RootElement.GetProperty("readOnly").GetBoolean() == false)
                        yield return (match.Groups[2].Value, text);
                    cursor = end + match.Groups[5].Value.Length + 2;
                }
            }
        }

        private static void Write(string folder, IReadOnlyList<SourceAttachmentDto> parts)
        {
            Directory.CreateDirectory(folder);
            foreach (var part in parts)
                File.WriteAllBytes(Path.Combine(folder, part.Filename), part.CopyBytes());
        }
    }
}
