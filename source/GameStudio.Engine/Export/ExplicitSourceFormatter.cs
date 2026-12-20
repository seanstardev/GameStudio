using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace GameStudio.Engine
{
    /// <summary>Quotes source lines and assembles sections for the explicit patch format.</summary>
    public static class ExplicitSourceFormatter
    {
        private static readonly JsonSerializerOptions Options = new JsonSerializerOptions
        {
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
        };

        public static string Quote(string line)
        {
            if (line == null)
                throw new ArgumentNullException(nameof(line));

            var first = 0;
            var last = line.Length;

            while (first < last && (line[first] == ' ' || line[first] == '\t'))
                first++;
            while (last > first && (line[last - 1] == ' ' || line[last - 1] == '\t'))
                last--;

            var middle = JsonSerializer.Serialize(line.Substring(first, last - first), Options);

            return "\"" + line.Substring(0, first).Replace(" ", "\\u0020").Replace("\t", "\\t") + middle.Substring(1, middle.Length - 2)
                + line.Substring(last).Replace(" ", "\\u0020").Replace("\t", "\\t") + "\"";
        }

        public static string Lines(IEnumerable<string> lines)
        {
            if (lines == null)
                throw new ArgumentNullException(nameof(lines));

            return "[\n" + string.Join(",\n", lines.Select(Quote)) + "\n]";
        }

        public static string Section(string path, string text)
            => SourceExport.Section(path, text, true);
    }
}
