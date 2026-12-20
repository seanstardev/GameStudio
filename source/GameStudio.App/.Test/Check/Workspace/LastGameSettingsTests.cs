using System;
using System.IO;

namespace GameStudio.App
{
    internal static class LastGameSettingsTests
    {
        public static void Run()
        {
            var temporary = Path.Combine(Path.GetTempPath(), "last-game-settings-" + Guid.NewGuid());
            var workspace = Path.Combine(temporary, "workspace");
            NativeProjectFixture.Directories(workspace);
            var other = Path.Combine(temporary, "other");
            NativeProjectFixture.Directories(workspace);
            NativeProjectFixture.Directories(other);
            File.WriteAllText(Path.Combine(workspace, "Data", "index.html"), "shell");
            File.WriteAllText(Path.Combine(other, "Data", "index.html"), "shell");
            foreach (var name in new[]
            {
                "Alpha",
                "Willowmere"
            })
            {
                var game = Path.Combine(workspace, "Workspace", "games", name);
                Directory.CreateDirectory(game);
                File.WriteAllText(Path.Combine(game, "game.html"), "game");
            }

            try
            {
                var state = Path.Combine(workspace, "Workspace");
                var settings = new AppSettings(state);
                settings.SaveLastGame(workspace, "Willowmere");
                var restarted = new AppSettings(state);
                Check(restarted.LoadLastGame(workspace) == "Willowmere", "Settings remember the last loaded game across restarts");
                using var files = new ProjectFilesProxy(workspace, true, restarted.LoadLastGame(workspace));
                Check(files.ActiveProjectName == "Willowmere", "Workspace startup selects the saved game instead of the first alphabetical game");
                Check(settings.LoadLastGame(workspace) == "Willowmere", "Choosing the same root preserves its last game");
                settings.SaveOpenGames(workspace, new[] { "Willowmere", "Alpha" }, "Alpha");
                var tabs = restarted.LoadOpenGames(workspace);
                Check(tabs?.Count == 2 && tabs[0] == "Willowmere" && tabs[1] == "Alpha"
                    && restarted.LoadLastGame(workspace) == "Alpha", "Open project order and active tab survive a settings reload");
                settings.SaveOpenGames(workspace, Array.Empty<string>(), null);
                Check(restarted.LoadOpenGames(workspace)?.Count == 0 && restarted.LoadLastGame(workspace) == null,
                    "An explicitly empty session does not resurrect a closed game");
                using var missing = new ProjectFilesProxy(workspace, true, "Missing");
                Check(missing.ActiveProjectName == "Alpha", "Missing saved games fall back to an available game");
                var otherSettings = new AppSettings(Path.Combine(other, "Workspace"));
                otherSettings.SaveLastGame(other, "Other game");
                otherSettings.SaveLastGame(workspace, "Willowmere");
                otherSettings.SaveOpenGames(workspace, new[] { "Willowmere" }, "Willowmere");
                Check(otherSettings.LoadLastGame(other) == "Other game", "Late writes from a previous root cannot overwrite the new root's settings");
                Check(otherSettings.LoadOpenGames(other) == null, "A different root has its own session list");
                Check(settings.LoadOpenGames(workspace)?.Count == 0, "Selecting another root leaves the original Workspace intact");

                try
                {
                    settings.SaveLastGame(workspace, "../escape");

                    throw new InvalidOperationException(
                        "Unsafe last game was accepted.");
                }
                catch (ArgumentException)
                {
                    Console.WriteLine("PASS Remembered game names reject path traversal");
                }
            }
            finally
            {
                Directory.Delete(temporary, true);
            }
        }

        private static void Check(bool condition, string message)
        {
            if (condition == false)
                throw new InvalidOperationException(message);

            Console.WriteLine("PASS " + message);
        }
    }
}
