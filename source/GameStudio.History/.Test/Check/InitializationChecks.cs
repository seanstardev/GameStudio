using System;
using System.IO;

namespace GameStudio.History.Test
{
    internal static class InitializationChecks
    {
        internal static void Run(string root)
        {
            foreach (var before in new[] { false, true })
            {
                var directory = Path.Combine(root, "initialization-" + before);
                var game = Fixtures.Text("<html>original baseline</html>");
                var storage = HistoryFileStorage.Create(directory, game, "test-game");
                var failing = new FaultStorage(storage) { StopAfter = 1, BeforeWrite = before };

                try
                {
                    new HistorySession(failing).Initialize("test-game");
                }
                catch (IOException) { }

                TestAssert.True(failing.Writes == 1, "Initialization fault must exercise its actual durable boundary.");
                var resumed = new HistorySession(new HistoryFileStorage(directory, "test-game"));

                if (File.Exists(Path.Combine(directory, "state/base.html")) == false)
                    resumed.Initialize("test-game");

                TestAssert.True(resumed.ReadPosition().CurrentSha256 == HistoryIdentity.Sha256(game), "Initialization did not recover its baseline.");
                TestAssert.Bytes(game, File.ReadAllBytes(Path.Combine(directory, "game.html")));
            }
        }
    }
}
