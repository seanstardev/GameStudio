using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Xml.Linq;

namespace GameStudio.App
{
    internal static class PublishingTests
    {
        public static async Task RunAsync(string root)
        {
            root = Path.Combine(root, "publishing");
            Directory.CreateDirectory(root);
            var workspace = Path.Combine(root, "publish-workspace");
            NativeProjectFixture.Directories(workspace);
            var exports = Path.Combine(root, "exports");
            Directory.CreateDirectory(workspace);
            NativeProjectFixture.Directories(workspace);
            Directory.CreateDirectory(exports);
            Directory.CreateDirectory(Path.Combine(workspace, "Workspace", "games", "Game"));
            File.WriteAllText(Path.Combine(workspace, "Data", "index.html"), "trusted shell");
            var source = File.ReadAllBytes(Path.Combine(NativeProjectFixture.Checkout, "source", "GameStudio.Content", "Data", "Template", "game-template.html"));
            var published = GameStudio.Engine.ContainerCodec.Publish(source);
            var snapshot = new ProjectSourceDto(source);
            var target = Path.Combine(exports, "Game.html");
            File.WriteAllText(target, new string('x', published.Length + 1));

            GamePublisher.Write(workspace, snapshot, target);

            Check(File.ReadAllBytes(target).SequenceEqual(published), "Publish writes the shared publisher bytes and truncates an older longer export");
            Check(Directory.GetFiles(exports, ".gamestudio-publish-*.tmp").Length == 0, "Publish leaves no temporary export behind");

            foreach (var protectedPath in new[] { Path.Combine(workspace, "Data", "index.html"), Path.Combine(workspace, "Workspace", "games", "Game", "game.html") })
            {
                File.WriteAllText(protectedPath, "protected");

                try
                {
                    GamePublisher.Write(workspace, snapshot, protectedPath);
                    throw new Exception("Publishing overwrote project infrastructure.");
                }
                catch (InvalidOperationException)
                {
                    Check(File.ReadAllText(protectedPath) == "protected", "Publish cannot overwrite the shell or working game");
                }
            }

            try
            {
                GamePublisher.Write(workspace, snapshot, Path.Combine(exports, "settings.xml"));
                throw new Exception("Non-HTML export accepted.");
            }
            catch (ArgumentException)
            {
                Check(File.Exists(Path.Combine(exports, "settings.xml")) == false, "Publish rejects a non-HTML destination before writing");
            }

            var state = Path.Combine(workspace, "Workspace");
            var settings = new AppSettings(state);
            Check(settings.LoadPublishFolder(workspace, "Game") == null, "A game's first publish has no remembered folder");
            settings.SavePublishFolder(workspace, "Game", exports);
            settings.SavePublishFolder(workspace, "Other", Path.Combine(root, "other-exports"));
            var secondWorkspace = Path.Combine(root, "second-workspace");
            settings.SavePublishFolder(secondWorkspace, "Game", Path.Combine(root, "second-exports"));
            var reopened = new AppSettings(state);

            Check(reopened.LoadPublishFolder(workspace, "Game") == exports, "Publish folder survives an app session restart");
            Check(reopened.LoadPublishFolder(workspace, "Other") != exports && reopened.LoadPublishFolder(secondWorkspace, "Game") != exports,
                "Publish folders are isolated by game and workspace");

            reopened.RenamePublishGame(workspace, "Game", "Renamed Game");

            Check(new AppSettings(state).LoadPublishFolder(workspace, "Renamed Game") == exports
                && reopened.LoadPublishFolder(workspace, "Game") == null, "A renamed game retains its publishing location");

            await Task.WhenAll(
                Task.Run(() => reopened.SavePublishFolder(workspace, "Renamed Game", exports)),
                Task.Run(() => reopened.SaveAgentAvailability("meta-ai", DateTimeOffset.UtcNow.AddHours(1))),
                Task.Run(() => reopened.SaveOpenGames(workspace, new[] { "Renamed Game" }, "Renamed Game")));

            var document = XDocument.Load(Path.Combine(state, "settings.xml"));
            Check(document.Root?.Element("Publishing") != null && document.Root.Element("AgentAvailability") != null
                && document.Root.Element("OpenGames") != null, "Concurrent publishing/session/agent settings writes preserve every section");
        }

        private static void Check(bool condition, string message)
        {
            if (condition == false)
                throw new InvalidOperationException(message);

            Console.WriteLine("PASS " + message);
        }
    }
}
