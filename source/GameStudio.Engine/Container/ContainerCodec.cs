using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading;

namespace GameStudio.Engine
{
    /// <summary>Reads and writes the standalone HTML game and its document catalogue.</summary>
    public static class ContainerCodec
    {
        public const string Format = "gamestudio.single-file/v1";
        public const int MaximumBytes = 67108864;

        public static IGameDocumentBridge? Bridge { get; set; }

        internal static IGameDocumentBridge RequireBridge()
            => Bridge
                ?? throw new IOException(
                    "The Game Engine Library is unavailable.");

        public static GameContainerDto Read(string html)
        {
            if (html == null)
                throw new ArgumentNullException(nameof(html));
            if (Encoding.UTF8.GetByteCount(html) > MaximumBytes)
                throw new InvalidDataException(
                    "Game exceeds the 64 MiB project limit.");

            RequireBridge();
            var key = ValidationIdentity.Text("container-read/" + Format, html);

            if (ValidationReuse.Containers.Find(key) is { } known && known.Input == html)
                return known.Value;

            var result = ReadUncached(html);
            ValidationReuse.Containers.Store(key, new VerifiedTextDto<GameContainerDto>(html, result),
                512L + html.Length * 2L + result.CatalogJson.Length * 10L + result.Resources.Count * 512L);

            return result;
        }

        internal static GameContainerDto ReadUncached(string html)
        {
            if (html == null)
                throw new ArgumentNullException(nameof(html));
            if (Encoding.UTF8.GetByteCount(html) > MaximumBytes)
                throw new InvalidDataException(
                    "Game exceeds the 64 MiB project limit.");

            return ReadDocument("read", html);
        }

        public static GameContainerDto ReadCatalog(string json)
        {
            if (json == null)
                throw new ArgumentNullException(nameof(json));

            return ReadDocument("catalog", json);
        }

        private static GameContainerDto ReadDocument(string kind, string input)
        {
            string hash;

            try
            {
                hash = ContentIdentity.Hash(new UTF8Encoding(false, true).GetBytes(input));
            }
            catch (EncoderFallbackException error)
            {
                throw new InvalidDataException(
                    "Game document contains invalid Unicode.", error);
            }

            var response = RequireBridge().ProcessDocument(kind, input, CancellationToken.None);

            if (response == "invalid")
                throw new InvalidDataException(
                    "The Game Engine Library rejected the game document.");

            if (response == null || !response.StartsWith(hash + "|", StringComparison.Ordinal))
                throw new IOException(
                    "Game Engine Library reply did not match the requested document.");

            var json = response.Substring(hash.Length + 1);

            return new GameContainerDto(EngineJson.Object(json), json);
        }

        public static string Write(GameContainerDto container, CancellationToken cancellation = default)
        {
            if (container == null)
                throw new ArgumentNullException(nameof(container));

            cancellation.ThrowIfCancellationRequested();
            RequireBridge();
            var input = container.CatalogJson;
            var key = ValidationIdentity.Text("container-write/" + Format, input);

            if (ValidationReuse.Rebuilds.Find(key) is { } known && known.Input == input)
            {
                cancellation.ThrowIfCancellationRequested();

                return known.Value;
            }

            var html = Publish(container.CatalogJson, null, null, true, cancellation).Html;
            cancellation.ThrowIfCancellationRequested();
            ValidationReuse.Rebuilds.Store(key, new VerifiedTextDto<string>(input, html), 512L + input.Length * 2L + html.Length * 2L);

            return html;
        }

        internal static string WriteUncached(GameContainerDto container, CancellationToken cancellation = default)
        {
            if (container == null)
                throw new ArgumentNullException(nameof(container));

            return Publish(container.CatalogJson, null, null, false, cancellation).Html;
        }

        internal static string WriteCatalog(JsonObject catalog, CancellationToken cancellation = default)
        {
            if (catalog == null)
                throw new ArgumentNullException(nameof(catalog));

            cancellation.ThrowIfCancellationRequested();

            return Publish(catalog.ToJsonString(EngineJson.Compact), null, null, true, cancellation).Html;
        }

        internal static (string Html, GameContainerDto Container) PublishData(
            GameContainerDto source, string path, string uid, string? text, GameRecordDto? record,
            string? baseRevision, CancellationToken cancellation)
        {
            var change = new
            {
                action = record == null
                    ? "delete"
                    : "put",
                path,
                uid,
                text,
                baseRevision,
                revision = record?.Revision
            };

            var publication = Publish(source.CatalogJson, source, change, true, cancellation);
            var resource = publication.Container.Resources.SingleOrDefault(item => item.Path == path);

            if (record == null
                ? resource != null
                : resource?.Uid != uid || resource.Text != text)
                throw new IOException(
                    "Published Data did not match the verified change.");

            Remember(publication.Html, publication.Container);

            return publication;
        }

