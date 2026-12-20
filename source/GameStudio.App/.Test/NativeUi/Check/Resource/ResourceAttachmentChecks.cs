using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Microsoft.Web.WebView2.Core;

namespace GameStudio.App.NativeUiTests
{
    internal static class ResourceAttachmentChecks
    {
        public static async Task RunAsync(Control browser, CoreWebView2 core, string id, string root)
        {
            var expected = Enumerable.Range(0, 400000).Select(number => (byte)(number % 251)).ToArray();

            var blobText = await core.ExecuteScriptAsync("URL.createObjectURL(new Blob([Uint8Array.from(atob("
                + JsonSerializer.Serialize(Convert.ToBase64String(expected)) + "),c=>c.charCodeAt(0))],{type:'application/zip'}))");

            var blob = JsonSerializer.Deserialize<string>(blobText)!;
            var filename = "attachment-fixture.zip";
            await Mount(blob);
            var destination = Path.Combine(root, "attachment.zip");

            await Download(destination, 500000, CancellationToken.None);
            Check(File.ReadAllBytes(destination).SequenceEqual(expected), "Named attachment downloads preserve binary bytes through WebView2");

            await Mount(blob);

            await Expect<IOException>(() => Download(Path.Combine(root, "attachment-limit.zip"), 10, CancellationToken.None));

            await Mount(blob);

            await core.ExecuteScriptAsync("document.querySelector('main').append(document.querySelector('section').cloneNode(true))");

            await Expect<IOException>(() => Download(Path.Combine(root, "attachment-duplicate.zip"), 500000, CancellationToken.None));

            await Mount(blob, 600);
            using var cancellation = new CancellationTokenSource();
            var waiting = Download(Path.Combine(root, "attachment-cancelled.zip"), 500000, cancellation.Token);
            await WaitClicked();
            cancellation.Cancel();
            await Expect<OperationCanceledException>(() => waiting);

            await Expect<IOException>(() => Download(Path.Combine(root, "attachment-too-soon.zip"), 500000, CancellationToken.None));

            var lateCancelled = new TaskCompletionSource<bool>();
            void LateDownload(object? sender, CoreWebView2DownloadStartingEventArgs args)
                => lateCancelled.TrySetResult(args.Cancel);

            core.DownloadStarting += LateDownload;

            try { Check(await lateCancelled.Task.WaitAsync(TimeSpan.FromSeconds(5)), "The late browser download is cancelled rather than saved outside staging"); }
            finally { core.DownloadStarting -= LateDownload; }
            Check(File.Exists(Path.Combine(root, "attachment-cancelled.zip")) == false, "Cancellation before DownloadStarting leaves no staging file");

            await Mount(blob);

            await Download(Path.Combine(root, "attachment-after-cancel.zip"), 500000, CancellationToken.None);

            var cookie = "";

            await using var server = new FixtureHttpServer((_, receivedCookie) =>
            {
                cookie = receivedCookie;

                return new FixtureHttpResponseDto(200, "application/zip", expected,
                    "Content-Disposition: attachment; filename=\"" + filename + "\"\r\n");
            });

            core.CookieManager.AddOrUpdateCookie(core.CookieManager.CreateCookie("attachmentSession", "authenticated", "127.0.0.1", "/"));
            await Mount(new Uri(server.Address, "attachment").AbsoluteUri);

            await Download(Path.Combine(root, "attachment-http.zip"), 500000, CancellationToken.None);
            Check(cookie.Contains("attachmentSession=authenticated", StringComparison.Ordinal), "Attachment downloads use the originating browser cookie session");


            await Mount(blob, 1000);
            var stale = Download(Path.Combine(root, "attachment-stale.zip"), 500000, CancellationToken.None);
            await WaitClicked();
            core.Reload();

            await Expect<InvalidOperationException>(() => stale);

            await Task.Delay(300);

            await core.ExecuteScriptAsync("document.querySelector('main').replaceChildren()");
            Console.WriteLine("PASS Named browser attachments: binary, limits, ambiguous match, late cancellation, retry, authenticated HTTP and actual document replacement.");

            async Task Mount(string url, int delay = 0)
            {
                var markup = "<section><pre>GAMESTUDIO_RESOURCE_BEGIN:" + id + "\nFILE: " + filename
                    + "\nURL: attachment://" + filename + "\nGAMESTUDIO_RESOURCE_END:" + id
                    + "</pre><div><span title='" + filename + "'>Attachment</span><button aria-label='Download attachment'>Download</button></div></section>";

                var script = "document.body.dataset.attachmentClicked='';document.querySelector('main').innerHTML=" + JsonSerializer.Serialize(markup)
                    + ";document.querySelector('main button').onclick=()=>{document.body.dataset.attachmentClicked='yes';setTimeout(()=>{const a=document.createElement('a');a.href="
                    + JsonSerializer.Serialize(url) + ";a.download=" + JsonSerializer.Serialize(filename) + ";a.click()}," + delay + ")}";

                await core.ExecuteScriptAsync(script);
            }

            async Task WaitClicked()
            {
                for (var attempt = 0; attempt < 100; attempt++)
                {
                    if (await core.ExecuteScriptAsync("document.body.dataset.attachmentClicked==='yes'") == "true")
                        return;

                    await Task.Delay(20);
                }

                throw new InvalidOperationException(
                    "The attachment control was not clicked.");
            }

            Task Download(string path, long maximum, CancellationToken token)
                => (Task)browser.GetType().GetMethod("DownloadResourceAsync")!.Invoke(browser,
                    new object[] { id, new Uri("attachment://" + filename), path, maximum, token })!;
        }

        private static void Check(bool success, string message)
        {
            if (success == false)
                throw new InvalidOperationException(message);
        }

        private static async Task Expect<T>(Func<Task> action) where T : Exception
        {
            try { await action(); }
            catch (T) { return; }

            throw new InvalidOperationException(
                "Expected " + typeof(T).Name);
        }
    }
}
