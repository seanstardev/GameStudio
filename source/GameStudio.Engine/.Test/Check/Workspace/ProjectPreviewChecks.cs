using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using GameStudio.Engine;

namespace GameStudio.EngineTests
{
    internal static class ProjectPreviewChecks
    {
        internal static async Task RunAsync()
        {
            var storage = new MemoryProjectStorage();
            var previews = new ProjectPreviewStore(storage);
            var png = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+a++sAAAAASUVORK5CYII=");
            storage.Seed("game.html", "authoritative game");
            storage.Seed("studio/studio-state.xml", "<StudioState version='1'><Preferences note='private metadata'/><Listeners/></StudioState>");

            Program.Check(await previews.ReadAsync() == null, "A game without a snapshot has no preview");
            var owned = png.ToArray();
            var saving = previews.SaveAsync(owned);
            owned[0] = 0;

            await saving;

            Program.Check((await previews.ReadAsync())!.SequenceEqual(png), "Preview saves exact owned PNG bytes at snap.png");
            Program.Check(storage.Text("game.html") == "authoritative game" && storage.Text("studio/studio-state.xml") == "<StudioState version='1'><Preferences note='private metadata'/><Listeners/></StudioState>"
                && storage.Writes.All(path => path == "snap.png"), "Preview saving does not mutate game source, settings or undo history");
            var writes = storage.Writes.Count;

            await previews.SaveAsync(png);

            Program.Check(storage.Writes.Count == writes, "Identical screenshot does not rewrite its preview");
            var changed = png.ToArray();
            changed[^1] ^= 1;

            await previews.SaveAsync(changed);

            Program.Check((await previews.ReadAsync())!.SequenceEqual(changed), "The next screenshot replaces the previous preview");
            Program.Check(storage.Text("studio/studio-state.xml")?.Contains("private metadata") == true,
                "Archiving a preview preserves Studio preferences");
            storage.BeforeWrite = _ => throw new IOException("Injected snapshot failure.");

            try
            {
                await previews.SaveAsync(png);
                throw new InvalidOperationException(
                    "Expected snapshot failure.");
            }
            catch (IOException)
            {
                Program.Check((await previews.ReadAsync())!.SequenceEqual(changed), "Failed atomic preview replacement retains the previous image");
            }

            Program.Expect<ArgumentNullException>(() => new ProjectPreviewStore(null!));
            Program.Expect<ArgumentNullException>(() => previews.SaveAsync(null!));
            Program.Expect<ArgumentException>(() => previews.SaveAsync(new byte[] { 1, 2, 3 }));
            var oversizedDimensions = png.ToArray();
            oversizedDimensions[16] = 127;
            Program.Expect<ArgumentException>(() => previews.SaveAsync(oversizedDimensions));
            Program.Expect<UnauthorizedAccessException>(() => ProjectResourcePolicy.ValidateFile("../snap.png"));
            Program.Expect<UnauthorizedAccessException>(() => ProjectResourcePolicy.ValidateFile("snap.jpg"));
            Program.Check(ProjectResourcePolicy.MaximumBytes("snap.png") == ProjectPreviewStore.MaximumBytes, "Preview IO has its explicit bounded native resource policy");
        }
    }
}
