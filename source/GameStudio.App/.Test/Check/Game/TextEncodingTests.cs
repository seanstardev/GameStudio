using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace GameStudio.App
{
    internal static class TextEncodingTests
    {
        private static readonly Regex Corruption = new(
            "\u00e2[\u0080-\u009f\u20ac\u2020\u2021]|[\u00c2\u00c3][\u0080-\u00bf]|\u00ef\u00bf\u00bd|\u00f0\u0178|\ufffd",
            RegexOptions.CultureInvariant);

        private static readonly HashSet<string> ExcludedDirectories = new(StringComparer.OrdinalIgnoreCase)
        {
            "bin", "obj", "vendor", "ThirdParty", "OracleWork", "LegacyShell", "node_modules"
        };

        private static readonly HashSet<string> Extensions = new(StringComparer.OrdinalIgnoreCase)
        {
            ".cs", ".js", ".mjs", ".html", ".css", ".txt", ".md", ".json", ".xml",
            ".props", ".targets", ".csproj", ".sln", ".config", ".bat", ".ps1", ".py"
        };

        public static void Run(string repository)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(repository);
            var source = Path.Combine(repository, "source");
            if (Directory.Exists(source) == false)
                throw new DirectoryNotFoundException(
                    "Run the text-encoding check from the repository root.");

            foreach (var broken in new[]
            {
                "\u00e2\u20ac\u00a6", "\u00e2\u0080\u00a6", "\u00e2\u20ac\u201c",
                "\u00c3\u00a9", "\u00c2\u00a0", "\u00ef\u00bf\u00bd", "\ufffd"
            })
            {
                if (Corruption.IsMatch(broken) == false)
                    throw new InvalidOperationException(
                        "The encoding guard missed a known corrupt sequence.");
            }

            if (Corruption.IsMatch("Caf\u00e9 \u2014 \u2026 \u0395\u03bb\u03bb\u03b7\u03bd\u03b9\u03ba\u03ac \u65e5\u672c\u8a9e"))
                throw new InvalidOperationException(
                    "The encoding guard rejected legitimate Unicode.");

            var decoder = new UTF8Encoding(false, true);
            var count = 0;

            var files = Enumerate(source, Path.Combine(source, "GameStudio.Content", "Workspace")).Concat(new[]
            {
                Path.Combine(repository, "StudioExplorer.html"), Path.Combine(repository, "README.md")
            }.Where(File.Exists));

            foreach (var file in files)
            {
                var text = decoder.GetString(File.ReadAllBytes(file));
                var match = Corruption.Match(text);
                if (match.Success)
                    throw new InvalidDataException(
                        "Corrupt text sequence in " + Path.GetRelativePath(repository, file)
                        + ":" + (1 + text[..match.Index].Count(character => character == '\n')));

                count++;
            }

            Console.WriteLine("PASS Strict UTF-8 and common corruption checks across " + count
                + " first-party source/content files; legitimate Unicode retained. Generated outputs, private Workspace and third-party/history fixtures excluded.");
        }

        private static IEnumerable<string> Enumerate(string directory, string privateWorkspace)
        {
            foreach (var file in Directory.EnumerateFiles(directory))
            {
                if (Extensions.Contains(Path.GetExtension(file)))
                    yield return file;
            }

            foreach (var child in Directory.EnumerateDirectories(directory))
            {
                if (string.Equals(child, privateWorkspace, StringComparison.OrdinalIgnoreCase)
                    || ExcludedDirectories.Contains(Path.GetFileName(child))
                    || (File.GetAttributes(child) & FileAttributes.ReparsePoint) != 0)
                    continue;

                foreach (var file in Enumerate(child, privateWorkspace))
                    yield return file;
            }
        }
    }
}
