using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace GameStudio.App
{
    internal static class DiffLinkTests
    {
        public static async Task RunAsync()
        {
            const string id = "diff-20261126-010000-links";
            var page = new Uri("https://agent.example/chat/current");
            var source = new Source();
            var clock = new Clock();
            var reader = new DiffLinkReader(clock);
            reader.Begin(id);

            var links = new[]
            {
                new DiffDownloadLinkDto("/files/DIFF-20261126-010000-LINKS.PATCH?signature=a%2Bb", "", ""),
                new DiffDownloadLinkDto("/files/%2564iff-20261126-010000-links%252Epatch", "", ""),
                new DiffDownloadLinkDto("https://assets.example/download?filename=diff-20261126-010000-links.patch&token=private", "", "")
            };

            var first = await reader.ReadAsync(id, page, links, source, CancellationToken.None);
            Check(first.Pending && first.Attempts == 2, "Link downloads use a bounded per-poll work budget");
            var next = await reader.ReadAsync(id, page, links, source, CancellationToken.None);
            Check(next.Pending == false && next.Candidates.Count == 3 && source.Uris.Count == 3,
                "Case-insensitive, repeatedly encoded and query-filename links join the candidate set");
            Check(source.Uris[0].Query.Contains("a%2Bb", StringComparison.Ordinal), "Matching does not decode or alter signed transport query values");
            await reader.ReadAsync(id, page, links, source, CancellationToken.None);
            Check(source.Uris.Count == 3, "Unchanged links use the bounded request cache rather than downloading each scan");

            clock.Advance(TimeSpan.FromSeconds(31));
            Check((await reader.ReadAsync(id, page, links, source, CancellationToken.None)).Pending,
                "Expired downloads wait until all available copies have been refreshed");
            var refreshed = await reader.ReadAsync(id, page, links, source, CancellationToken.None);
            Check(refreshed.Pending == false && source.Uris.Count == 6, "Same-URL corrected artifacts are fetched again after the cache interval");

            reader.Stop(id);
            reader.Begin(id);
            var wrappedTarget = "https://cdn.example/files/" + id + ".patch?sig=a%2Bb&expires=123";
            var wrapper = "https://redirect.example/out?anything=" + Uri.EscapeDataString(wrappedTarget) + "&tracking=opaque";

            var wrapped = await reader.ReadAsync(id, page,
                new[] { new DiffDownloadLinkDto(wrapper, "", id + ".patch") }, source, CancellationToken.None);

            Check(wrapped.Candidates.Count == 1 && source.Uris.Last().AbsoluteUri == wrappedTarget,
                "Generic URL wrappers expose an exact-request patch without fetching an intermediate login page");
            var nested = "https://other.example/go?destination=" + Uri.EscapeDataString(wrapper);
            await reader.ReadAsync(id, page, new[] { new DiffDownloadLinkDto(nested, "", id + ".patch") }, source, CancellationToken.None);
            Check(source.Uris.Last().AbsoluteUri == wrappedTarget,
                "Nested wrappers are bounded and preserve signed plus and ampersand bytes");
            foreach (var suffix in new[]
            {
                "&second=" + Uri.EscapeDataString("https://other.example/another.patch"),
                "&second=" + Uri.EscapeDataString("javascript:alert(1)")
            })
            {
                var ambiguous = wrapper + suffix;
                await reader.ReadAsync(id, page,
                    new[] { new DiffDownloadLinkDto(ambiguous, "", id + ".patch") }, source, CancellationToken.None);
                Check(source.Uris.Last().Host == "redirect.example",
                    "Ambiguous or unsafe embedded destinations retain the original wrapper");
            }
            foreach (var unsafeTarget in new[]
            {
                "https://user:secret@cdn.example/" + id + ".patch",
                "file:///private/" + id + ".patch",
                "https://cdn.example/\n" + id + ".patch"
            })
            {
                var unsafeWrapper = "https://redirect.example/out?target=" + Uri.EscapeDataString(unsafeTarget);
                await reader.ReadAsync(id, page,
                    new[] { new DiffDownloadLinkDto(unsafeWrapper, "", id + ".patch") }, source, CancellationToken.None);
                Check(source.Uris.Last().Host == "redirect.example",
                    "Credentials, local files and control characters cannot become embedded download targets");
            }

            var wrong = "https://redirect.example/out?target=" + Uri.EscapeDataString("https://cdn.example/diff-other.patch");
            await reader.ReadAsync(id, page, new[] { new DiffDownloadLinkDto(wrong, "", id + ".patch") }, source, CancellationToken.None);
            Check(source.Uris.Last().Host == "redirect.example", "A mismatched embedded patch filename grants no unwrap authority");
            var direct = wrappedTarget + "&reference=" + Uri.EscapeDataString("https://other.example/" + id + ".patch");
            await reader.ReadAsync(id, page, new[] { new DiffDownloadLinkDto(direct, "", id + ".patch") }, source, CancellationToken.None);
            Check(source.Uris.Last().AbsoluteUri == direct, "A direct patch URL's own query is never interpreted as a wrapper");

            var unsafeLinks = new[]
            {
                new DiffDownloadLinkDto("file:///C:/" + id + ".patch", "", ""),
                new DiffDownloadLinkDto("javascript:alert('" + id + ".patch')", "", ""),
                new DiffDownloadLinkDto("https://user:password@assets.example/" + id + ".patch", "", ""),
                new DiffDownloadLinkDto("/files/" + id + ".patch.exe", "", ""),
                new DiffDownloadLinkDto("blob:https://other.example/123", id + ".patch", "")
            };

            Check((await reader.ReadAsync(id, page, unsafeLinks, source, CancellationToken.None)).Links == 0,
                "Unsupported schemes, embedded credentials, foreign blobs and executable suffixes are excluded");
            var blob = new[] { new DiffDownloadLinkDto("blob:https://agent.example/123", id.ToUpperInvariant() + ".PATCH", "") };
            Check((await reader.ReadAsync(id, page, blob, source, CancellationToken.None)).Candidates.Count == 1,
                "A matching download attribute identifies a page-owned blob");
            reader.Stop(id);
            reader.Begin(id);

            var generic = new[]
            {
                new DiffDownloadLinkDto("/files/artifact%252EPATCH?signature=a%2Bb", "", "Artifact"),
                new DiffDownloadLinkDto("blob:https://agent.example/opaque", "", "File", true),
                new DiffDownloadLinkDto("/opaque/file", "", "Download file"),
                new DiffDownloadLinkDto("/home", "", "Home")
            };

            var fallback = await reader.ReadAsync(id, page, generic, source, CancellationToken.None);
            Check(fallback.Links == 3 && fallback.Attempts == 2, "Generic patch and explicitly downloadable artifacts are bounded candidates without filename authority");
            Check((await reader.ReadAsync(id, page, generic, source, CancellationToken.None)).Candidates.Count == 3,
                "Generic artifact bodies are returned for the existing canonical patch checks");
            reader.Stop(id);
            reader.Begin(id);
            var failed = new Source { Fail = true };
            var unavailable = await reader.ReadAsync(id, page, links[..1], failed, CancellationToken.None);
            Check(unavailable.Failures == 1 && unavailable.Failure == "http-error", "Download failure becomes bounded metadata rather than ending the watch");
            reader.Stop(id);
            reader.Begin(id);
            using var canceled = new CancellationTokenSource();
            canceled.Cancel();

            try
            {
                await reader.ReadAsync(id, page, links, source, canceled.Token);
                throw new Exception("Canceled download continued.");
            }
            catch (OperationCanceledException)
            {
                Console.WriteLine("PASS Cancel prevents linked network work");
            }
            var delayed = new Source { Pending = new TaskCompletionSource<string>() };
            var oldRead = reader.ReadAsync(id, page, links[..1], delayed, CancellationToken.None);
            reader.Stop(id);
            reader.Begin(id);
            delayed.Pending.SetResult("old response");

            try
            {
                await oldRead;
                throw new Exception("A stopped watch published its late download.");
            }
            catch (InvalidOperationException)
            {
                Console.WriteLine("PASS Late downloads cannot publish into a restarted request cache");
            }
            using var during = new CancellationTokenSource();
            delayed.Pending = new TaskCompletionSource<string>();
            var pendingRead = reader.ReadAsync(id, page, links[..1], delayed, during.Token);
            during.Cancel();

            try
            {
                await pendingRead;
                throw new Exception("In-flight cancellation was ignored.");
            }
            catch (OperationCanceledException)
            {
                Console.WriteLine("PASS Cancellation stops in-flight download work without publishing a result");
            }
            await VerifyMarkedDownloadsAsync();

            await VerifyHttpAsync();

            await DownloadRedirectTests.RunAsync();
        }

        private static async Task VerifyMarkedDownloadsAsync()
        {
            const string id = "diff-20261126-010000-links";
            var page = new Uri("https://agent.example/chat/current");
            var link = new[] { new DiffDownloadLinkDto("/files/" + id + ".patch", "", "") };
            var clock = new Clock();
            var source = new Source();
            var reader = new DiffLinkReader(clock);

            foreach (var content in new[] { "<!DOCTYPE html><html>Login</html>", "Plain login message", "*** Begin Patch\n*** Delete File: x.js\n*** End Patch", "GAMESTUDIO_DIFF_BEGIN:" + id + "\nunfinished" })
            {
                reader.Begin(id);
                source.Text = content;
                var result = await reader.ReadAsync(id, page, link, source, CancellationToken.None);
                Check(result.Candidates.Count == 0 && result.Failures == 0 && result.Ignored == 1 && result.Failure == null,
                    "A patch filename never bypasses complete exact response markers, regardless of body type");
            }
            source.Text = null;
            clock.Advance(TimeSpan.FromSeconds(16));
            Check((await reader.ReadAsync(id, page, link, source, CancellationToken.None)).Candidates.Count == 1,
                "The same listener and link recover when a later download returns a marked patch");

            foreach (var patch in new[]
            {
                "*** Begin Patch\n*** Add File: page.html\n+<!DOCTYPE html><html>Game</html>\n*** End Patch\n",
                "page.html\n<<<<<<< SEARCH\n<html>old</html>\n=======\n<html>new</html>\n>>>>>>> REPLACE\n"
            })
            {
                reader.Begin(id);
                source.Text = "GAMESTUDIO_DIFF_BEGIN:" + id + "\n" + patch + "GAMESTUDIO_DIFF_END:" + id;
                var result = await reader.ReadAsync(id, page, link, source, CancellationToken.None);
                Check(result.Candidates.Single() == source.Text && result.Failures == 0,
                    "Both marked patch formats retain literal HTML source content unchanged");
            }
            reader.Begin(id);
            source.Text = "GAMESTUDIO_DIFF_BEGIN:other-game\nwrong\nGAMESTUDIO_DIFF_END:other-game";
            Check((await reader.ReadAsync(id, page, link, source, CancellationToken.None)).Candidates.Count == 0,
                "A matching filename cannot route a response marked for another game-agent pair");
            reader.Begin(id);
            source.Text = string.Join("\n", Enumerable.Range(0, 17).Select(index => "GAMESTUDIO_DIFF_BEGIN:" + id + "\nbody-" + index + "\nGAMESTUDIO_DIFF_END:" + id));
            var crowded = await reader.ReadAsync(id, page, link, source, CancellationToken.None);
            Check(crowded.Candidates.Count == 0 && crowded.Failures == 1, "Downloaded response extraction retains the sixteen-candidate safety limit");
            await VerifyNonblockingAsync(id, page, link);
            using var inline = JsonDocument.Parse("{\"status\":\"candidate\",\"scan\":{\"candidates\":1}}");
            var pending = new DiffLinkReadDto(Array.Empty<string>(), 1, 0, 0, true, null);
            Check(DiffReadStatusDto.FromReply(inline.RootElement, "https://agent.example", pending).Status == "candidate",
                "Logs show an available inline candidate even while a download is pending");
            using var waiting = JsonDocument.Parse("{\"status\":\"waiting\",\"scan\":{}}");
            var ready = new DiffLinkReadDto(new[] { "marked response" }, 2, 2, 0, true, null);
            Check(DiffReadStatusDto.FromReply(waiting.RootElement, "https://agent.example", ready).Status == "candidate",
                "Logs show available download candidates before all links have been fetched");
        }

        private static async Task VerifyNonblockingAsync(string id, Uri page, IReadOnlyList<DiffDownloadLinkDto> links)
        {
            using var session = new DiffDownloadSessionModel(id);
            var pendingBody = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            var source = new Source { Pending = pendingBody };
            var first = session.ReadAvailableAsync(page, 1, links, source, CancellationToken.None);
            Check(first.IsCompletedSuccessfully && (await first).Pending,
                "An unfinished download returns immediately so an inline response can be delivered");
            var second = session.ReadAvailableAsync(page, 1, links, source, CancellationToken.None);
            Check(second.IsCompletedSuccessfully && source.Uris.Count == 1, "Polling does not overlap download batches");
            pendingBody.SetResult("GAMESTUDIO_DIFF_BEGIN:" + id + "\npatch\nGAMESTUDIO_DIFF_END:" + id);
            for (var attempt = 0; attempt < 500; attempt++)
            {
                var result = await session.ReadAvailableAsync(page, 1, links, source, CancellationToken.None);
                if (result.Candidates.Count > 0)
                    break;
                await Task.Delay(10);
                if (attempt == 499)
                    throw new Exception(
                        "Completed download was not returned.");
            }
            source.Pending = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            using var other = new DiffDownloadSessionModel(id);
            await other.ReadAvailableAsync(page, 1, links, source, CancellationToken.None);
            var changed = await other.ReadAvailableAsync(page, 2, Array.Empty<DiffDownloadLinkDto>(), source, CancellationToken.None);
            Check(changed.Candidates.Count == 0 && changed.Pending == false,
                "Changing the document invalidates unfinished download work without publishing old content");
        }

        private static async Task VerifyHttpAsync()
        {
            var handler = new Handler();
            using var http = new HttpClient(handler);
            using var client = new DiffDownloadClient(http);
            var requested = new List<string>();

            var body = await client.DownloadAsync(new Uri("https://one.example/file.patch"), "FixtureAgent", (uri, _) =>
            {
                requested.Add(uri.Host);
                return Task.FromResult(uri.Host == "one.example"
                    ? "auth=one"
                    : "auth=two");
            }, CancellationToken.None);

            Check(body == "fixture-patch-body" && requested.SequenceEqual(new[] { "one.example", "two.example" }),
                "Redirects request separately scoped browser cookies and return the unmodified UTF-8 body");
            Check(handler.Cookies.SequenceEqual(new[] { "auth=one", "auth=two" }), "Redirects never forward another host's cookie header");
            handler.Oversize = true;

            try
            {
                await client.DownloadAsync(new Uri("https://two.example/large.patch"), "", (_, _) => Task.FromResult(""), CancellationToken.None);
                throw new Exception("Oversized download was accepted.");
            }
            catch (DownloadFailureException error) when (error.InnerException is InvalidDataException)
            {
                Console.WriteLine("PASS Response streaming enforces the 2 MiB expanded-body limit");
            }
        }

        private static void Check(bool condition, string message)
        {
            if (condition == false)
                throw new Exception(message);
            Console.WriteLine("PASS " + message);
        }

        private sealed class Clock : TimeProvider
        {
            private DateTimeOffset _now = DateTimeOffset.UtcNow;

            public override DateTimeOffset GetUtcNow()
                => _now;

            public void Advance(TimeSpan amount)
                => _now += amount;
        }

        private sealed class Source : IDiffDownloadSource
        {
            public List<Uri> Uris { get; } = new();
            public bool Fail { get; set; }
            public string? Text { get; set; }
            public TaskCompletionSource<string>? Pending { get; set; }

            public Task<string> DownloadDiffLinkAsync(Uri target, CancellationToken cancellation)
            {
                Uris.Add(target);
                if (Fail)
                    throw new HttpRequestException("Do not expose the signed URL.");

                if (Pending != null)
                    return Pending.Task.WaitAsync(cancellation);

                return Task.FromResult(Text
                    ?? "GAMESTUDIO_DIFF_BEGIN:diff-20261126-010000-links\nx.js\n<<<<<<< SEARCH\nold\n=======\nnew\n>>>>>>> REPLACE\nGAMESTUDIO_DIFF_END:diff-20261126-010000-links");
            }
        }

        private sealed class Handler : HttpMessageHandler
        {
            public List<string> Cookies { get; } = new();
            public bool Oversize { get; set; }

            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                Cookies.Add(request.Headers.TryGetValues("Cookie", out var values)
                    ? string.Join(";", values)
                    : "");
                if (request.RequestUri!.Host == "one.example")
                {
                    var response = new HttpResponseMessage(HttpStatusCode.Found);
                    response.Headers.Location = new Uri("https://two.example/result.patch");
                    return Task.FromResult(response);
                }

                var bytes = Oversize
                    ? new byte[2097153]
                    : Encoding.UTF8.GetBytes("fixture-patch-body");

                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(new MemoryStream(bytes)) });
            }
        }
    }
}
