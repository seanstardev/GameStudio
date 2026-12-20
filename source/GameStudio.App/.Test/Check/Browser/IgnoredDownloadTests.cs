using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace GameStudio.App
{
    internal static class IgnoredDownloadTests
    {
        public static async Task RunAsync(string root)
        {
            const string id = "diff-ignored-fixture";
            var target = new Uri("https://agent.example/download/file.patch?token=private-query#private-fragment");
            var html = "<!doctype html><html><head><script>secret='private-script'</script></head><body data-secret='private-attribute'>private-page-text</body></html>";
            var source = new Source { Result = new DiffDownloadResultDto(target, html, 200, "text/html", Encoding.UTF8.GetByteCount(html)) };
            var reader = new DiffLinkReader();
            reader.Begin(id);
            var links = new[] { new DiffDownloadLinkDto(target.AbsoluteUri, "", id + ".patch") };
            var read = await reader.ReadAsync(id, target, links, source, CancellationToken.None);
            var evidence = read.IgnoredReports.Single();

            Check(read.Candidates.Count == 0 && read.Failures == 0 && read.Ignored == 1,
                "Ignored downloads remain acquisition diagnostics rather than patch failures or candidates");
            Check(evidence.LooksLikeHtml && evidence.Reason == "html-without-matching-envelope" && evidence.Status == 200
                && evidence.ContentType == "text/html" && evidence.BodyBytes == Encoding.UTF8.GetByteCount(html),
                "Ignored HTML retains its actual successful HTTP status, content type and byte count");
            Check(evidence.Preview.Contains("<html>") && evidence.Preview.Contains("<body>")
                && JsonSerializer.Serialize(evidence).Contains("private-", StringComparison.Ordinal) == false,
                "HTML evidence contains tag names without page text, attributes, script values or signed URLs");
            Check(evidence.Sha256 == Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(html))).ToLowerInvariant()
                && evidence.Characters == html.Length && evidence.Utf8Bytes == Encoding.UTF8.GetByteCount(html),
                "Body identity and original text sizes remain independently checkable without a full dump");
            var cached = await reader.ReadAsync(id, target, links, source, CancellationToken.None);

            Check(source.Reads == 1 && cached.IgnoredReports.Single().Id == evidence.Id,
                "Repeated page reads reuse ignored evidence without downloading or manufacturing new records");

            foreach (var item in new[]
            {
                ("no markers", "missing-both-markers", false, false),
                ("GAMESTUDIO_DIFF_BEGIN:" + id + "\nunfinished", "missing-end-marker", true, false),
                ("GAMESTUDIO_DIFF_END:" + id, "missing-begin-marker", false, true),
                ("GAMESTUDIO_DIFF_BEGIN:" + id + "\n\nGAMESTUDIO_DIFF_END:" + id, "no-complete-nonempty-envelope", true, true),
                ("GAMESTUDIO_DIFF_END:" + id + "\nGAMESTUDIO_DIFF_BEGIN:" + id, "no-complete-nonempty-envelope", true, true)
            })
            {
                var diagnostic = new IgnoredDiffDownloadDto(id, target, new DiffDownloadResultDto(target, item.Item1));
                Check(diagnostic.Reason == item.Item2 && diagnostic.MatchingBegin == item.Item3 && diagnostic.MatchingEnd == item.Item4,
                    "Marker evidence distinguishes absence, incompleteness, empty bodies and incorrect ordering");
            }

            var other = new IgnoredDiffDownloadDto(id, target,
                new DiffDownloadResultDto(target, "GAMESTUDIO_DIFF_BEGIN:other\ntext\nGAMESTUDIO_DIFF_END:other"));

            Check(other.OtherBindingMarkers && other.MatchingBegin == false && other.MatchingEnd == false,
                "Another binding's envelope is identified without granting it authority");

            var plain = new IgnoredDiffDownloadDto(id, target, new DiffDownloadResultDto(target,
                "token=private-token\n{\"authorization\":\"Bearer private-auth\"}\nhttps://example.invalid/file?signature=private-signed\n" + new string('x', 2000)));

            Check(plain.Preview.Length <= 512 && plain.PreviewTruncated && plain.Preview.Contains("private-", StringComparison.Ordinal) == false,
                "Plain-text previews are capped and redact authentication values and signed query strings");
            Check(plain.Status == null && plain.ContentType == null && plain.BodyBytes == null,
                "Unavailable transport metadata stays unknown rather than inventing HTTP details");

            using var reply = JsonDocument.Parse("{\"status\":\"waiting\",\"scan\":{}}");
            var status = DiffReadStatusDto.FromReply(reply.RootElement, "https://agent.example", read);

            Check(status.IgnoredDownloads.Single().Id == evidence.Id && status.Metadata.Contains(evidence.Id)
                && status.Metadata.Contains("<html>", StringComparison.Ordinal) == false && status.Metadata.Contains("Preview", StringComparison.Ordinal) == false,
                "Checkpoint metadata references ignored evidence without carrying downloaded previews");

            var logRoot = Path.Combine(root, "ignored-evidence");
            var log = new AppLog(logRoot);
            var trace = new DiffWatchLog(log, id, "Fixture agent", "Fixture game");
            for (var index = 0; index < 40; index++)
                await trace.RecordAsync("scan", "scan " + index);

            await trace.RecordIgnoredDownloadAsync(evidence, "read-one", "activity-one");
            var files = Directory.GetFiles(Path.Combine(logRoot, "logs"));
            var record = files.Select(File.ReadAllText).Single(text => text.Contains("gamestudio.ignored-download/v1"));

            Check(record.Contains(trace.WatchId) && record.Contains("read-one") && record.Contains("activity-one")
                && record.Contains("Fixture agent") && record.Contains(id) && record.Contains(evidence.Sha256),
                "Ignored evidence survives exhausted scan budgets and correlates activity, watch, read, binding and body identity");
            await trace.RecordIgnoredDownloadAsync(evidence, "read-two", "activity-one");

            Check(Directory.GetFiles(Path.Combine(logRoot, "logs")).Length == files.Length,
                "An unchanged ignored download is logged once per watch");
            for (var index = 0; index < 40; index++)
            {
                var changed = new IgnoredDiffDownloadDto(id, target, new DiffDownloadResultDto(target, "changed " + index));
                await trace.RecordIgnoredDownloadAsync(changed, "read-changed", "activity-one");
            }

            var records = Directory.GetFiles(Path.Combine(logRoot, "logs")).Select(File.ReadAllText)
                .Where(text => text.Contains("gamestudio.ignored-download/v1")).ToArray();

            Check(records.Length == 33 && records.Count(text => text.Contains("32 distinct ignored downloads")) == 1,
                "Each watch records at most 32 distinct ignored bodies and one explicit omission notice");
            Check(records.All(text => Encoding.UTF8.GetByteCount(text) < 65536),
                "Ignored-download records remain bounded and independently removable by normal log cleanup");

            var oversizedFile = log.TryWriteIgnoredDownload(new string('x', 65537), id, "Fixture agent", "Fixture game");
            var oversizedRecord = File.ReadAllText(oversizedFile!);

            Check(oversizedRecord.Contains("omitted: diagnostic exceeded 64 KiB") && oversizedRecord.Contains("[truncated]") == false,
                "An oversized diagnostic produces an explicit complete omission record instead of clipped JSON");

            var unavailableRoot = Path.Combine(root, "unavailable-ignored-log");
            File.WriteAllText(unavailableRoot, "blocks directory creation");
            var retryLog = new DiffWatchLog(new AppLog(unavailableRoot), id, "Fixture agent", "Fixture game");
            await retryLog.RecordIgnoredDownloadAsync(evidence, "read-failed-log", "activity-one");
            File.Delete(unavailableRoot);
            await retryLog.RecordIgnoredDownloadAsync(evidence, "read-recovered-log", "activity-one");

            Check(Directory.GetFiles(Path.Combine(unavailableRoot, "logs")).Length == 1,
                "A failed evidence write remains harmless and retries when logging becomes available");

            source.Result = new DiffDownloadResultDto(target, "GAMESTUDIO_DIFF_BEGIN:" + id + "\nx.js\n<<<<<<< SEARCH\nold\n=======\nnew\n>>>>>>> REPLACE\nGAMESTUDIO_DIFF_END:" + id);
            reader.Begin(id);
            var recovered = await reader.ReadAsync(id, target, links, source, CancellationToken.None);

            Check(recovered.Candidates.Count == 1 && recovered.IgnoredReports.Count == 0 && recovered.Failures == 0,
                "A later complete download follows unchanged marker acceptance without retaining an old ignored outcome");

            using var handler = new Handler();
            using var http = new HttpClient(handler);
            using var client = new DiffDownloadClient(http);
            var transport = await client.ReadAsync(target, "Fixture", (_, _) => Task.FromResult("session=private-cookie"), CancellationToken.None);
            var actual = new IgnoredDiffDownloadDto(id, target, transport);

            Check(actual.Status == 200 && actual.ContentType == "text/html" && actual.Responses.GetArrayLength() == 2
                && actual.FinalAddress == "https://final.example/login" && actual.BodyBytes == Encoding.UTF8.GetByteCount(html),
                "HTTP acquisition preserves successful redirect hops and final response metadata for ignored content");
            Check(JsonSerializer.Serialize(actual).Contains("private-", StringComparison.Ordinal) == false,
                "Successful transport evidence omits cookies, query secrets and HTML content");

            Console.WriteLine("PASS Ignored patch download evidence, redaction, retention limits and unchanged acceptance.");
        }

        private static void Check(bool value, string message)
        {
            if (value == false)
                throw new InvalidOperationException(message);
            Console.WriteLine("PASS " + message);
        }

        private sealed class Source : IDiffDownloadSource
        {
            public DiffDownloadResultDto Result { get; set; } = new(new Uri("https://example.invalid"), "");
            public int Reads { get; private set; }

            public Task<string> DownloadDiffLinkAsync(Uri target, CancellationToken cancellation)
                => Task.FromResult(Result.Text);

            public Task<DiffDownloadResultDto> ReadDiffDownloadAsync(Uri target, CancellationToken cancellation)
            {
                Reads++;

                return Task.FromResult(Result);
            }
        }

        private sealed class Handler : HttpMessageHandler
        {
            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                if (request.RequestUri!.Host == "agent.example")
                {
                    var redirect = new HttpResponseMessage(HttpStatusCode.Found);
                    redirect.Headers.Location = new Uri("https://final.example/login?token=private-redirect");

                    return Task.FromResult(redirect);
                }
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("<!doctype html><html><head><script>secret='private-script'</script></head><body data-secret='private-attribute'>private-page-text</body></html>", Encoding.UTF8, "text/html")
                });
            }
        }
    }
}
