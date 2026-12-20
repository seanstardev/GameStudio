using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using GameStudio.Engine;

namespace GameStudio.EngineTests
{
    internal static class EmbeddedNameChecks
    {
        private const string Patch = "*** Begin Patch\n*** Update File: x.js\n@@\n-a\n+A\n*** End Patch\n";

        internal static async Task RunAsync(byte[] png)
        {
            using var fixture = new WorkspaceFixture();
            await fixture.Workspace.CreateAsync("Test game", fixture.Game);
            var folder = Path.Combine(fixture.Root, "games", "Test game");
            var path = Path.Combine(folder, "game.html");
            var legacy = NamedImage(File.ReadAllText(path));
            File.WriteAllBytes(path, legacy);
            File.WriteAllBytes(Path.Combine(folder, "state", "base.html"), legacy);
            var imported = PublishedGameImport.Inspect("Evening.play.html", legacy, default);
            Program.Check(imported?.Name == "Evening.play", "Import ignores both embedded names");
            Program.Check(PublishedGameImport.Inspect("CON.html", legacy, default)?.Name == "Imported game",
                "An invalid filename never revives an embedded name");

            var store = new CheckpointStore(folder);
            var first = store.Create("alpha", "Named image", png, store.CaptureIdentity());
            using (var session = await ProjectSession.OpenAsync(new FileProjectStorage(folder)))
            {
                await session.ApplyAsync("diff-cutover", Patch);

                await session.CloseAsync();
            }

            var current = File.ReadAllBytes(path);
            var game = ContainerCodec.Read(Encoding.UTF8.GetString(current));
            var manifest = game.Resources.Single(item => item.Path == "project-manifest.json");
            Program.Check(!game.CopyCatalog().ContainsKey("projectName")
                && !JsonNode.Parse(manifest.Text)!.AsObject().ContainsKey("project"),
                "The first ordinary patch removes both names");
            Program.Check(game.GameUid == ContainerCodec.Read(Encoding.UTF8.GetString(legacy)).GameUid,
                "The cutover keeps the game UID");
            Program.Check(PublishedGameImport.Inspect("Fresh.html", current, default)?.Name == "Fresh",
                "A nameless game uses the filename on import");
            await MoveAsync(folder, HistoryDirectionEnum.Undo, legacy);

            await MoveAsync(folder, HistoryDirectionEnum.Redo, current);

            var second = store.Create("beta", "Nameless image", png, store.CaptureIdentity());
            using (var session = await ProjectSession.OpenAsync(new FileProjectStorage(folder)))
            {
                await session.ApplyAsync("diff-next", Patch.Replace("-a\n+A", "-b\n+B"));

                await session.CloseAsync();
            }

            store.Restore(second.Folder);
            Program.Check(current.SequenceEqual(File.ReadAllBytes(path)), "Restore preserves the nameless checkpoint exactly");
            store.Restore(first.Folder);
            Program.Check(legacy.SequenceEqual(File.ReadAllBytes(path)), "Restore preserves the named checkpoint exactly");
        }

        private static async Task MoveAsync(string folder, HistoryDirectionEnum direction, byte[] expected)
        {
            using var session = await ProjectSession.OpenAsync(new FileProjectStorage(folder));
            var result = await session.ChangeHistoryAsync(direction, new[] { "diff-cutover.xml" });
            Program.Check(result.Completed == 1 && expected.SequenceEqual(File.ReadAllBytes(Path.Combine(folder, "game.html"))),
                direction + " across embedded name removal restores exact bytes");
            await session.CloseAsync();
        }

        private static byte[] NamedImage(string html)
        {
            // Seed the old uncompressed format without invoking the current publisher.
            var catalog = ContainerCodec.Read(html).CopyCatalog();
            catalog["projectName"] = "Old name";
            var entry = catalog["entries"]!.AsArray().Single(item => item!["path"]!.GetValue<string>() == "project-manifest.json")!;
            var manifest = JsonNode.Parse(string.Join("\n", entry["lines"]!.AsArray().Select(line => line!.GetValue<string>())))!;
            manifest["project"] = "Old name";
            entry["lines"] = JsonSerializer.SerializeToNode(new[] { manifest.ToJsonString() });
            const string marker = "id=\"gamestudio-bundle\">";
            var start = html.IndexOf(marker, StringComparison.Ordinal) + marker.Length;
            var end = html.IndexOf("</script>", start, StringComparison.Ordinal);

            return Encoding.UTF8.GetBytes(html[..start] + catalog.ToJsonString() + html[end..]);
        }
    }
}
