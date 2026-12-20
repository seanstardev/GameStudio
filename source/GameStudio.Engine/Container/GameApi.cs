using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json.Nodes;

namespace GameStudio.Engine
{
    /// <summary>Identifies SDK paths owned by Studio when validating game edits.</summary>
    public static class GameApi
    {
        private static readonly JsonObject Package = Load();

        private static readonly HashSet<string> Protected = new(Package.Select(pair => pair.Key), StringComparer.OrdinalIgnoreCase)
        {
            "host/bridge.js", "project-manifest.json"
        };

        public static bool IsProtectedPath(string path)
        {
            if (path == null)
                throw new ArgumentNullException(nameof(path));

            return Protected.Contains(path);
        }

        private static JsonObject Load()
        {
            using var stream = typeof(GameApi).Assembly.GetManifestResourceStream("GameStudio.Engine.Runtime.game-api.json")
                ?? throw new InvalidOperationException("Missing Game API package.");

            using var reader = new StreamReader(stream, Encoding.UTF8);

            return EngineJson.Object(reader.ReadToEnd());
        }
    }
}
