using System;
using System.Linq;
using System.Text.RegularExpressions;

namespace GameStudio.Engine
{
    public static class ProjectResourcePolicy
    {
        public static int MaximumBytes(string path)
        {
            ValidateFile(path);

            if (path == "snap.png" || path.StartsWith("studio/snap/", StringComparison.Ordinal) && path.EndsWith(".png", StringComparison.Ordinal))
                return ProjectPreviewStore.MaximumBytes;

            if (path.StartsWith("state/applied/", StringComparison.Ordinal) || path.StartsWith("state/redo/", StringComparison.Ordinal)
                || path == "state/stage.xml")
                return 224 * 1024 * 1024;
            if (path.StartsWith("state/pending/", StringComparison.Ordinal))
                return 32 * 1024 * 1024;
            if (path.StartsWith("user/", StringComparison.Ordinal))
                return 2 * 1024 * 1024;

            return 64 * 1024 * 1024;
        }

        internal static void ValidatePortablePath(string path)
        {
            if (path == null)
                throw new ArgumentNullException(nameof(path));

            if (path.Length == 0 || path != path.Trim() || Regex.IsMatch(path, "[\\\\:<>\"|?*\\x00-\\x1f\\x7f]")
                || path.Split('/').Any(part => part.Length == 0 || part == "." || part == ".." || Regex.IsMatch(part, "[. ]$")))
                throw new UnauthorizedAccessException(
                    "Path is outside permitted project resources.");

            var allowed = true;
            foreach (var part in path.Split('/'))
                allowed &= Regex.IsMatch(part, "^(con|prn|aux|nul|com[0-9¹²³]|lpt[0-9¹²³])(?:\\.|$)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant) == false;

            if (allowed == false)
                throw new UnauthorizedAccessException(
                    "Path is outside permitted project resources.");
        }

        public static void ValidateFile(string path)
        {
            ValidatePortablePath(path);

            var allowed = path == ".checkpoint-operation/transaction.xml" || path == "state/base.html" || path == "state/transition.xml"
                || Regex.IsMatch(path, "\\Astate/pending/[A-Za-z0-9_-]{1,128}\\.xml\\z", RegexOptions.CultureInvariant)
                || path == "state/stage.xml"
                || Regex.IsMatch(path, "\\Astate/(?:applied|redo)/[A-Za-z0-9_-]{1,128}\\.xml\\z", RegexOptions.CultureInvariant)
                || path == "game.html" || path == "snap.png" || path == "studio/studio-state.xml"
                || Regex.IsMatch(path, "\\Astudio/snap/(?:[1-9][0-9]{0,9}|[a-f0-9]{64})\\.png\\z", RegexOptions.CultureInvariant)
                || Regex.IsMatch(path, "^user/[a-z0-9][a-z0-9_-]{0,63}\\.json(?:\\.bak)?$");

            if (allowed == false)
                throw new UnauthorizedAccessException(
                    "Path is outside permitted project resources.");
        }

        public static void ValidateDirectory(string directory)
        {
            if (directory == null)
                throw new ArgumentNullException(nameof(directory));

            if (directory != "" && directory != "studio" && directory != "studio/snap" && directory != "state" && directory != "state/pending" && directory != "state/applied" && directory != "state/redo"
                && directory != "user")
                throw new UnauthorizedAccessException(
                    "Directory is outside permitted project resources.");
        }
    }
}
