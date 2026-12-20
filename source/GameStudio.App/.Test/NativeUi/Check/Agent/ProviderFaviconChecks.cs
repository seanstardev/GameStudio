using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace GameStudio.App.NativeUiTests
{
    internal static class ProviderFaviconChecks
    {
        public static void Run()
        {
            var artwork = new Border { Width = 16, Height = 16, Background = Brushes.OrangeRed };
            artwork.Measure(new Size(16, 16));
            artwork.Arrange(new Rect(0, 0, 16, 16));
            using var bitmap = new RenderTargetBitmap(new PixelSize(16, 16));
            bitmap.Render(artwork);
            using var bytes = new MemoryStream();
            bitmap.Save(bytes);
            using var handler = new IconHandler(bytes.ToArray());
            using var client = new HttpClient(handler);
            var provider = new Uri("https://cache-" + Guid.NewGuid().ToString("N") + ".invalid/chat");
            var source = new Uri(provider, "/brand.png");
            var first = (Control)Program.Create("ProviderFaviconView", client, provider, CancellationToken.None, source);
            WaitForIcon(first);
            var requests = handler.Requests;
            var second = (Control)Program.Create("ProviderFaviconView", client, provider, CancellationToken.None, source);

            try
            {
                if (Image(second).IsVisible == false || handler.Requests != requests)
                    throw new InvalidOperationException(
                        "An already loaded agent favicon must display synchronously without another request.");

                ((IDisposable)first).Dispose();
                using var output = new MemoryStream();
                ((Bitmap)Image(second).Source!).Save(output);
                if (output.Length == 0)
                    throw new InvalidOperationException(
                        "Disposing another view invalidated a cached favicon.");

                var changed = (Control)Program.Create("ProviderFaviconView", client, provider, CancellationToken.None, new Uri(provider, "/changed.png"));

                try
                {
                    WaitForIcon(changed);
                    if (handler.Requests != requests + 1)
                        throw new InvalidOperationException(
                            "Changing the icon URL must bypass the old cached icon.");
                }
                finally
                {
                    ((IDisposable)changed).Dispose();
                }

                var cancelled = (Control)Program.Create("ProviderFaviconView", client, provider, new CancellationToken(true), source);

                try
                {
                    if (Image(cancelled).IsVisible)
                        throw new InvalidOperationException(
                            "Canceled favicon creation must remain inactive, including cache hits.");
                }
                finally
                {
                    ((IDisposable)cancelled).Dispose();
                }

                handler.InvalidFavicon = true;
                var discovered = (Control)Program.Create("ProviderFaviconView", client, new Uri(provider, "/auto"), CancellationToken.None);

                try
                {
                    WaitForIcon(discovered);
                    if (handler.TouchRequests == 0)
                        throw new InvalidOperationException(
                            "An undecodable favicon must fall through to the valid touch icon.");
                }
                finally
                {
                    ((IDisposable)discovered).Dispose();
                    handler.InvalidFavicon = false;
                }

                handler.Failures = 1;
                var retry = (Control)Program.Create("ProviderFaviconView", client, provider, CancellationToken.None, new Uri(provider, "/retry.png"));

                try
                {
                    for (var attempt = 0; attempt < 200 && Image(retry).IsVisible == false; attempt++)
                        Program.Pump(Task.Delay(25));

                    if (Image(retry).IsVisible == false)
                        throw new InvalidOperationException(
                            "A failed image must retry and recover without recreating the view.");
                }
                finally
                {
                    ((IDisposable)retry).Dispose();
                }

                Console.WriteLine("PASS App-wide favicon cache displays immediately, avoids refetch, isolates bitmap lifetime and respects changed URLs/cancellation.");
            }
            finally
            {
                ((IDisposable)first).Dispose();
                ((IDisposable)second).Dispose();
            }
        }

        private static Image Image(Control control)
            => (Image)Program.Field(control, "_image");

        private static void WaitForIcon(Control control)
        {
            for (var attempt = 0; attempt < 40 && Image(control).IsVisible == false; attempt++)
                Program.Pump(Task.Delay(25));

            if (Image(control).IsVisible == false)
                throw new InvalidOperationException(
                    "The private favicon fixture did not load.");
        }

        private sealed class IconHandler : HttpMessageHandler
        {
            private readonly byte[] _bytes;
            public int Requests { get; private set; }
            public int Failures;
            public bool InvalidFavicon;
            public int TouchRequests;

            public IconHandler(byte[] bytes)
            {
                _bytes = bytes
                    ?? throw new ArgumentNullException(nameof(bytes));
            }

            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                cancellationToken.ThrowIfCancellationRequested();
                Requests++;

                if (request.RequestUri?.AbsolutePath == "/apple-touch-icon.png")
                    TouchRequests++;

                var invalid = Failures-- > 0 || (InvalidFavicon && request.RequestUri?.AbsolutePath == "/favicon.ico");

                var content = new ByteArrayContent(invalid
                    ? new byte[] { 0, 1, 2 }
                    : _bytes);

                content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("image/png");

                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = content });
            }
        }
    }
}
