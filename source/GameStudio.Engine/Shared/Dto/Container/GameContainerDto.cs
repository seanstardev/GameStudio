using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;

namespace GameStudio.Engine
{
    public sealed class GameContainerDto
    {
        private readonly string _catalog;

        internal string? PublicationHash { get; }

        public string GameUid { get; }
        public IReadOnlyList<GameResourceDto> Resources { get; }
        public string CatalogJson
            => _catalog;

        internal GameContainerDto(JsonObject catalog, string? serialized = null, string? publicationHash = null)
        {
            if (catalog == null)
                throw new ArgumentNullException(nameof(catalog));

            _catalog = serialized
                ?? catalog.ToJsonString(EngineJson.Compact);

            PublicationHash = publicationHash;
            GameUid = catalog["gameUid"]!.GetValue<string>();

            var entries = catalog["entries"]!.AsArray().Select(node => new GameResourceDto(
                node!["uid"]!.GetValue<string>(),
                node["path"]!.GetValue<string>(),
                node["mediaType"]!.GetValue<string>(),
                node["lines"]!.AsArray().Select(line => line!.GetValue<string>()))).ToArray();

            Resources = Array.AsReadOnly(entries);
        }

        internal JsonObject CopyCatalog()
            => EngineJson.Object(_catalog);
    }
}
