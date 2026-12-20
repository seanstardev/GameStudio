using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using GameStudio.Engine;

namespace GameStudio.EngineTests
{
    internal static class CatalogEncodingChecks
    {
        internal static async Task RunAsync()
        {
            var baseline = ContainerChecks.Fixture();
            var editable = Encoding.UTF8.GetBytes(ContainerCodec.Write(baseline));
            var archive = GameArchive.Pack(editable);
            var compressed = Encoding.UTF8.GetString(archive);
            Program.Check(!editable.SequenceEqual(archive) && GameArchive.Expand(archive).SequenceEqual(editable),
                "Packing preserves exact editable bytes including whitespace");
            Program.Check(Encoding.UTF8.GetString(editable).Contains(">\n{\n", StringComparison.Ordinal),
                "Studio writes line-oriented catalog JSON");
            var invalid = Regex.Replace(compressed, "(\"decodedBytes\":)[0-9]+", match => match.Groups[1].Value + "1");
            Program.Expect<InvalidDataException>(() => GameArchive.Expand(Encoding.UTF8.GetBytes(invalid)));
            var match = Regex.Match(compressed, "<script type=\"application/json\" id=\"gamestudio-bundle\">([\\s\\S]*?)</script>");
            var decoded = ContainerCodec.ReadCatalog(match.Groups[1].Value).CatalogJson;
            var plain = Encoding.UTF8.GetString(editable);

            Program.Check(EngineJson.String(EngineJson.Object(match.Groups[1].Value)["encoding"]) == "gzip-base64/v1",
                "Archive output uses the versioned compressed catalog envelope");
            Program.Check(ContainerCodec.Read(plain).Resources.Select(item => item.Text)
                .SequenceEqual(ContainerCodec.Read(compressed).Resources.Select(item => item.Text)),
                "Both container encodings preserve exact source text without a migration");
            Program.Check(ContainerCodec.ReadUncached(compressed).CatalogJson == decoded,
                "Compression round trip preserves decoded catalog bytes");
            Program.Expect<OperationCanceledException>(() => ContainerCodec.Write(baseline, new CancellationToken(true)));

            var literal = await SourceExport.PrepareAsync(Encoding.UTF8.GetBytes(plain), "Reference");

            var encoded = await SourceExport.PrepareAsync(Encoding.UTF8.GetBytes(compressed), "Reference");

            Program.Check(literal.Corpus == encoded.Corpus && literal.Inventory == encoded.Inventory
                && literal.Attachment(explicitLines: true).Text == encoded.Attachment(explicitLines: true).Text,
                "Literal and Explicit agent uploads remain byte-identical across container encodings");

            var storage = new MemoryProjectStorage();
            storage.Seed("game.html", plain);
            using var session = await ProjectSession.OpenAsync(storage);

            await session.ReadAuthoredAsync();

            await session.CaptureSourceAsync();

            await TestUserPlanner.Create(storage).WriteAsync("user", "slot-1", "{\"score\":42}", null);

            Program.Check(storage.Text("game.html") == plain,
                "Opening, source reads and User saves never convert an existing game");
            using (var change = await session.PreparePatchAsync("diff-compressed", "x.js\n<<<<<<< SEARCH\nb\n=======\nB\n>>>>>>> REPLACE\n"))
                await change.CommitAsync();

            var changed = storage.Text("game.html")!;
            var rows = await session.ReadHistoryAsync();

            Program.Check(!changed.Contains("\"encoding\":\"" + "gzip-base64/v1" + "\"", StringComparison.Ordinal),
                "A source change keeps the active file editable");

            await session.ChangeHistoryAsync(HistoryDirectionEnum.Undo, new[] { rows[0].Name });

            Program.Check(storage.Text("game.html") == plain, "Undo restores the exact original uncompressed HTML");

            await session.ChangeHistoryAsync(HistoryDirectionEnum.Redo, new[] { rows[0].Name });

            Program.Check(storage.Text("game.html") == changed, "Redo restores the exact editable HTML");
            var user = await TestUserPlanner.Create(storage).ReadAsync("user", "slot-1");

            Program.Check(user?.PayloadJson == "{\"score\":42}", "User progress survives the encoding transition and Undo/Redo");

            RejectEnvelopes(match.Groups[1].Value);
        }

        private static void RejectEnvelopes(string encoded)
        {
            var valid = EngineJson.Object(encoded);

            foreach (var encoding in new[] { "gzip-base64-prototype", "gzip-base64/v2", "zip", "" })
            {
                var unknown = (JsonObject)valid.DeepClone();
                unknown["encoding"] = encoding;
                Program.Expect<InvalidDataException>(() => ContainerCodec.ReadCatalog(unknown.ToJsonString()));
            }

            foreach (var size in new[] { -1, 0, 1, ContainerCodec.MaximumBytes + 1 })
            {
                var invalid = (JsonObject)valid.DeepClone();
                invalid["decodedBytes"] = size;
                Program.Expect<InvalidDataException>(() => ContainerCodec.ReadCatalog(invalid.ToJsonString()));
            }

            foreach (var payload in new[] { "?not base64", "", "AAAA", valid["payload"]!.GetValue<string>() + "\n" })
            {
                var invalid = (JsonObject)valid.DeepClone();
                invalid["payload"] = payload;
                Program.Expect<InvalidDataException>(() => ContainerCodec.ReadCatalog(invalid.ToJsonString()));
            }

            var bytes = Convert.FromBase64String(valid["payload"]!.GetValue<string>());

            foreach (var cut in Enumerable.Range(1, 16))
            {
                var truncated = (JsonObject)valid.DeepClone();
                truncated["payload"] = Convert.ToBase64String(bytes.Take(bytes.Length - cut).ToArray());
                Program.Expect<InvalidDataException>(() => ContainerCodec.ReadCatalog(truncated.ToJsonString()));
            }

            foreach (var index in new[] { 0, 2, bytes.Length / 2, bytes.Length - 8 })
            {
                var damaged = bytes.ToArray();
                damaged[index] ^= 128;
                var corrupt = (JsonObject)valid.DeepClone();
                corrupt["payload"] = Convert.ToBase64String(damaged);
                Program.Expect<InvalidDataException>(() => ContainerCodec.ReadCatalog(corrupt.ToJsonString()));
            }

            var extra = (JsonObject)valid.DeepClone();
            extra["unknown"] = true;
            Program.Expect<InvalidDataException>(() => ContainerCodec.ReadCatalog(extra.ToJsonString()));
            Program.Expect<InvalidDataException>(() => ContainerCodec.ReadCatalog(Envelope(new byte[] { 255, 254, 253 })));

            var unusual = ContainerCodec.ReadCatalog(encoded).CopyCatalog();
            unusual["encoding"] = "custom-game-metadata";
            Program.Check(ContainerCodec.ReadCatalog(unusual.ToJsonString()).GameUid == "uid_root",
                "An existing uncompressed catalog retains arbitrary root metadata");
        }

        private static string Envelope(byte[] bytes)
        {
            using var output = new MemoryStream();

            using (var gzip = new GZipStream(output, CompressionLevel.Optimal, true))
                gzip.Write(bytes, 0, bytes.Length);

            return new JsonObject
            {
                ["encoding"] = "gzip-base64/v1",
                ["decodedBytes"] = bytes.Length,
                ["payload"] = Convert.ToBase64String(output.ToArray())
            }.ToJsonString();
        }
    }
}
