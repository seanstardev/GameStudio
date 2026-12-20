using System;
using System.IO;
using System.Text;

namespace GameStudio.Content
{
    /// <summary>Resolves and saves the portable content location used before workspace settings are available.</summary>
    public static class PortableSession
    {
        public static bool IsFullyQualified(string? path)
        {
            if (string.IsNullOrWhiteSpace(path) || path!.IndexOfAny(new[] { '\r', '\n', '\0' }) >= 0)
                return false;

            try
            {
                if (Path.IsPathRooted(path) == false)
                    return false;

                var prefix = Path.GetPathRoot(path);

                return Path.DirectorySeparatorChar != '\\'
                    || (prefix != null && prefix.Length >= 3 && prefix != "\\\\");
            }
            catch (ArgumentException)
            {
                return false;
            }
        }

        public static string Resolve(string executableDirectory)
        {
            if (executableDirectory == null)
                throw new ArgumentNullException(nameof(executableDirectory));
            if (string.IsNullOrWhiteSpace(executableDirectory))
                throw new ArgumentException(
                    "The executable directory is required.", nameof(executableDirectory));

            var fallback = Path.GetFullPath(executableDirectory);

            try
            {
                var file = Path.Combine(fallback, "session");
                if (File.Exists(file) == false || new FileInfo(file).Length > 32768)
                    return fallback;

                var path = File.ReadAllText(file, new UTF8Encoding(false, true)).Trim();

                return IsFullyQualified(path) && Directory.Exists(path)
                    ? Path.GetFullPath(path)
                    : fallback;
            }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException
                || error is ArgumentException || error is NotSupportedException)
            {
                return fallback;
            }
        }

        public static void Save(string executableDirectory, string selectedDirectory)
        {
            if (executableDirectory == null)
                throw new ArgumentNullException(nameof(executableDirectory));
            if (selectedDirectory == null)
                throw new ArgumentNullException(nameof(selectedDirectory));
            if (IsFullyQualified(selectedDirectory) == false || Directory.Exists(selectedDirectory) == false)
                throw new ArgumentException(
                    "Choose an existing, fully qualified Game Studio folder.", nameof(selectedDirectory));
            if (string.IsNullOrWhiteSpace(executableDirectory))
                throw new ArgumentException(
                    "The executable directory is required.", nameof(executableDirectory));

            var file = Path.Combine(Path.GetFullPath(executableDirectory), "session");
            var temporary = file + "." + Guid.NewGuid().ToString("N") + ".tmp";

            try
            {
                File.WriteAllText(temporary, Path.GetFullPath(selectedDirectory) + Environment.NewLine, new UTF8Encoding(false));
                if (File.Exists(file))
                    File.Replace(temporary, file, null);
                else
                    File.Move(temporary, file);
            }
            finally
            {
                if (File.Exists(temporary))
                    File.Delete(temporary);
            }
        }
    }
}
