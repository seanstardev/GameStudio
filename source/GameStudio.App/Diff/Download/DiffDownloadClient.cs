using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace GameStudio.App
{
    // Browser cookies are requested separately for each target; redirects never forward a Cookie header.
    /// <summary>Fetches linked patch content for validation by the request owner.</summary>
    internal sealed class DiffDownloadClient : IDisposable
    {
        private HttpClient? _http;
        private readonly bool _ownsClient = true;
        private bool _disposed;

        public DiffDownloadClient()
        {
        }

        internal DiffDownloadClient(HttpClient client)
        {
            _http = client
                ?? throw new ArgumentNullException(nameof(client));

            _ownsClient = false;
        }

        public async Task<string> DownloadAsync(Uri target, string userAgent,
            Func<Uri, CancellationToken, Task<string>> cookies, CancellationToken cancellation)
            => (await ReadAsync(target, userAgent, cookies, cancellation)).Text;

        public async Task<DiffDownloadResultDto> ReadAsync(Uri target, string userAgent,
            Func<Uri, CancellationToken, Task<string>> cookies, CancellationToken cancellation)
        {
            ArgumentNullException.ThrowIfNull(target);
            ObjectDisposedException.ThrowIf(_disposed, this);
            ArgumentNullException.ThrowIfNull(userAgent);
            ArgumentNullException.ThrowIfNull(cookies);

            _http ??= new HttpClient(new HttpClientHandler
            {
                AllowAutoRedirect = false, UseCookies = false,
                AutomaticDecompression = DecompressionMethods.All, MaxResponseHeadersLength = 32
            }) { Timeout = Timeout.InfiniteTimeSpan };

            using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
            lifetime.CancelAfter(TimeSpan.FromSeconds(20));
            var token = lifetime.Token;
            long receivedBytes = 0;
            var responses = new List<DownloadHopDto>();
            var clock = Stopwatch.StartNew();
            var stage = "target-validation";
            var redirect = 0;

            try
            {
                for (; redirect <= 5; redirect++)
                {
                    stage = "target-validation";
                    token.ThrowIfCancellationRequested();
                    if (target.Scheme is not ("http" or "https") || target.UserInfo.Length != 0)
                        throw new InvalidDataException(
                            "Unsupported download target.");

                    using var request = new HttpRequestMessage(HttpMethod.Get, target);
                    stage = "cookies";
                    var cookie = await cookies(target, token);
                    if (cookie.Length != 0)
                        request.Headers.Add("Cookie", cookie);
                    if (userAgent.Length != 0)
                        request.Headers.Add("User-Agent", userAgent);
                    request.Headers.Accept.ParseAdd("text/x-diff, text/x-patch, text/plain, application/octet-stream, */*");
                    stage = "request";
                    using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token);
                    responses.Add(new DownloadHopDto(target, redirect, response, cookie.Length != 0, clock.ElapsedMilliseconds));
                    stage = "http-status";
                    if ((int)response.StatusCode is >= 300 and < 400 && response.Headers.Location is { } location)
                    {
                        target = new Uri(target, location);
                        continue;
                    }
                    if (response.IsSuccessStatusCode == false)
                    {
                        stage = "http-status";
                        var failure = await DownloadHttpFailure.ReadAsync(response, token).ConfigureAwait(false);
                        receivedBytes += (int)failure.Data["responseBodyReadBytes"]!;
                        cancellation.ThrowIfCancellationRequested();

                        throw failure;
                    }
                    if (response.Content.Headers.ContentLength > 2097152)
                        throw new InvalidDataException(
                            "Diff download exceeds 2 MiB.");

                    stage = "body-read";
                    using var stream = await response.Content.ReadAsStreamAsync(token);
                    using var bytes = new MemoryStream();
                    var buffer = new byte[32768];
                    int count;
                    while ((count = await stream.ReadAsync(buffer, token)) != 0)
                    {
                        receivedBytes += count;
                        if (receivedBytes > 2097152)
                            throw new InvalidDataException(
                                "Diff download exceeds 2 MiB.");
                        bytes.Write(buffer, 0, count);
                    }
                    stage = "utf8-decode";
                    var text = await Task.Run(() => new UTF8Encoding(false, true).GetString(bytes.ToArray()), token);

                    var refreshValues = response.Headers.TryGetValues("Refresh", out var values)
                        ? values.Take(2).ToArray()
                        : Array.Empty<string>();

                    var refresh = refreshValues.Length == 1
                        ? refreshValues[0]
                        : null;

                    stage = "redirect-inspection";
                    var destination = await Task.Run(() => DownloadRedirectReader.Find(target, text, refresh), token);

                    if (destination == null)
                        return new DiffDownloadResultDto(target, text, (int)response.StatusCode,
                            response.Content.Headers.ContentType?.MediaType, bytes.Length, responses);
                    target = destination;
                }
                stage = "redirect-limit";

                throw new InvalidDataException(
                    "Too many diff download redirects.");
            }
            catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception error)
            {
                throw new DownloadFailureException(error, target, stage, redirect, receivedBytes, responses, clock.ElapsedMilliseconds);
            }
        }

        public void Dispose()
        {
            _disposed = true;
            if (_ownsClient)
                _http?.Dispose();
        }
    }
}
