using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using GameStudio.Engine;

namespace GameStudio.EngineTests
{
    internal static class PublicationChecks
    {
        internal static async Task RunAsync()
        {
            var storage = new MemoryProjectStorage();
            var html = ContainerCodec.Write(ContainerChecks.Fixture());

            storage.Seed("game.html", html);
            using var session = await ProjectSession.OpenAsync(storage);
            var source = await session.CaptureSourceAsync();
            var folder = Path.Combine(AppContext.BaseDirectory, "private-publication-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);

            try
            {
                var publisher = new StandaloneGamePublisher(folder);
                var target = Path.Combine(folder, "Game.html");

                await File.WriteAllTextAsync(target, new string('x', html.Length + 12000));
                var before = await publisher.ReadCurrentHashAsync("Game.html");

                await publisher.WriteAsync("Game.html", source, before);

                Program.Check((await File.ReadAllBytesAsync(target)).SequenceEqual(source.CopyHtml()), "Standalone publication preserves exact bytes and truncates a longer destination");
                Program.Check(Directory.GetFiles(folder, ".gamestudio-*.tmp").Length == 0, "Publication removes only its owned temporary output");

                try
                {
                    await publisher.WriteAsync("Game.html", source, "wrong");
                    throw new InvalidOperationException(
                        "Expected publication expected-hash rejection.");
                }
                catch (IOException)
                {
                    Program.Check(await File.ReadAllTextAsync(target) == html, "Stale publication cannot overwrite newer output");
                }

                Program.Expect<ArgumentException>(() => publisher.WriteAsync("../outside.html", source, null));
                Program.Expect<ArgumentException>(() => publisher.WriteAsync("settings.xml", source, null));
                Program.Expect<ArgumentException>(() => publisher.WriteAsync("CON.html", source, null));
                Program.Check(await publisher.ReadCurrentHashAsync("missing.htm") == null, "Absent HTML destination has explicit null identity");
                await publisher.WriteAsync("new.htm", source, null);

                Program.Check(await File.ReadAllTextAsync(Path.Combine(folder, "new.htm")) == html, "Publication creates a new authorised HTML destination");
                Program.Check(storage.Text("game.html") == html && (await session.ReadHistoryAsync()).Count == 0, "Publication never rewrites working source or creates a diff journal");
            }
            finally
            {
                if (Path.GetDirectoryName(Path.GetFullPath(folder)) != Path.GetFullPath(AppContext.BaseDirectory).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar))
                    throw new InvalidOperationException(
                        "Private publication cleanup escaped its test output.");

                Directory.Delete(folder, true);
            }
        }
    }
}
