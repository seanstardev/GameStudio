using System;
using System.Text.RegularExpressions;

namespace GameStudio.Core.Response
{
    // Aider editblock_coder.py at 5dc9490; canonical output still uses seven characters.
    /// <summary>Recognises the delimiters of a SEARCH/REPLACE block independently of file matching.</summary>
    public static class AiderSyntax
    {
        public static bool IsSearch(string line)
        {
            if (line == null)
                throw new ArgumentNullException(nameof(line));

            return Regex.IsMatch(Trim(line), @"^<{5,9} SEARCH>?\s*$");
        }

        public static bool IsDivider(string line)
        {
            if (line == null)
                throw new ArgumentNullException(nameof(line));

            return Regex.IsMatch(Trim(line), @"^={5,9}\s*$");
        }

        public static bool IsReplace(string line)
        {
            if (line == null)
                throw new ArgumentNullException(nameof(line));

            return Regex.IsMatch(Trim(line), @"^>{5,9} REPLACE\s*$");
        }
        private static string Trim(string text)
        {
            var first = 0;
            var last = text.Length;
            while (first < last && White(text[first]))
                first++;
            while (last > first && White(text[last - 1]))
                last--;

            return text.Substring(first, last - first);
        }

        private static bool White(char value)
            => char.IsWhiteSpace(value) || value >= '\x1c' && value <= '\x1f';
    }
}
