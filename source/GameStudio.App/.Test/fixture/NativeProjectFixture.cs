using System;
using System.IO;

namespace GameStudio.App
{
    // Private disk fixtures use the same pinned engine composition as the application.
    internal static class NativeProjectFixture
    {
        internal static string Checkout
        {
            get
            {
                var directory = new DirectoryInfo(AppContext.BaseDirectory);
                while (File.Exists(Path.Combine(directory.FullName, "GameStudio.sln")) == false)
                    directory = directory.Parent
                        ?? throw new DirectoryNotFoundException(
                            "The source checkout is unavailable.");

                return directory.FullName;
            }
        }

        internal static void Directories(string root)
        {
            foreach (var relative in new[] { "Data/Agent/Prompt", "Data/Agent/Patch", "Data/Template", "Workspace/games" })
                Directory.CreateDirectory(Path.Combine(root, relative));
        }

        internal static string Create(string root, string name)
        {
            var workspace = Path.Combine(root, name);
            Directories(workspace);
            var game = Path.Combine(workspace, "Workspace", "games", "Game");
            Directory.CreateDirectory(game);
            File.Copy(Path.Combine(Checkout, "source", "GameStudio.Content", "Data", "Template", "game-template.html"), Path.Combine(game, "game.html"));
            File.Copy(Path.Combine(Checkout, "source", "GameStudio.Content", "Data", "Agent", "agent-reference.txt"), Path.Combine(workspace, "Data", "Agent", "agent-reference.txt"));

            return game;
        }

        internal static void Connect(ProjectFilesProxy files)
        {
            var folder = Path.GetDirectoryName(files.ActiveGamePath)!;
            var workspace = Directory.GetParent(folder)!.Parent!.Parent!.FullName;
            var engine = NativeProjectEngine.OpenAsync(workspace, files.ActiveProjectName).GetAwaiter().GetResult();

            try
            {
                files.AttachEngine(engine);
            }
            catch
            {
                engine.CloseAsync().GetAwaiter().GetResult();
                throw;
            }
        }

        internal static void Rejects<T>(Action action, string message) where T : Exception
        {
            try
            {
                action();
            }
            catch (T)
            {
                Console.WriteLine("PASS " + message);

                return;
            }

            throw new InvalidOperationException(message);
        }
    }
}
