using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using GameStudio.Core.Response;

namespace GameStudio.App
{
    internal static class DownloadRedirectTests
    {
        public static async Task RunAsync()
        {
            var source = new Uri("https://first.example/folder/start");

            var destinations = new[]
            {
                "<html><script nonce='fixture'>document.location.replace(\"https://cdn.example/file.patch?sig=a%2Bb\");</script></html>",
                "<html><script>window.location.assign('https://cdn.example/file.patch?sig=a%2Bb')</script></html>",
                "<html><script>location.href = 'https://cdn.example/file.patch?sig=a%2Bb';</script></html>",
                "<html><script>window.location = \"https:\\/\\/cdn.example/file.patch?sig=a%2Bb\";</script></html>",
                "<html><meta http-equiv='refresh' content='0; url=https://cdn.example/file.patch?sig=a%2Bb'></html>"
            };

            foreach (var html in destinations)
                Check(DownloadRedirectReader.Find(source, html)?.AbsoluteUri == "https://cdn.example/file.patch?sig=a%2Bb",
                    "Generic literal script/HTML redirects preserve the signed target without provider-specific rules");
            Check(DownloadRedirectReader.Find(source, "<html><script>location.replace('../file.patch?x=1\\u0026y=2')</script></html>")?.AbsoluteUri
                == "https://first.example/file.patch?x=1&y=2", "Relative targets and literal Unicode escapes follow browser URL semantics");
            Check(DownloadRedirectReader.Find(source, "<head><meta HTTP-EQUIV=refresh content='0; URL=/file.patch?x=1&amp;y=2'></head>")?.Query == "?x=1&y=2",
                "HTML attribute entities are decoded without decoding signed URL values");

            var unsupported = new[]
            {
                "<html><script>if (signedIn) location.replace('/file.patch');</script></html>",
                "<html><script>location.replace(prefix + '/file.patch');</script></html>",
                "<html><script>fetch('/side-effect');location.replace('/file.patch');</script></html>",
                "<html><script src='other.js'>location.replace('/file.patch');</script></html>",
                "<html><script>location.replace('/first');</script><script>location.replace('/second');</script></html>",
                "<html><!--<script>location.replace('/file.patch');</script>--></html>",
                "<html><template><script>location.replace('/file.patch');</script></template></html>",
                "<html><base href='https://elsewhere.example/'><script>location.replace('file.patch');</script></html>",
                "<html><script>LOCATION.replace('/file.patch');</script></html>",
                "<html><script>location.replace('javascript:alert(1)');</script></html>",
                "<html><script>location.replace('file:///C:/private');</script></html>",
                "<html><script>location.replace('https://name:password@cdn.example/file.patch');</script></html>",
                "<html><script>location.replace('https://cdn.example/\\u000afile.patch');</script></html>",
                "<html><meta http-equiv=refresh content='5; url=/later'></html>",
                "<html><meta http-equiv=refresh content='0; url=/one'><meta http-equiv=refresh content='0; url=/two'></html>",
                "GAMESTUDIO_DIFF_BEGIN:fixture\n<html><script>location.replace('/file.patch');</script></html>"
            };

            foreach (var html in unsupported)
                Check(DownloadRedirectReader.Find(source, html) == null,
                    "Conditional, executable, ambiguous, inert or unsafe redirect content is never evaluated or followed");

            var handler = new Handler();
            using var http = new HttpClient(handler);
            using var client = new DiffDownloadClient(http);
            var scopedHosts = new List<string>();

            var body = await client.DownloadAsync(new Uri("https://first.example/start"), "Fixture", (uri, _) =>
            {
                scopedHosts.Add(uri.Host);

                return Task.FromResult("auth=" + uri.Host);
            }, CancellationToken.None);

            Check(body == Handler.Patch && PatchResponse.Marked(body, "diff-fixture").Count == 1
                && PatchResponse.Marked(body, "diff-other").Count == 0,
                "A mixed script/meta/HTTP/header chain returns unchanged marked bytes and preserves exact binding checks");
            Check(scopedHosts.SequenceEqual(new[] { "first.example", "second.example", "second.example", "third.example", "third.example" })
                && handler.Cookies.SequenceEqual(scopedHosts.Select(host => "auth=" + host)),
                "Every redirect re-requests target-scoped cookies and never forwards the previous host's header");

            try
            {
                await client.DownloadAsync(new Uri("https://first.example/loop"), "", (_, _) => Task.FromResult(""), CancellationToken.None);
                throw new Exception("Redirect loop was accepted.");
            }
            catch (DownloadFailureException error) when (error.InnerException is InvalidDataException)
            {
                Console.WriteLine("PASS HTML redirect loops share the existing five-redirect allowance");
            }

            try
            {
                await client.DownloadAsync(new Uri("https://first.example/big-redirect"), "", (_, _) => Task.FromResult(""), CancellationToken.None);
                throw new Exception("Oversized redirect chain was accepted.");
            }
            catch (DownloadFailureException error) when (error.InnerException is InvalidDataException)
            {
                Console.WriteLine("PASS Redirect pages and final bytes share one 2 MiB streamed download allowance");
            }

            using var canceled = new CancellationTokenSource();
            canceled.Cancel();
            var count = handler.Cookies.Count;

            try
            {
                await client.DownloadAsync(source, "", (_, _) => Task.FromResult(""), canceled.Token);
                throw new Exception("Canceled download was accepted.");
            }
            catch (OperationCanceledException)
            {
                Check(handler.Cookies.Count == count, "Cancellation stops redirect acquisition before another HTTP request");
            }
        }

        private static void Check(bool condition, string message)
        {
            if (condition == false)
                throw new InvalidOperationException(message);

            Console.WriteLine("PASS " + message);
        }

        private sealed class Handler : HttpMessageHandler
        {
            public const string Patch = "GAMESTUDIO_DIFF_BEGIN:diff-fixture\n*** Begin Patch\n*** Add File: x.js\n+one\n*** End Patch\nGAMESTUDIO_DIFF_END:diff-fixture\n";
            public List<string> Cookies { get; } = new();

            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                cancellationToken.ThrowIfCancellationRequested();
                Cookies.Add(request.Headers.TryGetValues("Cookie", out var cookies)
                    ? string.Join(";", cookies)
                    : "");
                var target = request.RequestUri!;
                var response = new HttpResponseMessage(HttpStatusCode.OK);
                if (target.AbsolutePath == "/start")
                    response.Content = new StringContent("<html><script>document.location.replace('https://second.example/meta');</script></html>");
                else if (target.AbsolutePath == "/meta")
                    response.Content = new StringContent("<html><meta http-equiv=refresh content='0; url=/http'></html>");
                else if (target.AbsolutePath == "/http")
                {
                    response.StatusCode = HttpStatusCode.Found;
                    response.Headers.Location = new Uri("https://third.example/header");
                }
                else if (target.AbsolutePath == "/header")
                {
                    response.Headers.TryAddWithoutValidation("Refresh", "0; url=/patch");
                    response.Content = new StringContent("");
                }
                else if (target.AbsolutePath == "/big-redirect")
                    response.Content = new StringContent("<html>" + new string(' ', 1100000) + "<script>location.replace('/big-result')</script></html>");
                else if (target.AbsolutePath == "/big-result")
                    response.Content = new StringContent(new string('x', 1100000));
                else if (target.AbsolutePath == "/loop")
                    response.Content = new StringContent("<html><script>location.replace('/loop')</script></html>");
                else
                    response.Content = new StringContent(Patch);

                return Task.FromResult(response);
            }
        }
    }
}
