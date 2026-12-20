using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json.Nodes;
using GameStudio.Engine;

namespace GameStudio.EngineTests
{
    internal static class AuthoredValidationReuseChecks
    {
        internal static void Run()
        {
            ValidationReuse.DataRecords.Clear();
            var original = Container("uid_data_cache", "{\"x\":1,\"text\":\"界\"}");
            var first = AuthoredDocumentStore.List(original);
            var warm = AuthoredDocumentStore.List(ContainerCodec.ReadCatalog(original.CatalogJson));

            Program.Check(first.Single().PayloadJson == warm.Single().PayloadJson
                && first.Single().Revision == warm.Single().Revision,
                "Identical immutable catalogs reuse the same fully validated Data result");
            Program.Expect<NotSupportedException>(() => ((IList<GameRecordDto>)warm).Clear());

            foreach (var record in warm)
            {
                var serialized = Encoding.UTF8.GetBytes(JsonNode.Parse(record.EnvelopeJson)!.ToJsonString(EngineJson.Indented) + "\n");
                Program.Check(record.StorageBytes == serialized.Length,
                    "Cached quota accounting equals the exact UTF-8 record serialization, including Unicode");
            }

            var changed = AuthoredDocumentStore.List(Container("uid_data_cache", "{\"x\":2}"));
            var reidentified = AuthoredDocumentStore.List(Container("uid_data_other", "{\"x\":1,\"text\":\"界\"}"));

            Program.Check(changed.Single().PayloadJson.Contains("2", StringComparison.Ordinal)
                && changed.Single().Revision != first.Single().Revision,
                "A changed Data payload cannot reuse an earlier validation receipt");
            Program.Check(reidentified.Single().Revision != first.Single().Revision,
                "A changed Data UID cannot reuse an earlier document revision");
            Program.Expect<System.Text.Json.JsonException>(() => AuthoredDocumentStore.List(Container("uid_data_cache", "{\"x\":1e999}")));
            Program.Check(AuthoredDocumentStore.List(original).Single().Revision == first.Single().Revision,
                "An invalid new document never poisons a previously verified result");
        }

        private static GameContainerDto Container(string uid, string payload)
        {
            var catalog = JsonNode.Parse(ContainerChecks.Fixture().CatalogJson)!.AsObject();
            catalog["entries"]!.AsArray().Add(new JsonObject
            {
                ["uid"] = uid, ["path"] = "data/layout.json", ["mediaType"] = "application/json",
                ["lines"] = new JsonArray(payload)
            });

            return ContainerCodec.ReadCatalog(catalog.ToJsonString());
        }
    }
}
