using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using GameStudio.Engine;

namespace GameStudio.App
{
    /// <summary>Serves preview requests directly from a resource bundle without a socket, directory mapping or native bridge.</summary>
    internal sealed class ResourcePreviewContent : IAsyncDisposable
    {
        private const string Policy = "default-src 'none'; script-src 'self' 'unsafe-inline' 'unsafe-eval' blob:; style-src 'self' 'unsafe-inline'; "
            + "img-src 'self' data: blob:; media-src 'self' data: blob:; font-src 'self' data:; "
            + "frame-src 'self'; connect-src 'none'; form-action 'none'; base-uri 'none'; sandbox allow-scripts allow-pointer-lock";

        private readonly ResourceBundleDto? _bundle;
        private readonly byte[]? _document;
        private readonly Dictionary<string, ResourceFileDto> _files = new(StringComparer.Ordinal);
        private readonly object _gate = new();
        private readonly HashSet<PreviewBodyStream> _streams = new();
        private readonly HashSet<Task<ResourcePreviewResponseDto>> _pending = new();
        private readonly CancellationTokenSource _stop = new();
        private Task? _closing;
        public Uri Address { get; }

        public ResourcePreviewContent(ResourceBundleDto bundle)
        {
            _bundle = bundle
                ?? throw new ArgumentNullException(nameof(bundle));

            foreach (var file in bundle.Files)
            {
                if (file == null || file.Name.Length == 0 || file.Name is "." or ".."
                    || file.Name.IndexOfAny(new[] { '/', '\\', ':', '\r', '\n' }) >= 0
                    || file.MediaType.IndexOfAny(new[] { '\r', '\n' }) >= 0
                    || string.Equals(Path.GetFullPath(file.Path), Path.GetFullPath(Path.Combine(bundle.Directory, file.Name)), StringComparison.OrdinalIgnoreCase) == false)
                    throw new ArgumentException(
                        "A preview may serve only named files directly inside its bundle.", nameof(bundle));
                _files.Add(file.Name, file);
            }
            Address = new Uri("https://preview-" + Guid.NewGuid().ToString("N") + ".invalid/");
        }

        public ResourcePreviewContent(string document)
        {
            ArgumentNullException.ThrowIfNull(document);
            _document = Encoding.UTF8.GetBytes(document);
            Address = new Uri("https://checkpoint-" + Guid.NewGuid().ToString("N") + ".invalid/");
        }

        public Uri DocumentUri
            => new Uri(Address, "checkpoint");

        public Uri Preview(int index)
        {
            if (index < 0 || index >= (_bundle?.Files.Count
                ?? 0))
                throw new ArgumentOutOfRangeException(nameof(index));

            return new Uri(Address, "preview/" + index.ToString(CultureInfo.InvariantCulture));
        }

        public bool IsOrigin(string address)
            => Uri.TryCreate(address, UriKind.Absolute, out var uri) && uri.Scheme == "https"
                && uri.IsDefaultPort && uri.UserInfo.Length == 0
                && uri.GetLeftPart(UriPartial.Authority) == Address.GetLeftPart(UriPartial.Authority);

        public Task<ResourcePreviewResponseDto> ReadAsync(string address, string method, string? range, CancellationToken cancellation)
        {
            ArgumentNullException.ThrowIfNull(address);
            ArgumentNullException.ThrowIfNull(method);

            lock (_gate)
            {
                ObjectDisposedException.ThrowIf(_closing != null, this);
                var operation = Task.Run(() => Build(address, method, range, cancellation), _stop.Token);
                _pending.Add(operation);

                _ = operation.ContinueWith(completed =>
                {
                    lock (_gate)
                        _pending.Remove(completed);
                }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);

                return operation;
            }
        }

