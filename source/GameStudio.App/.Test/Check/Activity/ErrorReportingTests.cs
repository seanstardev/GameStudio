using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace GameStudio.App
{
    internal static class ErrorReportingTests
    {
        public static async Task RunAsync(string root)
        {
            var log = new AppLog(root);
            var queued = log.RecordAsync("posting-refused", "https://agent.example/input?token=private-post-token");
            await log.ErrorCompletion;

            var queuedPath = await queued;
            var queuedText = await File.ReadAllTextAsync(queuedPath!);
            Check(queuedText.Contains("Category: posting-refused", StringComparison.Ordinal)
                && queuedText.Contains("private-post-token", StringComparison.Ordinal) == false,
                "Queued outcome diagnostics share shutdown drain and redact signed URL values");
            var detail = new string('x', 12000) + "END-OF-EXCEPTION";
            var error = new AggregateException("outer", new IOException(detail), new HttpRequestException("server refused", null, HttpStatusCode.BadRequest));
            error.Data["Cookie"] = "private-cookie";
            error.Data["signature"] = "private-signature";
            error.Data["server-body"] = "{\"Authorization\":\"Bearer private-jwt\",\"Cookie\":\"private cookie value\"}";
            error.Data["address"] = "https://user:password@agent.example/file?token=private-token#secret";
            var file = await log.RecordErrorAsync("fixture", error, context: "Cookie: private-context");
            var text = await File.ReadAllTextAsync(file!);

            Check(text.Contains("END-OF-EXCEPTION") && text.Length > 12000 && text.Contains("400"), "Detailed logs retain long messages and every aggregate cause/status without 4 KiB clipping");
            Check(text.Contains("private-cookie") == false && text.Contains("private-token") == false && text.Contains("private-context") == false && text.Contains("private-signature") == false
                && text.Contains("private-jwt") == false && text.Contains("private cookie value") == false,
                "Credentials are explicitly redacted without discarding error details");

            var trace = new DiffWatchLog(log, "diff-fixture", "Agent", "Game");
            for (var i = 0; i < 40; i++)
                await trace.RecordAsync("scan", "scan " + i);

            var report = await FailureReportDto.CaptureAsync("http-error", error);
            await trace.RecordFailureAsync(report, "read-1", "activity-1");
            var before = Directory.GetFiles(Path.Combine(root, "logs")).Length;
            await trace.RecordFailureAsync(report, "read-2", "activity-1");

            Check(Directory.GetFiles(Path.Combine(root, "logs")).Length == before, "Cached failures retain one report rather than duplicating on every poll");
            await trace.RecordFailureAsync(await FailureReportDto.CaptureAsync("http-error", error), "read-3", "activity-1");

            Check(Directory.GetFiles(Path.Combine(root, "logs")).Length == before + 1, "A genuinely repeated failure receives its own report beyond scan sampling limits");
            var reports = Directory.GetFiles(Path.Combine(root, "logs")).Select(File.ReadAllText).Where(value => value.Contains("gamestudio.failure/v1")).ToArray();

            Check(reports.Length == 2 && reports.All(value => value.Contains("activity-1") && value.Contains(trace.WatchId)), "Detailed failures correlate activity, watch, read, provider and game");

            using var handler = new Handler();
            using var http = new HttpClient(handler);
            using var client = new DiffDownloadClient(http);

            try
            {
                await client.DownloadAsync(new Uri("https://first.example/start?token=hidden"), "Fixture", (_, _) => Task.FromResult("auth=hidden"), CancellationToken.None);
                throw new Exception("HTTP failure was accepted.");
            }
            catch (DownloadFailureException download)
            {
                Check(download.InnerException is HttpRequestException { StatusCode: HttpStatusCode.BadRequest }, "Original HTTP status/type is retained as the download cause");
                Check(download.Context.Responses.Count == 2 && download.Context.Responses[0].Status == 302 && download.Context.Responses[1].Status == 400
                    && download.Context.Stage == "http-status" && download.Context.Responses.All(hop => hop.CookieSupplied),
                    "Redirect history, response status, stage, elapsed time and cookie presence survive download failure");
                using var captured = JsonDocument.Parse(ErrorDetails.Capture(download));

                Check(captured.RootElement.GetProperty("errors").GetArrayLength() == 2, "Structured diagnostic preserves wrapper plus original transport exception");
                Check(captured.RootElement.GetRawText().Contains("upstream failure detail"), "Server error response text is retained separately from candidate content");
                Check(captured.RootElement.GetRawText().Contains("hidden") == false, "Download diagnostics never retain signed query or cookie values");
            }

            using var resourceClient = new ResourceDownloadClient(http);

            try
            {
                await resourceClient.DownloadAsync(new Uri("https://second.example/file"), Path.Combine(root, "resource.bin"), 1024,
                    (_, _) => Task.FromResult(""), CancellationToken.None);
                throw new Exception("Resource HTTP failure was accepted.");
            }
            catch (DownloadFailureException download)
            {
                Check(download.InnerException is HttpRequestException { StatusCode: HttpStatusCode.BadRequest }
                    && download.Context.Responses.Count == 1 && File.Exists(Path.Combine(root, "resource.bin")) == false,
                    "Resource downloads preserve HTTP failure details without creating a completed staging file");
            }

            using var oversized = new HttpResponseMessage(HttpStatusCode.BadGateway)
            {
                Content = new StringContent(new string('x', 70000))
            };

            var oversizedFailure = await DownloadHttpFailure.ReadAsync(oversized, CancellationToken.None);

            Check((bool)oversizedFailure.Data["responseBodyTruncated"]! && (int)oversizedFailure.Data["responseBodyCapturedBytes"]! == 65536,
                "Oversized error bodies explicitly report their 64 KiB diagnostic limit");

            await log.ErrorCompletion;
        }

        private static void Check(bool condition, string message)
        {
            if (condition == false)
                throw new Exception(message);

            Console.WriteLine("PASS " + message);
        }

        private sealed class Handler : HttpMessageHandler
        {
            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                var response = new HttpResponseMessage(request.RequestUri!.Host == "first.example"
                    ? HttpStatusCode.Found
                    : HttpStatusCode.BadRequest);

                response.Content = new StringContent("upstream failure detail; cookie=hidden");

                if (response.StatusCode == HttpStatusCode.Found)
                    response.Headers.Location = new Uri("https://second.example/result?signature=hidden");

                return Task.FromResult(response);
            }
        }
    }
}
