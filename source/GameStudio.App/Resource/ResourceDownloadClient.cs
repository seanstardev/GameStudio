using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace GameStudio.App
{
    /// <summary>Retrieves files referenced by a resource reply.</summary>
    internal sealed class ResourceDownloadClient : IDisposable
    {
        private readonly bool _ownsClient = true;
        private readonly HttpClient _http;
        public string? MediaType { get; private set; }

        public ResourceDownloadClient(string userAgent)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(userAgent);

            _http = new HttpClient(new HttpClientHandler
            {
                AllowAutoRedirect = false, UseCookies = false,
                AutomaticDecompression = DecompressionMethods.All, MaxConnectionsPerServer = 2
            }) { Timeout = Timeout.InfiniteTimeSpan };

            _http.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", userAgent);
        }

        internal ResourceDownloadClient(HttpClient client)
        {
            _http = client
                ?? throw new ArgumentNullException(nameof(client));

            _ownsClient = false;
        }

        public async Task DownloadAsync(Uri target, string destination, long maximumBytes,
            Func<Uri, CancellationToken, Task<string>> cookies, CancellationToken cancellation)
        {
            ArgumentNullException.ThrowIfNull(target);
            ArgumentNullException.ThrowIfNull(cookies);
            ArgumentException.ThrowIfNullOrWhiteSpace(destination);
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
            deadline.CancelAfter(TimeSpan.FromMinutes(2));
            var token = deadline.Token;
            var current = target;
            long cumulative = 0;
            var responses = new List<DownloadHopDto>();
            var clock = Stopwatch.StartNew();
            var stage = "target-validation";
            var hop = 0;

            try
            {
                for (; hop <= 5; hop++)
                {
                    stage = "target-validation";
                    if (current.Scheme is not ("http" or "https") || current.UserInfo.Length != 0)
                        throw new IOException(
                            "The resource redirect is not a supported download address.");
                    using var request = new HttpRequestMessage(HttpMethod.Get, current);
                    stage = "cookies";
                    var cookie = await cookies(current, token).ConfigureAwait(false);
                    if (cookie.Length != 0)
                        request.Headers.TryAddWithoutValidation("Cookie", cookie);
                    stage = "request";
                    using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
                    responses.Add(new DownloadHopDto(current, hop, response, cookie.Length != 0, clock.ElapsedMilliseconds));
                    stage = "http-status";
                    var code = (int)response.StatusCode;
                    if (code is 301 or 302 or 303 or 307 or 308)
                    {
                        var location = response.Headers.Location
                            ?? throw new IOException(
                                "The resource download redirect has no destination.");

                        current = location.IsAbsoluteUri
                            ? location
                            : new Uri(current, location);

                        continue;
                    }
                    if (response.IsSuccessStatusCode == false)
                    {
                        stage = "http-status";
                        var failure = await DownloadHttpFailure.ReadAsync(response, token).ConfigureAwait(false);
                        cumulative += (int)failure.Data["responseBodyReadBytes"]!;
                        cancellation.ThrowIfCancellationRequested();

                        throw failure;
                    }
                    if (response.Content.Headers.ContentLength > maximumBytes)
                        throw new IOException(
                            "The resource file exceeds its remaining download limit.");
                    stage = "body-read-or-staging-write";
                    using var input = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
                    using (var output = new FileStream(destination, FileMode.CreateNew, FileAccess.Write, FileShare.None, 65536, true))
                    {
                        var buffer = new byte[65536];
                        int count;
                        while ((count = await input.ReadAsync(buffer, token).ConfigureAwait(false)) > 0)
                        {
                            cumulative += count;
                            if (cumulative > maximumBytes)
                                throw new IOException(
                                    "The resource file exceeds its remaining download limit.");
                            await output.WriteAsync(buffer.AsMemory(0, count), token).ConfigureAwait(false);
                        }
                    }
                    var media = response.Content.Headers.ContentType?.MediaType;
                    MediaType = media;
                    if (media is "text/html" or "application/xhtml+xml" && new FileInfo(destination).Length <= 65536)
                    {
                        var text = await File.ReadAllTextAsync(destination, token).ConfigureAwait(false);
                        var redirected = DownloadRedirectReader.Find(current, text);
                        if (redirected != null)
                        {
                            File.Delete(destination);
                            current = redirected;

                            continue;
                        }
                    }

                    return;
                }
                stage = "redirect-limit";

                throw new IOException(
                    "The resource download exceeded five redirects.");
            }
            catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception error)
            {
                throw new DownloadFailureException(error, current, stage, hop, cumulative, responses, clock.ElapsedMilliseconds);
            }
        }

        public void Dispose()
        {
            if (_ownsClient)
                _http.Dispose();
        }
    }
}