        private ResourcePreviewResponseDto Build(string address, string method, string? range, CancellationToken cancellation)
        {
            cancellation.ThrowIfCancellationRequested();
            _stop.Token.ThrowIfCancellationRequested();
            if (IsOrigin(address) == false)
                return Empty(404);
            if (method is not ("GET" or "HEAD"))
                return Empty(405, "Allow: GET, HEAD\r\n");
            var path = new Uri(address).AbsolutePath;

            if (_document != null && path == "/checkpoint")
                return Reply(new MemoryStream(method == "HEAD"
                    ? Array.Empty<byte>()
                    : _document, false),
                    200, "text/html; charset=utf-8", _document.Length);

            if (path.StartsWith("/preview/", StringComparison.Ordinal)
                && int.TryParse(path[9..], NumberStyles.None, CultureInfo.InvariantCulture, out var index)
                && index >= 0 && index < (_bundle?.Files.Count
                    ?? 0))
            {
                var bytes = Encoding.UTF8.GetBytes(Page(_bundle!.Files[index]));

                return Reply(method == "HEAD"
                    ? new MemoryStream()
                    : new MemoryStream(bytes), 200, "text/html; charset=utf-8", bytes.LongLength);
            }
            if (path.StartsWith("/files/", StringComparison.Ordinal) == false)
                return Empty(404);
            var name = Uri.UnescapeDataString(path[7..]);
            if (_files.TryGetValue(name, out var file) == false)
                return Empty(404);
            FileStream? source = Open(file);

            try
            {
                var size = source.Length;

                var selected = PreviewByteRangeDto.Read(method == "GET"
                    ? range
                    : null, size);

                if (selected.Status == 416)
                    return Empty(416, "Content-Range: bytes */" + size.ToString(CultureInfo.InvariantCulture) + "\r\n");
                var headers = "Accept-Ranges: bytes\r\n";
                if (selected.Status == 206)
                    headers += string.Create(CultureInfo.InvariantCulture, $"Content-Range: bytes {selected.Start}-{selected.Start + selected.Length - 1}/{size}\r\n");
                if (method == "HEAD" || selected.Length == 0)
                    return Reply(new MemoryStream(), selected.Status, file.MediaType, selected.Length, headers);

                var body = new PreviewBodyStream(source, selected.Start, selected.Length, Release);

                lock (_gate)
                {
                    cancellation.ThrowIfCancellationRequested();
                    ObjectDisposedException.ThrowIf(_closing != null, this);
                    _streams.Add(body);
                }
                source = null;

                return Reply(body, selected.Status, file.MediaType, selected.Length, headers);
            }
            finally
            {
                source?.Dispose();
            }
        }

        private static readonly Lazy<string> SourceViewer = new(() =>
        {
            using var stream = typeof(ResourcePreviewContent).Assembly.GetManifestResourceStream("GameStudio.ResourcePreview.html")
                ?? throw new InvalidOperationException("Missing resource source viewer.");

            using var reader = new StreamReader(stream);

            return reader.ReadToEnd().Replace("COPY_PATH", StudioIcons.Copy, StringComparison.Ordinal);
        });

        private string Source(ResourceFileDto file, string language, string visual)
        {
            using var source = Open(file);
            if (source.Length > 2097152)
                return visual.Length > 0
                    ? visual
                    : "<p>No preview for this file. Text previews are limited to 2 MiB.</p>";

            using var reader = new StreamReader(source, Encoding.UTF8, true);
            var text = WebUtility.HtmlEncode(reader.ReadToEnd()).Replace("\r", "&#13;", StringComparison.Ordinal);
            if (language.Length == 0)
                return "<pre>" + text + "</pre>";

            var modes = visual.Length == 0
                ? ""
                : "<div id=visual>" + visual + "</div>";

            return modes + "<pre id=source data-language=" + language + " hidden><code>" + text + "</code></pre>" + SourceViewer.Value;
        }

