using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;

namespace GameStudio.App
{
    internal static class SourceExportTests
    {
        public static void Run(string root)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(root);
            var fixture = Path.Combine(NativeProjectFixture.Checkout, "source", "GameStudio.Content", "Build", "Shell", ".Test", "source-cases.json");
            using var document = JsonDocument.Parse(File.ReadAllBytes(fixture));
            var cases = document.RootElement.EnumerateArray().ToArray();

            var entries = cases.Select((entry, index) => new
            {
                uid = "uid_case_" + index,
                path = entry.GetProperty("path").GetString(),
                mediaType = "text/plain",
                lines = entry.GetProperty("text").GetString()!.Split('\n')
            }).ToArray();

            var template = Path.Combine(NativeProjectFixture.Checkout, "source", "GameStudio.Content", "Data", "Template", "game-template.html");
            var seed = GameStudio.Engine.ContainerCodec.Read(File.ReadAllText(template));
            var rootCatalog = System.Text.Json.Nodes.JsonNode.Parse(seed.CatalogJson)!.AsObject();
            var items = rootCatalog["entries"]!.AsArray();
            foreach (var entry in entries)
                items.Add(JsonSerializer.SerializeToNode(entry));

            var game = GameStudio.Engine.ContainerCodec.Write(GameStudio.Engine.ContainerCodec.ReadCatalog(rootCatalog.ToJsonString()));
            var html = Encoding.UTF8.GetBytes(game);
            var snapshot = GameStudio.Engine.SourceExport.PrepareAsync(html, "Shared reference").GetAwaiter().GetResult();
            var inventory = snapshot.Inventory;
            var resources = SourceContextCatalog.ReadResources(html);

            foreach (var item in cases)
            {
                var path = item.GetProperty("path").GetString()!;
                var text = item.GetProperty("text").GetString()!;
                var lines = item.GetProperty("lines").GetInt32();
                var bytes = Encoding.UTF8.GetByteCount(text);
                var resource = resources.Single(entry => entry.Path == path);

                Check(ProjectSourceExport.LineCount(text) == lines, "Logical line count: " + path);
                Check(resource.Lines == lines && resource.Bytes == bytes, "Source menu and inventory metadata agree: " + path);
                Check(inventory.Contains($"- {path} | {lines} lines | {bytes} UTF-8 bytes\n", StringComparison.Ordinal), "Exact project inventory row: " + path);
            }

            var corpus = snapshot.Corpus;

            Check(corpus.Contains(inventory, StringComparison.Ordinal), "Prepared project corpus contains the corrected inventory");
        }

        private static void Check(bool condition, string message)
        {
            if (condition == false) throw new InvalidOperationException(message);

            Console.WriteLine("PASS " + message);
        }
    }
}
