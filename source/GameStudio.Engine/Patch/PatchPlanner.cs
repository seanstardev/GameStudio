using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading;

namespace GameStudio.Engine
{
    /// <summary>Resolves edits against project documents and produces a change plan before publication.</summary>
    public sealed class PatchPlanner
    {
        private readonly IEngineIdentitySource _identities;

        public PatchPlanner() : this(new EngineIdentitySource())
        {
        }

        public PatchPlanner(IEngineIdentitySource identities)
        {
            _identities = identities
                ?? throw new ArgumentNullException(nameof(identities));
        }

        public PatchPlanDto Plan(GameContainerDto container, string body, CancellationToken cancellation = default)
        {
            if (container == null)
                throw new ArgumentNullException(nameof(container));
            if (body == null)
                throw new ArgumentNullException(nameof(body));

            cancellation.ThrowIfCancellationRequested();

            try
            {
                var knownPaths = new HashSet<string>(container.Resources.Select(resource => resource.Path), StringComparer.Ordinal);
                var parsed = PatchParser.Parse(body, knownPaths);
                var root = container.CopyCatalog();
                var entries = root["entries"]!.AsArray();

                var operations = parsed.Format != PatchFormatEnum.V4a
                    ? ApplyAider(entries, parsed, cancellation)
                    : ApplyV4a(entries, parsed, cancellation);

                if (operations.Count == 0)
                {
                    var format = parsed.Format != PatchFormatEnum.V4a
                        ? "SEARCH/REPLACE"
                        : "V4A";

                    throw PatchRules.Reject(format + " response makes no change.", code: "no-change");
                }

                FormatChangedData(entries, operations, cancellation);
                var candidate = ContainerCodec.ReadCatalog(root.ToJsonString(EngineJson.Compact));
                var html = ContainerCodec.Write(candidate, cancellation);

                return new PatchPlanDto(html, parsed.Summary, ContainerCodec.Read(html), operations, parsed.Format);
            }
            catch (PatchRejectedException error)
            {
                throw new PatchRejectedException(error.Message + " Validation stopped at this error; additional issues may remain.", error.Diagnostic);
            }
        }

        private static void FormatChangedData(
            JsonArray entries,
            IReadOnlyList<AppliedEditDto> operations,
            CancellationToken cancellation)
        {
            foreach (var edit in operations)
            {
                cancellation.ThrowIfCancellationRequested();

                if (edit.Operation == "delete" || edit.Path.StartsWith("data/", StringComparison.Ordinal) == false)
                    continue;

                var entry = Find(entries, edit.Path);

                if (entry != null && EngineJson.String(entry["mediaType"]) == "application/json")
                    entry["lines"] = ContainerCodec.Lines(DataJsonFormatter.FormatSource(Text(entry), edit.Path, cancellation));
            }
        }

        private IReadOnlyList<AppliedEditDto> ApplyAider(JsonArray entries, ParsedPatchDto parsed, CancellationToken cancellation)
        {
            var documents = new Dictionary<string, WorkingDocument>(StringComparer.Ordinal);
            var order = new List<string>();

            foreach (var operation in parsed.Operations)
            {
                cancellation.ThrowIfCancellationRequested();

                if (documents.TryGetValue(operation.Path, out var document) == false)
                {
                    var entry = Find(entries, operation.Path);

                    if (entry == null && Collides(entries, operation.Path))
                        throw PatchRules.Reject("Use the exact document-path casing.", operation.Path, operation.Number, "path-conflict");
                    if (entry == null && AiderText.Blank(AiderText.Unwrap(string.Join("\n", operation.Hunks[0].Search), operation.Path)) == false)
                        throw PatchRules.Reject("Document does not exist. Use empty SEARCH to create it.", operation.Path, operation.Number, "document-not-found");

                    var content = entry == null
                        ? ""
                        : Text(entry);

                    document = new WorkingDocument(entry, content);
                    documents.Add(operation.Path, document);
                    order.Add(operation.Path);
                }

                document.Content = TextPatcher.ApplyAider(document.Content, operation.Hunks[0], operation.Path, operation.Number, cancellation);
            }

            var edits = new List<AppliedEditDto>();

            foreach (var path in order)
            {
                var document = documents[path];

                if (document.Entry != null && document.Content == document.Original)
                    continue;

                var operation = "modify";

                if (document.Entry == null)
                {
                    operation = "add";
                    entries.Add(NewEntry(path, document.Content));
                }
                else
                {
                    document.Entry["lines"] = ContainerCodec.Lines(document.Content);
                }

                edits.Add(new AppliedEditDto(operation, path, operation + " " + path));
            }

            return Array.AsReadOnly(edits.ToArray());
        }

