using System;
using System.Collections.Generic;
using System.Linq;

namespace GameStudio.App
{
    /// <summary>Appends a saved phrase to the current prompt.</summary>
    internal static class PhraseBookText
    {
        public static string Append(string prompt, IReadOnlyList<PhraseEntryDto> phrases)
        {
            ArgumentNullException.ThrowIfNull(prompt);
            ArgumentNullException.ThrowIfNull(phrases);
            var selected = phrases.Where(phrase => phrase.IsChecked).Select(phrase => Finish(phrase.Text)).ToArray();
            if (selected.Length == 0)
                return prompt;

            var newline = prompt.Contains("\r\n", StringComparison.Ordinal)
                ? "\r\n"
                : "\n";

            var prefix = string.IsNullOrWhiteSpace(prompt)
                ? ""
                : prompt.TrimEnd('\r', '\n') + newline + newline;

            return prefix + string.Join(newline, selected);
        }

        private static string Finish(string text)
        {
            var phrase = text.Trim();
            var ending = phrase.TrimEnd('"', '\'', '”', '’', ')', ']', '}');

            return ending.Length != 0 && ".!?…;:。！？".Contains(ending[^1])
                ? phrase
                : phrase + ".";
        }
    }
}
