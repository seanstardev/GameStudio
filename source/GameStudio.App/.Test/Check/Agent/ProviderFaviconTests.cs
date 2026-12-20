using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace GameStudio.App
{
    internal static class ProviderFaviconTests
    {
        public static async Task RunAsync()
        {
            using var handler = new IconHandler();
            using var client = new HttpClient(handler);
            var provider = new Uri("https://provider.example/chat");
            var first = await ProviderFaviconLoader.DownloadAsync(client, provider, CancellationToken.None);
            var second = await ProviderFaviconLoader.DownloadAsync(client, provider, CancellationToken.None);
            Check(first?.Length == 3 && second?.Length == 3, "Provider icons download fresh instead of using a retained byte cache");
            Check(handler.Addresses[0] != handler.Addresses[2] && handler.FreshHeaders, "Icon requests bypass HTTP caches with unique URLs and no-cache headers");
            handler.Mode = 1;
            var fallback = await ProviderFaviconLoader.DownloadAsync(client, provider, CancellationToken.None);
            Check(fallback?.Length == 3 && handler.Addresses[^1].AbsolutePath == "/apple-touch-icon.png", "Missing favicons try the standard touch-icon fallback");
            handler.Mode = 4;
            var discovered = await ProviderFaviconLoader.DownloadAsync(client, provider, CancellationToken.None);
            Check(discovered?.Length == 3 && handler.Addresses[^1].AbsolutePath == "/brand.png", "Standard HTML icon links discover icons beyond conventional paths");
            handler.Mode = 5;
            var remote = await ProviderFaviconLoader.DownloadAsync(client, provider, CancellationToken.None);
            Check(remote?.Length == 3 && handler.Addresses[^1].Host == "www.google.com" && handler.FreshHeaders, "Blocked sites use a fresh third-party favicon lookup");
            handler.Mode = 6;
            var secondary = await ProviderFaviconLoader.DownloadAsync(client, provider, CancellationToken.None);
            Check(secondary?.Length == 3 && handler.Addresses[^1].Host == "icons.duckduckgo.com", "A second favicon service handles unavailable primary lookups");
            handler.Mode = 2;
            Check(await ProviderFaviconLoader.DownloadAsync(client, provider, CancellationToken.None) == null, "Offline icon requests return the UI fallback without failing navigation");
            handler.Mode = 3;
            Check(await ProviderFaviconLoader.DownloadAsync(client, provider, CancellationToken.None) == null, "Oversized icon downloads are bounded and rejected");

            using var cancellation = new CancellationTokenSource();
            cancellation.Cancel();

            try
            {
                await ProviderFaviconLoader.DownloadAsync(client, provider, cancellation.Token);

                throw new InvalidOperationException(
                    "Canceled icon work was accepted.");
            }
            catch (OperationCanceledException)
            {
                Console.WriteLine("PASS Closing provider tabs cancels pending icon work");
            }
        }

        private static void Check(bool condition, string message)
        {
            if (condition == false)
                throw new InvalidOperationException(message);

            Console.WriteLine("PASS " + message);
        }

        private sealed class IconHandler : HttpMessageHandler
        {
            public readonly List<Uri> Addresses = new();
            public int Mode;
            public bool FreshHeaders = true;

            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                var address = request.RequestUri
                    ?? throw new ArgumentException(
                        "Icon request has no address.");

                Addresses.Add(address);
                FreshHeaders &= request.Headers.CacheControl?.NoCache == true && request.Headers.CacheControl.NoStore;
                if (Mode == 2)
                    throw new HttpRequestException(
                        "Offline fixture.");

                if (Mode == 4 && address.AbsolutePath == "/")
                    return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = new StringContent("<link href='/brand.png' rel='shortcut icon'>")
                    });

                var status = address.AbsolutePath == "/" || (Mode == 1 && address.AbsolutePath == "/favicon.ico")
                    ? HttpStatusCode.NotFound
                    : HttpStatusCode.OK;

                if (Mode is 5 or 6)
                    status = address.Host == "icons.duckduckgo.com" || (Mode == 5 && address.Host == "www.google.com")
                        ? HttpStatusCode.OK
                        : HttpStatusCode.NotFound;

                var response = new HttpResponseMessage(status) { Content = new ByteArrayContent(new byte[3]) };
                if (Mode == 3)
                    response.Content.Headers.ContentLength = 1024 * 1024;

                return Task.FromResult(response);
            }
        }
    }
}
