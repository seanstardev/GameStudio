using System;
using System.IO;

namespace GameStudio.Core.Response
{
    /// <summary>Resolves a patch format identifier to its display name, syntax and instruction text.</summary>
    public static class PatchFormat
    {
        // Portable-library fallback when a caller omits its choice. Studio resolves each agent's preference explicitly.
        public const string Default = "v4a";

        public static string Name(string format)
        {
            if (format == null)
                throw new ArgumentNullException(nameof(format));

            return format switch
            {
                "v4a" => "OpenAI V4A (apply_patch)",
                "aider" => "Aider SEARCH/REPLACE",
                "aider-explicit" => "Aider Explicit",
                _ => throw new ArgumentException(
                    "Unknown patch format.", nameof(format))
            };
        }

        public static string Syntax(string format)
            => Syntax(format, ReadEmbedded);

        public static string Syntax(string format, Func<string, string> readText)
        {
            if (readText == null)
                throw new ArgumentNullException(nameof(readText));

            Name(format);
            var encoding = readText("Agent/Patch/" + format + ".txt");

            return format == "aider" || format == "aider-explicit"
                ? readText("Agent/Patch/aider-common.txt").Replace("{{AIDER_ENCODING}}", encoding)
                : encoding;
        }

        public static string Compose(string template, string format = Default, string? syntax = null)
        {
            if (template == null)
                throw new ArgumentNullException(nameof(template));

            var selectedSyntax = syntax
                ?? Syntax(format);

            return template.Replace("{{PATCH_FORMAT}}", Name(format)).Replace("{{PATCH_SYNTAX}}", selectedSyntax);
        }

        public static string ReadEmbedded(string path)
        {
            if (path == null)
                throw new ArgumentNullException(nameof(path));

            var name = Path.GetFileName(path);

            using var stream = typeof(PatchFormat).Assembly.GetManifestResourceStream("GameStudio.Core.Instructions." + name)
                ?? throw new InvalidOperationException(
                    "The selected patch instructions are unavailable.");

            using var reader = new StreamReader(stream);

            return reader.ReadToEnd();
        }
    }
}