        private string Page(ResourceFileDto file)
        {
            var url = new Uri(Address, "files/" + Uri.EscapeDataString(file.Name)).AbsoluteUri;
            string content;
            if (file.MediaType == "text/html")
                content = "<iframe title=\"Resource game preview\" sandbox=\"allow-scripts allow-pointer-lock\" src=\"" + url + "\"></iframe>";
            else if (file.MediaType.StartsWith("image/", StringComparison.Ordinal))
                content = "<img alt=\"Resource preview\" src=\"" + url + "\">";
            else if (file.MediaType.StartsWith("video/", StringComparison.Ordinal))
                content = "<video controls src=\"" + url + "\"></video>";
            else if (file.MediaType.StartsWith("audio/", StringComparison.Ordinal))
                content = "<audio controls src=\"" + url + "\"></audio>";
            else
            {
                var language = Path.GetExtension(file.Name).ToLowerInvariant() switch
                {
                    ".js" or ".mjs" or ".cjs" => "js",
                    ".ts" => "ts",
                    ".cs" => "cs",
                    ".py" => "py",
                    ".css" => "css",
                    ".json" => "json",
                    ".xml" => "xml",
                    _ => ""
                };

                content = language.Length > 0 || file.MediaType.StartsWith("text/", StringComparison.Ordinal)
                    ? Source(file, language, "")
                    : "<p>No preview for this file. Archives are saved without opening their contents.</p>";
            }

            if (file.MediaType == "text/html")
                content = Source(file, "html", content);
            else if (file.MediaType == "image/svg+xml")
                content = Source(file, "svg", content);

            return "<!doctype html><html><head><meta charset=utf-8><style>"
                + "html,body{margin:0;height:100%;background:#0b121d;color:#dce7f7;font:14px Segoe UI,sans-serif}"
                + "::-webkit-scrollbar,::-webkit-scrollbar-track,::-webkit-scrollbar-track-piece,::-webkit-scrollbar-thumb,::-webkit-scrollbar-button,::-webkit-scrollbar-corner,::-webkit-resizer{cursor:default!important}"
                + "::-webkit-scrollbar{width:6px;height:6px}::-webkit-scrollbar-thumb{background:#65829c;border-radius:3px}"
                + "body{display:flex;align-items:center;justify-content:center;overflow:auto}iframe{border:0;width:100%;height:100%}"
                + "img,video{max-width:100%;max-height:100%;object-fit:contain}audio{width:90%}"
                + "pre{align-self:flex-start;white-space:pre-wrap;overflow-wrap:anywhere;margin:20px;width:100%;font:13px Consolas,monospace}p{padding:24px}"
                + "</style></head><body>" + content + "</body></html>";
        }

        private static FileStream Open(ResourceFileDto file)
        {
            for (var path = new FileInfo(file.Path).Directory; path != null; path = path.Parent)
                if ((path.Attributes & FileAttributes.ReparsePoint) != 0)
                    throw new UnauthorizedAccessException(
                        "Linked resource directories cannot be previewed.");
            if ((File.GetAttributes(file.Path) & FileAttributes.ReparsePoint) != 0)
                throw new UnauthorizedAccessException(
                    "Linked resource files cannot be previewed.");

            return new FileStream(file.Path, FileMode.Open, FileAccess.Read, FileShare.Read, 65536, FileOptions.SequentialScan);
        }

        private static ResourcePreviewResponseDto Empty(int status, string extra = "")
            => Reply(new MemoryStream(), status, "text/plain", 0, extra);

        private static ResourcePreviewResponseDto Reply(Stream body, int status, string type, long length, string extra = "")
        {
            var reason = status switch
            {
                200 => "OK", 206 => "Partial Content", 404 => "Not Found", 405 => "Method Not Allowed",
                416 => "Range Not Satisfiable", _ => "Unavailable"
            };

            return new ResourcePreviewResponseDto(body, status, reason,
                "Content-Type: " + type + "\r\nContent-Length: " + length.ToString(CultureInfo.InvariantCulture)
                + "\r\nCache-Control: no-store\r\nX-Content-Type-Options: nosniff\r\nReferrer-Policy: no-referrer\r\n"
                + "Access-Control-Allow-Origin: null\r\nContent-Security-Policy: " + Policy + "\r\n" + extra);
        }

        private void Release(PreviewBodyStream stream)
        {
            lock (_gate)
                _streams.Remove(stream);
        }

        public ValueTask DisposeAsync()
        {
            lock (_gate)
                return new ValueTask(_closing ??= Task.Run(CloseAsync));
        }

        private async Task CloseAsync()
        {
            _stop.Cancel();
            Task[] pending;

            lock (_gate)
                pending = _pending.Cast<Task>().ToArray();

            try { await Task.WhenAll(pending).ConfigureAwait(false); }
            catch (Exception) { /* Pending callers receive their own failure; dismissal still releases all bodies. */ }
            PreviewBodyStream[] streams;

            lock (_gate)
                streams = _streams.ToArray();
            foreach (var stream in streams)
                stream.Dispose();
            _stop.Dispose();
        }
    }
}
