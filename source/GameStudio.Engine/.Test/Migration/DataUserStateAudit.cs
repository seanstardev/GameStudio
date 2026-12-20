using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using GameStudio.Engine;
using GameStudio.History;

namespace GameStudio.EngineTests
{
    internal static class DataUserStateAudit
    {
        internal static void Run(string projects, string report)
        {
            var results = new List<object>();

            foreach (var project in Directory.GetDirectories(projects))
            {
                State(project, results);
                var checkpoints = Path.Combine(project, "checkpoint");

                if (Directory.Exists(checkpoints))
                {
                    foreach (var checkpoint in Directory.GetDirectories(checkpoints))
                        State(checkpoint, results);
                }
            }

            File.WriteAllText(report, JsonSerializer.Serialize(results, new JsonSerializerOptions { WriteIndented = true }));
            Console.WriteLine("PASS " + results.Count + " reconstructed executable states use the Data/User contract.");
        }

        private static void State(string folder, List<object> results)
        {
            var image = File.ReadAllBytes(Path.Combine(folder, "state", "base.html"));
            Check(image, folder, "base", results);
            string? parent = null;

            foreach (var kind in new[] { "applied", "redo" })
            {
                var path = Path.Combine(folder, "state", kind);

                var remaining = Directory.Exists(path)
                    ? Directory.GetFiles(path, "*.xml").Select(Read).ToList()
                    : new List<HistoryChangeDto>();

                while (remaining.Count != 0)
                {
                    var change = remaining.Single(item => item.Metadata.ParentId == parent);
                    image = change.RedoGame(image);
                    Check(image, folder, change.Metadata.Id, results);
                    remaining.Remove(change);
                    parent = change.Metadata.Id;
                }
            }

            Check(File.ReadAllBytes(Path.Combine(folder, "game.html")), folder, "current", results);
        }

        private static void Check(byte[] bytes, string folder, string state, List<object> results)
        {
            var game = ContainerCodec.Read(Encoding.UTF8.GetString(bytes));

            foreach (var entry in game.Resources)
            {
                var text = entry.Text;

                var retired = text.Contains("openEditorDocument", StringComparison.Ordinal)
                    || text.Contains("createEditorManager", StringComparison.Ordinal)
                    || text.Contains("await editor.cancel(payload=>game.applyEditLayout", StringComparison.Ordinal)
                    || text.Contains("data/editor/", StringComparison.Ordinal)
                    || entry.Path == "host/editor-document.js"
                    || Regex.IsMatch(text, "[.](?:read|save|delete|list|getInitial)[(]\\s*['\"]settings['\"]");

                if (retired)
                    throw new InvalidDataException(
                        "Retired game API remains at " + folder + " / " + state + " / " + entry.Path);
            }

            var records = AuthoredDocumentStore.List(game);
            results.Add(new { folder, state, sha256 = ContentIdentity.Hash(bytes), dataDocuments = records.Count });
        }

        private static HistoryChangeDto Read(string path)
        {
            using var input = File.OpenRead(path);

            return HistoryXml.Read(input);
        }
    }
}