        private IReadOnlyList<AppliedEditDto> ApplyV4a(JsonArray entries, ParsedPatchDto parsed, CancellationToken cancellation)
        {
            var edits = new List<AppliedEditDto>();

            foreach (var operation in parsed.Operations)
            {
                cancellation.ThrowIfCancellationRequested();
                var entry = Find(entries, operation.Path);

                if (operation.Kind == PatchOperationKindEnum.Add)
                {
                    Vacant(entries, operation.Path, operation.Number);

                    var content = operation.AddedLines.Count == 0
                        ? ""
                        : string.Join("\n", operation.AddedLines) + "\n";

                    entries.Add(NewEntry(operation.Path, content));
                    edits.Add(new AppliedEditDto("add", operation.Path, "add " + operation.Path));

                    continue;
                }

                if (entry == null)
                    throw PatchRules.Reject("Document does not exist. Use the exact current document path.", operation.Path, operation.Number, "document-not-found");

                if (operation.Kind == PatchOperationKindEnum.Delete)
                {
                    entries.Remove(entry);
                    edits.Add(new AppliedEditDto("delete", operation.Path, "delete " + operation.Path));

                    continue;
                }

                var original = Text(entry);
                var result = TextPatcher.ApplyV4a(original, operation, cancellation);

                if (operation.MoveTo != null)
                {
                    Vacant(entries, operation.MoveTo, operation.Number);
                    entry["path"] = operation.MoveTo;
                    edits.Add(new AppliedEditDto("delete", operation.Path, "move from " + operation.Path));
                    edits.Add(new AppliedEditDto("add", operation.MoveTo, "move to " + operation.MoveTo));
                }

                if (result != original || operation.MoveTo != null)
                {
                    entry["lines"] = ContainerCodec.Lines(result);

                    if (operation.MoveTo == null)
                        edits.Add(new AppliedEditDto("modify", operation.Path, "modify " + operation.Path));
                }
            }

            return Array.AsReadOnly(edits.ToArray());
        }

        private JsonObject NewEntry(string path, string text)
        {
            var id = _identities.NewId();

            if (string.IsNullOrWhiteSpace(id))
                throw new InvalidDataException(
                    "The identity source returned an empty resource identity.");

            return new JsonObject
            {
                ["uid"] = "uid_" + id,
                ["path"] = path,
                ["mediaType"] = MediaType(path),
                ["lines"] = ContainerCodec.Lines(text)
            };
        }

        private static JsonObject? Find(JsonArray entries, string path)
            => entries.OfType<JsonObject>().FirstOrDefault(entry => entry["path"]!.GetValue<string>() == path);

        private static bool Collides(JsonArray entries, string path)
            => entries.Any(entry => entry!["path"]!.GetValue<string>().ToLowerInvariant() == path.ToLowerInvariant());

        private static void Vacant(JsonArray entries, string path, int number)
        {
            if (Collides(entries, path))
                throw PatchRules.Reject("Destination document already exists; use exact path casing and Update File for an existing document.", path, number, "path-conflict");
        }

        private static string Text(JsonObject entry)
            => string.Join("\n", entry["lines"]!.AsArray().Select(line => line!.GetValue<string>()));

        private static string MediaType(string path)
        {
            switch (path.Split('.').Last().ToLowerInvariant())
            {
                case "js":
                case "mjs":
                    return "text/javascript";
                case "json":
                    return "application/json";
                case "html":
                    return "text/html";
                case "css":
                    return "text/css";
                case "md":
                    return "text/markdown";
                case "svg":
                    return "image/svg+xml";
                default:
                    return "text/plain";
            }
        }

        private sealed class WorkingDocument
        {
            internal JsonObject? Entry { get; }
            internal string Original { get; }
            internal string Content { get; set; }

            internal WorkingDocument(JsonObject? entry, string content)
            {
                Entry = entry;

                Original = content
                    ?? throw new ArgumentNullException(nameof(content));

                Content = Original;
            }
        }
    }
}
