using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using GameStudio.Core.Response;

namespace GameStudio.App
{
    // Request-scoped download discovery/cache. Candidate contents still require canonical request validation.
    /// <summary>Caches download results and retry times only for the active request.</summary>
    internal sealed class DiffLinkReader
    {
        private sealed record DownloadCacheEntryDto(string? Json, string? Failure, DateTimeOffset NextAttempt, bool Unmarked = false,
            FailureReportDto? Report = null, IgnoredDiffDownloadDto? IgnoredReport = null);
        private readonly Dictionary<Uri, DownloadCacheEntryDto> _entries = new();
        private readonly TimeProvider _clock;
        private string? _id;
        private int _version;

        public DiffLinkReader() : this(TimeProvider.System)
        {
        }

        internal DiffLinkReader(TimeProvider clock)
        {
            _clock = clock
                ?? throw new ArgumentNullException(nameof(clock));
        }

        public void Begin(string id)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(id);
            _id = id;
            _version++;
            _entries.Clear();
        }

        public void Stop(string id)
        {
            if (_id == id)
            {
                _id = null;
                _version++;
                _entries.Clear();
            }
        }

        public async Task<DiffLinkReadDto> ReadAsync(string id, Uri page, IReadOnlyList<DiffDownloadLinkDto> links,
            IDiffDownloadSource source, CancellationToken cancellation)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(id);
            ArgumentNullException.ThrowIfNull(page);
            ArgumentNullException.ThrowIfNull(links);
            ArgumentNullException.ThrowIfNull(source);
            if (_id != id)
                throw new InvalidOperationException("The download watch belongs to another request.");

            var version = _version;

            var targets = links.Where(link => link.Href.Length is > 0 and <= 32768 && link.Name.Length <= 1024 && link.Text.Length <= 1024)
                .OrderByDescending(link => MatchesId(id, link)).Select(link => Resolve(id, page, link)).Where(uri => uri != null).Cast<Uri>().Distinct().Take(17).ToArray();

            if (targets.Length > 16)
                throw new InvalidDataException("Too many matching diff download links.");

