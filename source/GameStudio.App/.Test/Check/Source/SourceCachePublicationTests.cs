using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;

namespace GameStudio.App
{
    internal static class SourceCachePublicationTests
    {
        public static void Run(string root)
        {
            var workspace = Path.Combine(root, "cache-publication");
            NativeProjectFixture.Directories(workspace);
            var game = Path.Combine(workspace, "Workspace", "games", "Game");
            var source = Path.Combine(game, "source");
            var reference = Path.Combine(workspace, "Data", "Agent", "agent-reference.txt");
            var html = Path.Combine(game, "game.html");
            Directory.CreateDirectory(game);
            File.WriteAllText(reference, "Shared contract");
            File.WriteAllText(html, Html("original"));
            using var files = new ProjectFilesProxy(game);
            NativeProjectFixture.Connect(files);
            var original = files.CaptureExport();
            Check(files.CaptureExport().SequenceEqual(original) && Directory.Exists(source) == false,
                "Repeated preparation needs no source folder");
            Write(files, "applied");
            Check(Directory.Exists(source) == false && Encoding.UTF8.GetString(files.CaptureExport()).Contains("applied", StringComparison.Ordinal),
                "Apply and upload use the current game directly");

            Directory.CreateDirectory(source);
            var legacy = Path.Combine(source, "project.txt");
            File.WriteAllText(legacy, "stale");
            File.WriteAllText(Path.Combine(source, "export.json"), "{broken");
            using (var blocked = new FileStream(legacy, FileMode.Open, FileAccess.Read, FileShare.None))
            {
                File.WriteAllText(html, Html("external edit"));
                File.WriteAllText(reference, "New shared contract", new UTF8Encoding(true));
                foreach (var format in new[] { "aider", "aider-explicit", "v4a" })
                {
                    var corpus = Encoding.UTF8.GetString(files.CaptureExport(null, format));
                    var document = Encoding.UTF8.GetString(files.CaptureExport("uid_example", format));

                    Check(corpus.Contains("external edit", StringComparison.Ordinal)
                        && corpus.EndsWith("New shared contract", StringComparison.Ordinal)
                        && document.Contains("external edit", StringComparison.Ordinal),
                        "Current game, reference and individual file despite locked legacy corpus for " + format);
                }

                File.WriteAllText(html, "invalid authoritative game source");
                Reject(() => files.CaptureExport(), "Invalid game never falls back to previous snapshot");
            }

            Check(File.ReadAllText(legacy) == "stale" && File.ReadAllText(Path.Combine(source, "export.json")) == "{broken",
                "Existing files are never refreshed or removed");
        }

        private static string Html(string text)
        {
            var entries = new System.Text.Json.Nodes.JsonArray();
            foreach (var path in new[] { "project-manifest.json", "host/bridge.js", "host/shell.html", "host/main.js", "host/theme.css", "host/utilities.css", "example.js" })
            {
                var source = path == "example.js"
                    ? "export const value=" + JsonSerializer.Serialize(text) + ";\n"
                    : "";

                entries.Add(new System.Text.Json.Nodes.JsonObject
                {
                    ["uid"] = path == "example.js"
                        ? "uid_example"
                        : "uid_" + entries.Count,
                    ["path"] = path,
                    ["mediaType"] = path.EndsWith(".js", StringComparison.Ordinal)
                        ? "text/javascript"
                        : "text/plain",
                    ["lines"] = JsonSerializer.SerializeToNode(source.Split('\n'))
                });
            }

            var catalog = new System.Text.Json.Nodes.JsonObject
            {
                ["format"] = "gamestudio.single-file/v1",
                ["gameUid"] = "uid_cache_root",
                ["entries"] = entries
            };

            return GameStudio.Engine.ContainerCodec.Write(
                GameStudio.Engine.ContainerCodec.ReadCatalog(catalog.ToJsonString()));
        }

        private static string ReadExample(string path)
            => GameStudio.Engine.ContainerCodec.Read(File.ReadAllText(path)).Resources.Single(item => item.Path == "example.js").Text;

        private static void Write(ProjectFilesProxy files, string text)
        {
            var patch = "*** Begin Patch\n*** Update File: example.js\n@@\n-"
                + ReadExample(files.ActiveGamePath).TrimEnd('\n')
                + "\n+export const value=" + JsonSerializer.Serialize(text) + ";\n*** End Patch";

            files.Engine!.Session.ApplyAsync("diff-cache-" + Guid.NewGuid().ToString("N"), patch).GetAwaiter().GetResult();
            files.Engine.AfterCommitAsync().GetAwaiter().GetResult();
            Check(ReadExample(files.ActiveGamePath).Contains(text, StringComparison.Ordinal),
                "Authoritative native commit succeeds independently of its derived cache");
        }

        private static void Reject(Action action, string message)
        {
            try
            {
                action();
            }
            catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or InvalidOperationException)
            {
                Check(true, message);

                return;
            }

            throw new InvalidOperationException(message);
        }

        private static void Check(bool condition, string message)
        {
            if (condition == false)
                throw new InvalidOperationException(message);

            Console.WriteLine("PASS " + message);
        }
    }
}