        private static (string Html, GameContainerDto Container) Publish(
            string catalog, GameContainerDto? source, object? change, bool reuse, CancellationToken cancellation)
        {
            cancellation.ThrowIfCancellationRequested();
            var bridge = RequireBridge();
            var key = source?.PublicationHash;
            var header = System.Text.Json.JsonSerializer.Serialize(new { change, @base = key }) + "\n";

            var request = key == null
                ? header + catalog
                : header;

            var reply = bridge.ProcessDocument("write", request, cancellation);
            if (reply == "miss" && key != null)
            {
                // A cache miss has no side effects. Reissue only to the same JS writer.
                cancellation.ThrowIfCancellationRequested();
                request = header + catalog;
                reply = bridge.ProcessDocument("write", request, cancellation);
            }

            cancellation.ThrowIfCancellationRequested();
            CheckDiagnostic(reply);
            if (reply == "invalid")
                throw new InvalidDataException(
                    "The Game Engine Library rejected the publication.");

            var fields = reply?.Split(new[] { '\n' }, 6);

            if (fields == null || fields.Length != 6 || fields[0] != Digest(request)
                || fields[1] != Digest(fields[4]) || fields[2] != Digest(fields[5])
                || fields[3] != "full" && (fields[3] != "delta" || key == null)
                || fields[5].Length == 0 || Encoding.UTF8.GetByteCount(fields[5]) > MaximumBytes)
                throw new IOException(
                    "The Game Engine Library returned an invalid publication.");

            var result = new GameContainerDto(EngineJson.Object(fields[4]), fields[4], fields[1]);
            if (source != null && result.GameUid != source.GameUid)
                throw new IOException(
                    "The published game identity changed unexpectedly.");

            cancellation.ThrowIfCancellationRequested();
            if (reuse && change == null)
                Remember(fields[5], result);

            return (fields[5], result);
        }

        public static byte[] Publish(byte[] source, CancellationToken cancellation = default)
        {
            if (source == null)
                throw new ArgumentNullException(nameof(source));
            if (source.Length > MaximumBytes)
                throw new InvalidDataException(
                    "Game exceeds the 64 MiB project limit.");

            var utf8 = new UTF8Encoding(false, true);
            var html = Transform("publish", utf8.GetString(source), cancellation);
            if (utf8.GetByteCount(html) > MaximumBytes)
                throw new InvalidDataException(
                    "Published game exceeds the 64 MiB limit.");

            return utf8.GetBytes(html);
        }

        internal static string Transform(string kind, string input, CancellationToken cancellation, string? path = null)
        {
            cancellation.ThrowIfCancellationRequested();
            var reply = RequireBridge().ProcessDocument(kind, input, cancellation);
            cancellation.ThrowIfCancellationRequested();
            CheckDiagnostic(reply);
            if (kind == "records")
            {
                if (reply == "invalid-payload")
                    throw new System.Text.Json.JsonException(
                        "The saved payload is invalid.");
                if (reply is "invalid" or "quota")
                    throw new InvalidDataException(
                        "The saved record is invalid or exceeds its storage limit.");
            }

            if (reply == "invalid" && path != null)
                throw new PatchRejectedException(
                    "Invalid JSON document: " + path, new PatchDiagnosticDto("module-invalid", path));

            var fields = reply?.Split(new[] { '\n' }, 3);
            if (fields == null || fields.Length != 3 || fields[0] != Digest(input)
                || fields[2].Length == 0 || fields[1] != Digest(fields[2]))
                throw new IOException(
                    "The Game Engine Library returned an invalid " + kind + " response.");

            return fields[2];
        }

        private static void CheckDiagnostic(string? reply)
        {
            const string prefix = "diagnostic|";
            if (reply == null || !reply.StartsWith(prefix, StringComparison.Ordinal))
                return;

            var error = EngineJson.Object(reply.Substring(prefix.Length));
            throw new PatchRejectedException(error["message"]!.GetValue<string>(),
                new PatchDiagnosticDto("module-invalid", error["path"]!.GetValue<string>(),
                    sourceLine: error["sourceLine"]?.GetValue<int>(), column: error["column"]?.GetValue<int>()));
        }

        private static string Digest(string value)
            => ContentIdentity.Hash(new UTF8Encoding(false, true).GetBytes(value));

        internal static void Remember(string html, GameContainerDto container)
        {
            var key = ValidationIdentity.Text("container-read/" + Format, html);

            ValidationReuse.Containers.Store(key, new VerifiedTextDto<GameContainerDto>(html, container),
                512L + html.Length * 2L + container.CatalogJson.Length * 14L + container.Resources.Count * 512L);
        }

        internal static JsonArray Lines(string text)
            => new JsonArray(text.Split('\n').Select(line => (JsonNode?)JsonValue.Create(line)).ToArray());
    }
}
