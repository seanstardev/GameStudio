using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using GameStudio.Core.Response;
using GameStudio.Engine;

namespace GameStudio.EngineTests
{
    internal static class ExplicitSourceChecks
    {
        internal static async Task RunAsync()
        {
            foreach (var text in new[] { "", "\n", "\n\n", "a", "a\n", "a\r\n", "a\r\nb\nlast", "\r", "a\rb", "a\u2028b\u2029\x85\v\f\x1c\x1d\x1eend", "  x  \n\t\n\n雪 😀 \" \\n\n```\n## File: fake.js\n=======\n" })
            {
                var section = ExplicitSourceFormatter.Section("test.js", text);
                var match = Regex.Match(section, @"Source terminators \(JSON\): (.+?); final newline: (yes|no)\. Metadata is not a patch element\.\n\n(`{3,})json\n([\s\S]*)\n\3\n\z");

                Program.Check(match.Success, "Encoded source has explicit framing and terminator metadata");
                using var endings = JsonDocument.Parse(match.Groups[1].Value);
                using var lines = JsonDocument.Parse(match.Groups[4].Value);
                var rows = lines.RootElement.EnumerateArray().Select(item => item.GetString()!).ToArray();

                var terminators = endings.RootElement.ValueKind == JsonValueKind.String
                    ? Enumerable.Repeat(endings.RootElement.GetString()!, rows.Length).ToArray()
                    : endings.RootElement.EnumerateArray().Select(item => item.GetString()!).ToArray();

                if (rows.Length > 0 && match.Groups[2].Value == "no")
                    terminators[rows.Length - 1] = "";

                Program.Check(string.Concat(rows.Select((line, index) => line + terminators[index])) == text,
                    "Encoded input reconstructs original source including empty, mixed endings, EOF, Unicode and marker-like text");
                Program.Check(rows.Length == AiderText.Lines(text).Count, "Encoded elements follow Aider logical lines while inventory retains LF-based original counts");
                Program.Check(rows.All(line => line.IndexOfAny(new[] { '\r', '\n', '\v', '\f', '\x1c', '\x1d', '\x1e', '\x85', '\u2028', '\u2029' }) < 0),
                    "Source elements can be copied into patches without forbidden decoded terminators");
            }

            Program.Check(ExplicitSourceFormatter.Quote("  a b \t ") == "\"\\u0020\\u0020a b\\u0020\\t\\u0020\"", "Visible edge spaces and tabs preserve internal whitespace");
            Program.Check(ExplicitSourceFormatter.Quote(" ") == "\"\\u0020\"", "All-space source line encodes once");
            Program.Check(ExplicitSourceFormatter.Quote(" \t  x \t ") == "\"\\u0020\\t\\u0020\\u0020x\\u0020\\t\\u0020\"",
                "Every space in mixed tab indentation and trailing whitespace is visible");
            Program.Expect<ArgumentNullException>(() => ExplicitSourceFormatter.Quote(null!));
            Program.Expect<ArgumentNullException>(() => ExplicitSourceFormatter.Lines(null!));
            Program.Expect<ArgumentNullException>(() => ExplicitSourceFormatter.Section(null!, ""));
            Program.Expect<ArgumentNullException>(() => ExplicitSourceFormatter.Section("x", null!));

            var source = "export function count() {\n  const enabled = true;\n\n  if (enabled) {\n    return 1;\n  }\n  return 0;\n}\n";
            var search = ExplicitSourceFormatter.Lines(source.TrimEnd('\n').Split('\n'));
            var replacement = search.Replace("return 1;", "return 2;", StringComparison.Ordinal);

            var patch = PatchParser.Parse(AiderExplicitSyntax.Header + "\nx.js\n<<<<<<< SEARCH\n" + search
                + "\n=======\n" + replacement + "\n>>>>>>> REPLACE\n");

            Program.Check(TextPatcher.ApplyAider(source, patch.Operations[0].Hunks[0], "x.js", 1)
                == source.Replace("return 1;", "return 2;", StringComparison.Ordinal), "Exported elements copy directly into an applicable bounded edit");

            var bad = PatchParser.Parse(AiderExplicitSyntax.Header + "\nx.js\n<<<<<<< SEARCH\n"
                + ExplicitSourceFormatter.Lines(source.TrimEnd('\n').Split('\n').Where(line => line.Length > 0).Select(line => line.Trim()))
                + "\n=======\n[]\n>>>>>>> REPLACE\n");

            var failure = Program.Rejected(() => TextPatcher.ApplyAider(source, bad.Operations[0].Hunks[0], "x.js", 1));

            Program.Check(failure.Message.Contains("Current source excerpt, lines 1–8", StringComparison.Ordinal)
                && failure.Message.Contains("\\u0020\\u0020\\u0020\\u0020return 1;", StringComparison.Ordinal)
                && failure.Message.Contains("\"\"", StringComparison.Ordinal), "Proved fault excerpt exposes original nested whitespace and blank line");

            var ambiguous = Program.Rejected(() => TextPatcher.ApplyAider(source + source, bad.Operations[0].Hunks[0], "x.js", 1));

            Program.Check(ambiguous.Message.Contains("Current source excerpt", StringComparison.Ordinal) == false,
                "Ambiguous source never yields a speculative excerpt");

            var longLine = new string('x', 2000);

            var oversized = PatchParser.Parse(AiderExplicitSyntax.Header + "\nx.js\n<<<<<<< SEARCH\n"
                + ExplicitSourceFormatter.Lines(new[] { longLine, "tail" }) + "\n=======\n[]\n>>>>>>> REPLACE\n");

            var bounded = Program.Rejected(() => TextPatcher.ApplyAider("  " + longLine + " \ntail\n",
                oversized.Operations[0].Hunks[0], "x.js", 1));

            Program.Check(bounded.Diagnostic.SourceLine == 1 && bounded.Message.Contains("Current source excerpt", StringComparison.Ordinal) == false,
                "Oversized complete source lines retain coordinates without an unbounded or truncated excerpt");

            var extended = source + "last\n";

            var flattened = PatchParser.Parse(AiderExplicitSyntax.Header + "\nx.js\n<<<<<<< SEARCH\n"
                + ExplicitSourceFormatter.Lines(extended.TrimEnd('\n').Split('\n').Where(line => line.Length > 0).Select(line => line.Trim()))
                + "\n=======\n[]\n>>>>>>> REPLACE\n");

            var limited = Program.Rejected(() => TextPatcher.ApplyAider(extended, flattened.Operations[0].Hunks[0], "x.js", 1));

            Program.Check(limited.Message.Contains("Current source excerpt, lines 1–8", StringComparison.Ordinal)
                && limited.Message.Contains("Further source lines omitted", StringComparison.Ordinal),
                "Fault excerpt caps complete lines and labels remaining source as omitted");

            var storage = new MemoryProjectStorage();
            var html = ContainerCodec.Write(ContainerChecks.Fixture());
            storage.Seed("game.html", html);
            var store = new SourceExportStore(storage);
            var export = await store.EnsureAsync("REFERENCE");
            var writes = storage.Writes.Count;
            var literal = export.Attachment().Text;
            var encoded = export.Attachment(explicitLines: true).Text;

            Program.Check(encoded.StartsWith("# Game Studio project source\n\nEditable documents use JSON arrays", StringComparison.Ordinal)
                && encoded.Contains(export.Inventory, StringComparison.Ordinal), "Encoded corpus retains exact authoritative inventory");
            Program.Check(encoded.EndsWith("\n\nREFERENCE", StringComparison.Ordinal), "Read-only reference remains literal");
            Program.Check(export.Attachment().Text == literal && storage.Text("source/project.txt") == null
                && storage.Writes.Count == writes && storage.Text("game.html") == html,
                "Formatting an Explicit attachment creates no source files and preserves the game");

            var selected = export.Documents.Single(document => document.Path == "x.js");

            Program.Check(export.Attachment(selected.Uid, true).Text == ExplicitSourceFormatter.Section(selected.Path, selected.Text),
                "Individual source uses exactly the same encoded section");
            Program.Check(export.Attachment(SourceExport.ReferenceUid, true).Text == export.ReferenceSection,
                "Selecting Explicit never encodes or grants write authority to reference material");
            Program.Expect<ArgumentException>(() => export.Attachment("missing", true));
        }

