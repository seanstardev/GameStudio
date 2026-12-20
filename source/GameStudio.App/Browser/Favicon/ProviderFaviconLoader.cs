using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace GameStudio.App
{
    /// <summary>Fetches provider icons for display in Studio.</summary>
    internal static class ProviderFaviconLoader
    {
        private const int MaximumBytes = 256 * 1024;

        public static async Task<byte[]?> DownloadAsync(HttpClient client, Uri provider, CancellationToken token, Func<byte[], bool>? accepts = null)
        {
            ArgumentNullException.ThrowIfNull(client);
            ArgumentNullException.ThrowIfNull(provider);

            var origin = new Uri(provider.GetLeftPart(UriPartial.Authority));
            var homepage = await ReadAsync(client, origin, true, token).ConfigureAwait(false);

            if (homepage != null)
            {
                var html = Encoding.UTF8.GetString(homepage);
                var links = Regex.Matches(html, "<link\\b[^>]{0,4096}>", RegexOptions.IgnoreCase);
                var attempted = 0;
                foreach (Match link in links)
                {
                    var rel = Attribute(link.Value, "rel");
                    var href = Attribute(link.Value, "href");
                    if (Regex.IsMatch(rel, "(?:^|\\s)(?:icon|apple-touch-icon)(?:\\s|$)", RegexOptions.IgnoreCase) == false
                        || Uri.TryCreate(origin, WebUtility.HtmlDecode(href), out var address) == false
                        || address.Scheme != Uri.UriSchemeHttps || address.UserInfo.Length != 0
                        || address.AbsolutePath.EndsWith(".svg", StringComparison.OrdinalIgnoreCase))
                        continue;

                    var icon = await ReadAsync(client, address, false, token).ConfigureAwait(false);
                    if (icon != null && (accepts == null || accepts(icon)))
                        return icon;

                    if (++attempted >= 4)
                        break;
                }
            }

            foreach (var path in new[]
            {
                "/favicon.ico",
                "/apple-touch-icon.png"
            })
            {
                var icon = await ReadAsync(client, new Uri(origin, path), false, token).ConfigureAwait(false);
                if (icon != null && (accepts == null || accepts(icon)))
                    return icon;
            }

            var host = Uri.EscapeDataString(origin.IdnHost);
            foreach (var service in new[]
            {
                "https://www.google.com/s2/favicons?domain=" + host + "&sz=32",
                "https://icons.duckduckgo.com/ip3/" + host + ".ico"
            })
            {
                var icon = await ReadAsync(client, new Uri(service), false, token).ConfigureAwait(false);
                if (icon != null && (accepts == null || accepts(icon)))
                    return icon;
            }

            return null;
        }

        public static Task<byte[]?> DownloadImageAsync(HttpClient client, Uri source, CancellationToken token)
        {
            ArgumentNullException.ThrowIfNull(client);
            ArgumentNullException.ThrowIfNull(source);

            return ReadAsync(client, source, false, token);
        }

        private static string Attribute(string tag, string name)
        {
            var match = Regex.Match(tag, "(?:\\s)" + name + "\\s*=\\s*(?:\"([^\"]*)\"|'([^']*)'|([^\\s>]+))", RegexOptions.IgnoreCase);

            return match.Groups[1].Value + match.Groups[2].Value + match.Groups[3].Value;
        }

        private static async Task<byte[]?> ReadAsync(HttpClient client, Uri address, bool html, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();

            var separator = address.Query.Length == 0
                ? "?"
                : "&";

            var freshAddress = new Uri(address.GetLeftPart(UriPartial.Path) + address.Query + separator + "gamestudio=" + Guid.NewGuid().ToString("N"));
            using var request = new HttpRequestMessage(HttpMethod.Get, freshAddress);
            request.Headers.CacheControl = new CacheControlHeaderValue { NoCache = true, NoStore = true };
            request.Headers.Pragma.ParseAdd("no-cache");

            try
            {
                using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
                var media = response.Content.Headers.ContentType?.MediaType;
                if (response.IsSuccessStatusCode == false || (html == false && media?.StartsWith("text/", StringComparison.OrdinalIgnoreCase) == true))
                    return null;

                var maximum = html
                    ? 512 * 1024
                    : MaximumBytes;

                if (html == false && response.Content.Headers.ContentLength > maximum)
                    return null;

                await using var stream = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
                using var output = new MemoryStream();
                var buffer = new byte[8192];
                int read;
                while ((read = await stream.ReadAsync(buffer, token).ConfigureAwait(false)) > 0)
                {
                    if (output.Length + read > maximum)
                    {
                        if (html == false)
                            return null;

                        break;
                    }

                    output.Write(buffer, 0, read);
                }

                return output.Length > 0
                    ? output.ToArray()
                    : null;
            }
            catch (Exception error) when (error is HttpRequestException or IOException or TaskCanceledException)
            {
                token.ThrowIfCancellationRequested();

                return null;
            }
        }
    }
}
