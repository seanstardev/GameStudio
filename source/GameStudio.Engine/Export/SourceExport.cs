using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace GameStudio.Engine
{
    /// <summary>Builds the agent-facing source representation from the selected game documents.</summary>
    public static class SourceExport
    {
        public const string ReferenceUid = "scg-reference";

        public static Task<SourceExportDto> PrepareAsync(byte[] html, string reference, CancellationToken cancellation = default)
        {
            if (html == null)
                throw new ArgumentNullException(nameof(html));
            if (reference == null)
                throw new ArgumentNullException(nameof(reference));

            var owned = html.ToArray();

            return Task.Run(() => Prepare(owned, reference, cancellation), cancellation);
        }

        public static int LineCount(string text)
        {
            if (text == null)
                throw new ArgumentNullException(nameof(text));
            if (text.Length == 0)
                return 0;

            var count = text.Count(character => character == '\n');

            return text.EndsWith("\n", StringComparison.Ordinal)
                ? count
                : count + 1;
        }

        public static string Section(string path, string text, bool explicitLines = false)
        {
            if (path == null)
                throw new ArgumentNullException(nameof(path));
            if (text == null)
                throw new ArgumentNullException(nameof(text));

            return Generate(new { action = "section", path, text, explicitLines }).GetString()!;
        }

        public static JsonElement ComposeRequest(object request)
        {
            if (request == null)
                throw new ArgumentNullException(nameof(request));

            var response = ContainerCodec.Transform("request", JsonSerializer.Serialize(request), CancellationToken.None);
            var result = JsonSerializer.Deserialize<JsonElement>(response);
            if (result.TryGetProperty("error", out var error))
                throw new InvalidDataException(error.GetString());

            return result;
        }

        internal static JsonElement Generate(object request, CancellationToken cancellation = default)
        {
            if (request == null)
                throw new ArgumentNullException(nameof(request));
            cancellation.ThrowIfCancellationRequested();
            var response = ContainerCodec.Transform("source", JsonSerializer.Serialize(request), cancellation);

            return JsonSerializer.Deserialize<JsonElement>(response);
        }

        internal static object Project(IEnumerable<SourceDocumentDto> documents)
        {
            if (documents == null)
                throw new ArgumentNullException(nameof(documents));

            return documents.Select(document => new { path = document.Path, text = document.Text });
        }

        private static SourceExportDto Prepare(byte[] html, string reference, CancellationToken cancellation)
        {
            var container = ContainerCodec.Read(new UTF8Encoding(false, true).GetString(html));

            var documents = container.Resources.Where(resource => !GameApi.IsProtectedPath(resource.Path))
                .OrderBy(resource => resource.Path, StringComparer.Ordinal).Select(resource => new SourceDocumentDto(resource)).ToArray();

            var portablePaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var document in documents)
            {
                cancellation.ThrowIfCancellationRequested();
                ProjectResourcePolicy.ValidatePortablePath(document.Path);

                if (portablePaths.Add(document.Path) == false)
                    throw new InvalidDataException(
                        "Source document paths collide on a case-insensitive filesystem.");
            }

            var result = Generate(new { action = "prepare", documents = Project(documents), reference }, cancellation);

            return new SourceExportDto(ContentIdentity.Hash(html), Hash(reference), result.GetProperty("inventory").GetString()!,
                result.GetProperty("corpus").GetString()!, result.GetProperty("referenceSection").GetString()!, documents, reference);
        }

        private static string Hash(string text)
            => ContentIdentity.Hash(Encoding.UTF8.GetBytes(text));
    }
}
