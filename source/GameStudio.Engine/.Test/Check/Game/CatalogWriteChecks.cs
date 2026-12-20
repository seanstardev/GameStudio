using System;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading;
using GameStudio.Engine;

namespace GameStudio.EngineTests
{
    internal static class CatalogWriteChecks
    {
        internal static void Run()
        {
            var container = ContainerChecks.Fixture();
            var catalog = container.CopyCatalog();
            var original = container.CatalogJson;
            var expected = ContainerCodec.WriteUncached(container);
            var actual = ContainerCodec.WriteCatalog(catalog);

            Program.Check(actual == expected && container.CatalogJson == original,
                "Operation-owned catalog writing must match the full canonical writer byte for byte");
            Program.Check(ContainerCodec.ReadUncached(actual).GameUid == container.GameUid,
                "Direct catalog output still passes fresh full container validation");
            Program.Expect<ArgumentNullException>(() => ContainerCodec.WriteCatalog(null!));
            Program.Expect<OperationCanceledException>(() => ContainerCodec.WriteCatalog(container.CopyCatalog(), new CancellationToken(true)));

            var malformed = container.CopyCatalog();
            malformed["entries"]!.AsArray()[0]!["path"] = "../escape";

            Program.Expect<InvalidDataException>(() => ContainerCodec.WriteCatalog(malformed));
            var duplicate = container.CopyCatalog();
            duplicate["entries"]!.AsArray()[1]!["uid"] = duplicate["entries"]![0]!["uid"]!.GetValue<string>();

            Program.Expect<InvalidDataException>(() => ContainerCodec.WriteCatalog(duplicate));
            var broken = container.CopyCatalog();
            var module = broken["entries"]!.AsArray().Single(item => item!["path"]!.GetValue<string>() == "x.js")!;
            module["lines"] = new JsonArray("const invalid = ;");

            Program.Rejected(() => ContainerCodec.WriteCatalog(broken));
        }
    }
}
