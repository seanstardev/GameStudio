using System;
using System.IO;
using GameStudio.Platform;

namespace GameStudio.App
{
    /// <summary>Selects a usable WebView profile path while distinguishing disposable profiles from persistent sign-ins.</summary>
    internal static class BrowserProfilePath
    {
        // WebView2 also creates EBWebView, Default, cache and database paths below the supplied root.
        private const int ProfileBudget = 180;

        internal static bool NeedsTemporary(string requested, bool disposable)
            => OperatingSystem.IsWindows() && disposable && requested.Length > ProfileBudget;

        internal static string Resolve(string requested, bool disposable)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(requested);
            if (OperatingSystem.IsWindows() == false || requested.Length <= ProfileBudget)
                return requested;

            if (disposable == false)
            {
                var existing = WindowsShellPath.ExistingDirectory(requested);
                if (existing.Length < 260)
                    return existing;

                throw new PathTooLongException(
                    "The browser profile path is too long for WebView2. Choose a shorter Game Studio folder. Your sign-in data has not been moved.");
            }

            var temporary = Path.Combine(Path.GetTempPath(), "GameStudio", "game", Guid.NewGuid().ToString("N"));
            if (temporary.Length > ProfileBudget)
                throw new PathTooLongException(
                    "The Game Studio and temporary folders are both too deep for WebView2. Choose a shorter Game Studio folder.");

            return temporary;
        }
    }
}
