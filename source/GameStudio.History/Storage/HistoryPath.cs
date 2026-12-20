using System;
using System.IO;
using System.Text.RegularExpressions;

namespace GameStudio.History
{
    /// <summary>Validates journal paths and derives change filenames.</summary>
    internal static class HistoryPath
    {
        internal static string Change(string id)
            => "state/applied/" + HistoryIdentity.Identifier(id, nameof(id)) + ".xml";

        internal static void Validate(string path)
        {
            if (path == null)
                throw new ArgumentNullException(nameof(path));
            if (path != "game.html" && path != "state/stage.xml" && path != "state/transition.xml" && path != "state/base.html"
                && Regex.IsMatch(path, "\\Astate/(?:applied|redo)/[a-zA-Z0-9_-]{1,128}\\.xml\\z") == false)
                throw new UnauthorizedAccessException(
                    "Path is outside the isolated history workspace.");

            foreach (var part in path.Split('/'))
            {
                if (Regex.IsMatch(part, "^(con|prn|aux|nul|com[0-9]|lpt[0-9])(?:\\.|$)", RegexOptions.IgnoreCase))
                    throw new UnauthorizedAccessException(
                        "Reserved device paths are forbidden.");
            }
        }

        internal static void Check(string root, string target)
        {
            var absoluteRoot = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
            var absoluteTarget = Path.GetFullPath(target);

            var comparison = Path.DirectorySeparatorChar == '\\'
                ? StringComparison.OrdinalIgnoreCase
                : StringComparison.Ordinal;

            if (absoluteTarget.StartsWith(absoluteRoot, comparison) == false)
                throw new UnauthorizedAccessException(
                    "History path escaped its root.");

            for (var current = absoluteTarget; string.IsNullOrEmpty(current) == false; current = Path.GetDirectoryName(current))
            {
                try
                {
                    if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
                        throw new UnauthorizedAccessException(
                            "History cannot traverse links or junctions.");
                }
                catch (FileNotFoundException) { }
                catch (DirectoryNotFoundException) { }
            }
        }
    }
}
