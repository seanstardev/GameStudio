using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace GameStudio.Engine
{
    /// <summary>Names individual source attachments for the outgoing request.</summary>
    public static class SourceAttachmentFormatter
    {
        public static string Filename(string path)
        {
            if (path == null)
                throw new ArgumentNullException(nameof(path));
            if (path.Contains('\\') || path.Contains(':') || path.Any(char.IsControl)
                || path.Split('/').Any(part => string.IsNullOrWhiteSpace(part) || part == "." || part == ".."))
                throw new InvalidDataException(
                    "The prepared source document path is invalid.");

            var name = Regex.Replace(path.Replace("/", "__"), "[^\\p{L}\\p{N}._-]", "_");

            if (name.StartsWith(".", StringComparison.Ordinal)
                || Regex.IsMatch(name, "\\A(CON|PRN|AUX|NUL|COM[0-9¹²³]|LPT[0-9¹²³])(?:\\.|\\z)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
                name = "source-" + name;
            if (name.Length > 140)
                name = name.Substring(0, 110) + "-" + ContentIdentity.Hash(Encoding.UTF8.GetBytes(path)).Substring(0, 12).ToUpperInvariant();
            if (name.EndsWith(".txt", StringComparison.OrdinalIgnoreCase) == false)
                name += ".txt";

            return name;
        }
    }
}