            foreach (var old in _entries.Keys.Where(target => targets.Contains(target) == false).ToArray())
                _entries.Remove(old);
            var attempts = 0;
            foreach (var target in targets)
            {
                cancellation.ThrowIfCancellationRequested();
                if (_entries.TryGetValue(target, out var existing) && existing.NextAttempt > _clock.GetUtcNow())
                    continue;
                if (attempts >= 2)
                    break;
                attempts++;
                DownloadCacheEntryDto next;

                try
                {
                    var response = await source.ReadDiffDownloadAsync(target, cancellation);
                    var text = response.Text.TrimStart('\uFEFF');
                    if (text.Length > 2097152 || text.Length + _entries.Where(pair => pair.Key != target).Sum(pair => (long)(pair.Value.Json?.Length
                            ?? 0)) > 4194304)
                        throw new InvalidDataException("Diff download exceeds the response limit.");
                    var bodies = await Task.Run(() => PatchResponse.Marked(PatchResponse.Normalize(text), id), cancellation);
                    if (bodies.Count > 16)
                        throw new InvalidDataException(
                            "Too many marked responses in one download.");

                    var ignored = bodies.Count == 0
                        ? await Task.Run(() => new IgnoredDiffDownloadDto(id, target, response), cancellation)
                        : null;

                    next = bodies.Count == 0
                        ? new DownloadCacheEntryDto(null, null, _clock.GetUtcNow().AddSeconds(15), true, IgnoredReport: ignored)
                        : new DownloadCacheEntryDto(text, null, _clock.GetUtcNow().AddSeconds(30));
                }
                catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception error)
                {
                    var cause = error is DownloadFailureException && error.InnerException != null
                        ? error.InnerException
                        : error;

                    var category = cause switch
                    {
                        OperationCanceledException or TimeoutException => "timeout",
                        HttpRequestException => "http-error",
                        InvalidDataException => "invalid-download",
                        _ => "unavailable"
                    };

                    var report = await FailureReportDto.CaptureAsync(category, error, target);
                    next = new DownloadCacheEntryDto(null, category, _clock.GetUtcNow().AddSeconds(15), Report: report);
                }
                cancellation.ThrowIfCancellationRequested();
                if (_version != version || _id != id)
                    throw new InvalidOperationException("The download watch changed.");
                _entries[target] = next;
            }
            var values = targets.Where(_entries.ContainsKey).Select(target => _entries[target]).ToArray();

            return new DiffLinkReadDto(values.Select(item => item.Json).OfType<string>(), targets.Length,
                attempts, values.Count(item => item.Failure != null), targets.Any(target => _entries.TryGetValue(target, out var entry) == false || entry.NextAttempt <= _clock.GetUtcNow()),
                values.FirstOrDefault(item => item.Failure != null)?.Failure, values.Count(item => item.Unmarked), values.Select(item => item.Report).OfType<FailureReportDto>(),
                values.Select(item => item.IgnoredReport).OfType<IgnoredDiffDownloadDto>());
        }

        private static string Decode(string value)
        {
            for (var pass = 0; pass < 3; pass++)
            {
                var decoded = Uri.UnescapeDataString(value.Replace("+", " ", StringComparison.Ordinal));
                if (decoded == value)
                    break;
                value = decoded;
            }

            return value;
        }

        private static bool MatchesId(string id, DiffDownloadLinkDto link)
        {
            var pattern = @"(?<![\w.\-])" + Regex.Escape(id) + @"(?:\.patch)?(?![\w.\-])";

            return Regex.IsMatch(Decode(link.Href) + " " + Decode(link.Name) + " " + Decode(link.Text), pattern,
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        }

        // Query values are transport data: decode each wrapper layer once, never a signed target's own query.
        private static Uri UnwrapPatchTarget(Uri source, string id)
        {
            var current = source;
            for (var depth = 0; depth < 3; depth++)
            {
                // An actual patch URL may legitimately have URL-valued signature/application parameters.
                if (current.AbsolutePath.EndsWith(".patch", StringComparison.OrdinalIgnoreCase))
                    return source;

                Uri? embedded = null;
                foreach (var pair in current.Query.TrimStart('?').Split('&'))
                {
                    var equals = pair.IndexOf('=');
                    if (equals < 0)
                        continue;
                    var value = Uri.UnescapeDataString(pair[(equals + 1)..]);
                    if (Uri.TryCreate(value, UriKind.Absolute, out var candidate) == false)
                        continue;
                    if (embedded != null || candidate.Scheme is not ("http" or "https")
                        || candidate.UserInfo.Length != 0 || value.Any(char.IsControl))
                        return source;
                    embedded = candidate;
                }
                if (embedded == null || embedded == current)
                    return source;
                var filename = Uri.UnescapeDataString(embedded.AbsolutePath.Split('/').Last());
                if (filename.Equals(id + ".patch", StringComparison.OrdinalIgnoreCase))
                    return embedded;
                current = embedded;
            }

            return source;
        }

        private static Uri? Resolve(string id, Uri page, DiffDownloadLinkDto link)
        {
            if (link.Href.Length is 0 or > 32768 || link.Name.Length > 1024 || link.Text.Length > 1024)
                return null;

            var label = Decode(link.Href) + " " + Decode(link.Name) + " " + Decode(link.Text);
            var downloadable = link.Download || Regex.IsMatch(label, @"\.patch(?:$|[?&#\s""'<>])|\bdownload\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

            if ((MatchesId(id, link) == false && downloadable == false)
                || Uri.TryCreate(page, link.Href, out var target) == false || target.UserInfo.Length != 0)
                return null;
            if (target.Scheme is "http" or "https")
                return new UriBuilder(UnwrapPatchTarget(target, id)) { Fragment = "" }.Uri;
            if (target.Scheme == "blob" && Uri.TryCreate(target.AbsoluteUri[5..], UriKind.Absolute, out var origin)
                && origin.GetLeftPart(UriPartial.Authority).Equals(page.GetLeftPart(UriPartial.Authority), StringComparison.OrdinalIgnoreCase))
                return target;
            if (target.Scheme == "data" && (target.OriginalString.StartsWith("data:application/json", StringComparison.OrdinalIgnoreCase)
                || target.OriginalString.StartsWith("data:text/plain", StringComparison.OrdinalIgnoreCase)
                || target.OriginalString.StartsWith("data:text/x-patch", StringComparison.OrdinalIgnoreCase)
                || target.OriginalString.StartsWith("data:text/x-diff", StringComparison.OrdinalIgnoreCase)
                || target.OriginalString.StartsWith("data:application/octet-stream", StringComparison.OrdinalIgnoreCase)))
                return target;

            return null;
        }
    }
}