        internal static async Task BenchmarkAsync(string output, string[] paths)
        {
            Directory.CreateDirectory(output);
            var reference = File.ReadAllText("source/GameStudio.Content/Data/Agent/agent-reference.txt");

            foreach (var path in paths)
            {
                var html = await File.ReadAllBytesAsync(path);
                var export = await SourceExport.PrepareAsync(html, reference);
                var name = Path.GetFileName(Path.GetDirectoryName(path))!;
                var folder = Path.Combine(output, name);
                Directory.CreateDirectory(folder);
                await File.WriteAllTextAsync(Path.Combine(folder, "literal.txt"), export.Corpus);

                await File.WriteAllTextAsync(Path.Combine(folder, "explicit.txt"), export.Attachment(explicitLines: true).Text);

                await File.WriteAllTextAsync(Path.Combine(folder, "expected.json"), JsonSerializer.Serialize(export.Documents.Select(document => new { document.Path, document.Text })));

                Console.WriteLine(name + ": literal " + Encoding.UTF8.GetByteCount(export.Corpus)
                    + "; Explicit " + Encoding.UTF8.GetByteCount(export.Attachment(explicitLines: true).Text) + " UTF-8 bytes");

                var document = export.Documents.Single(item => item.Path == "agents_docs/README.md");
                var search = document.Text.Split('\n').Take(3).ToArray();
                var replacement = search.ToArray();
                replacement[0] += " [isolated source test]";

                var body = AiderExplicitSyntax.Header + "\n" + document.Path + "\n<<<<<<< SEARCH\n"
                    + ExplicitSourceFormatter.Lines(search) + "\n=======\n" + ExplicitSourceFormatter.Lines(replacement) + "\n>>>>>>> REPLACE\n";

                var storage = new MemoryProjectStorage();
                storage.Seed("game.html", Encoding.UTF8.GetString(html));
                using var session = await ProjectSession.OpenAsync(storage);

                await session.ApplyAsync("diff-encoded-copy", body);

                var changed = storage.Text("game.html");

                Program.Check(changed != Encoding.UTF8.GetString(html), "Encoded source patch commits on isolated " + name);

                await session.ChangeHistoryAsync(HistoryDirectionEnum.Undo, new[] { "diff-encoded-copy.xml" });
                Program.Check(Encoding.UTF8.GetBytes(storage.Text("game.html")!).SequenceEqual(html), "Exact original copy restored by Undo: " + name);

                await session.CloseAsync();
                using var reopened = await ProjectSession.OpenAsync(storage);

                await reopened.ChangeHistoryAsync(HistoryDirectionEnum.Redo, new[] { "diff-encoded-copy.xml" });
                Program.Check(storage.Text("game.html") == changed, "Exact Redo after reopening: " + name);

                await reopened.CloseAsync();
                Program.Check((await File.ReadAllBytesAsync(path)).SequenceEqual(html), "Source copy never overwritten by in-memory history verification: " + name);
            }
        }
    }
}
