using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using GameStudio.Core.Response;
using GameStudio.Engine;
using Microsoft.Web.WebView2.Core;

namespace GameStudio.App.NativeUiTests
{
    internal static class PreviewTransportChecks
    {
        public static void Run()
        {
            var root = Path.Combine(AppContext.BaseDirectory, "preview-transport-" + Guid.NewGuid().ToString("N"));
            FixtureFolders.Directories(root);
            Directory.CreateDirectory(root);
            Program.Pump(RunAsync(new ResourceLibraryStore(Path.Combine(root, "Workspace"))), 60);
        }

        internal static async Task<ResourceBundleDto> FixtureAsync(ResourceLibraryStore library)
        {
            var id = "resource-" + Guid.NewGuid().ToString("N");
            var directory = await library.CreateStagingAsync(id, CancellationToken.None);
            var names = new[] { "sound.wav", "clip.webm", "archive.zip", "note.txt", "image.png", "game.html", "empty.bin", "odd name.txt", "sample.js" };
            foreach (var name in names)
                await File.WriteAllTextAsync(Path.Combine(directory, name), "Test payload");
            await File.WriteAllBytesAsync(Path.Combine(directory, "sound.wav"), Wave());

            await File.WriteAllBytesAsync(Path.Combine(directory, "image.png"), Convert.FromBase64String(
                "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+jAjkAAAAASUVORK5CYII="));

            await File.WriteAllBytesAsync(Path.Combine(directory, "empty.bin"), Array.Empty<byte>());

            await File.WriteAllTextAsync(Path.Combine(directory, "note.txt"), "<script>must stay literal</script> café");

            await File.WriteAllTextAsync(Path.Combine(directory, "game.html"),
                "<!doctype html><button onclick=\"this.textContent='Played'\">Play</button><script>try{localStorage.setItem('x','y')}catch(e){document.body.dataset.storage=e.name}document.body.dataset.bridge=typeof gameStudioDesktop;fetch('https://example.invalid/leak').then(()=>document.body.dataset.network='allowed').catch(()=>document.body.dataset.network='blocked')</script>");

            await File.WriteAllTextAsync(Path.Combine(directory, "sample.js"), "const example = '</script><script>window.ran=true</script>';");

            var metadata = "NAME: Media\nDESCRIPTION: Transport fixture\nPAYLOAD: DOWNLOAD\n"
                + string.Join("", names.Select(name => "FILE: " + name + "\nURL: https://example.invalid/" + Uri.EscapeDataString(name) + "\n"));

            return await library.CompleteAsync(id, ResourceResponse.Parse(metadata), "Fixture", CancellationToken.None);
        }

        internal static async Task RunAsync(ResourceLibraryStore library)
        {
            var bundle = await FixtureAsync(library);
            var content = Program.Create("ResourcePreviewContent", bundle);
            await using var lifetime = (IAsyncDisposable)content;
            var address = (Uri)Property(content, "Address");
            var audioUri = new Uri(address, "files/sound.wav").AbsoluteUri;
            Check(address.Scheme == "https" && address.IsLoopback == false, "Resource preview uses a private HTTPS origin without a listener");

            async Task<object> Response(string uri, string method = "GET", string? range = null, CancellationToken cancellation = default)
            {
                var task = (Task)Call(content, "ReadAsync", uri, method, range!, cancellation)!;
                await task;

                return Property(task, "Result");
            }

            async Task<byte[]> Bytes(object response)
            {
                using var body = (Stream)Property(response, "Body");
                using var copy = new MemoryStream();
                await body.CopyToAsync(copy);

                return copy.ToArray();
            }

            foreach (var range in new[] { "bytes=0-3", "bytes=4-", "bytes=-4", "bytes=0-999999999999" })
            {
                var response = await Response(audioUri, range: range);
                var bytes = await Bytes(response);

                Check((int)Property(response, "Status") == 206 && bytes.Length > 0
                    && ((string)Property(response, "Headers")).Contains("Content-Range: bytes ", StringComparison.Ordinal),
                    "Bounded media response supports " + range);
                if (range == "bytes=0-3")
                    Check(bytes.SequenceEqual(Wave().Take(4)), "Range body contains exactly the requested binary bytes");
            }
            foreach (var range in new[] { "bytes=999999999-", "bytes=-0" })
            {
                var response = await Response(audioUri, range: range);
                Check((int)Property(response, "Status") == 416 && (await Bytes(response)).Length == 0
                    && ((string)Property(response, "Headers")).Contains("Content-Range: bytes */", StringComparison.Ordinal),
                    "Unsatisfiable range is explicit and empty: " + range);
            }
            foreach (var range in new[] { "banana", "bytes=0-3,8-9", "bytes=999999999999999999999999999-" })
            {
                var response = await Response(audioUri, range: range);
                Check((int)Property(response, "Status") == 200 && (await Bytes(response)).SequenceEqual(Wave()),
                    "Unsupported range falls back to the complete representation: " + range);
            }
            var head = await Response(audioUri, "HEAD", "bytes=0-3");
            Check((int)Property(head, "Status") == 200 && (await Bytes(head)).Length == 0
                && ((string)Property(head, "Headers")).Contains("Content-Length: " + Wave().Length, StringComparison.Ordinal),
                "HEAD reports full length without a body and ignores Range");
            Check((int)Property(await Response(new Uri(address, "files/empty.bin").AbsoluteUri, range: "bytes=0-"), "Status") == 416,
                "An empty resource has no satisfiable byte range");
            Check((await Bytes(await Response(new Uri(address, "files/odd%20name.txt").AbsoluteUri))).Length > 0,
                "URL-escaped bundle filenames resolve exactly");

            foreach (var uri in new[]
            {
                new Uri(address, ".resource.json").AbsoluteUri,
                new Uri(address, "files/../.resource.json").AbsoluteUri,
                new Uri(address, "files/%2e%2e%2fprivate.txt").AbsoluteUri,
                new Uri(address, "files/game.html/private.txt").AbsoluteUri,
                new Uri(address, "files/other.txt").AbsoluteUri,
                audioUri.Replace("https:", "http:"),
                audioUri.Replace(".invalid/", ".invalid:444/"),
                audioUri.Replace("https://", "https://user@"),
                "https://example.invalid/private.txt"
            })
                Check((int)Property(await Response(uri), "Status") == 404, "Preview refuses unlisted or foreign request: " + uri);
            Check((int)Property(await Response(audioUri, "POST"), "Status") == 405, "Preview refuses mutation methods");
            using (var cancelled = new CancellationTokenSource())
            {
                cancelled.Cancel();

                try
                {
                    await Response(audioUri, cancellation: cancelled.Token);
                    throw new InvalidOperationException(
                        "A cancelled preview request was accepted.");
                }
                catch (OperationCanceledException)
                {
                    Check(true, "Cancelled response preparation does not publish a body");
                }
            }

            var browser = (Control)Program.Create("BrowserView", "preview-transport-" + Guid.NewGuid().ToString("N"));
            Call(browser, "ConfigureResourcePreview", content);

            try
            {
                Call(browser, "ConfigureAiOrigins", new Uri("https://example.invalid/"), new Uri("https://example.invalid/"));
                throw new InvalidOperationException(
                    "A preview was incorrectly configured as an agent.");
            }
            catch (System.Reflection.TargetInvocationException error) when (error.InnerException is InvalidOperationException)
            {
                Check(true, "Preview role cannot be changed into an agent browser");
            }

            var window = new Window
            {
                Width = 800, Height = 600, Position = new PixelPoint(-3000, 30), ShowActivated = false, Content = browser
            };

            window.Show();

            try
            {
                await (Task)Property(browser, "WhenInitialized");
                var core = ((CoreWebView2Controller)Program.Field(browser, "_controller")).CoreWebView2;
                CoreWebView2Frame? frame = null;
                core.FrameCreated += (_, args) => frame = args.Frame;

                async Task<string> Read(string script)
                    => await core.ExecuteScriptAsync(script);

                async Task Navigate(int index, string ready)
                {
                    Call(browser, "Navigate", Call(content, "Preview", index)!);
                    await Until(async () => await Read(ready) == "true");
                }

                await Navigate(3, "document.querySelector('pre')?.textContent.includes('must stay literal')===true");
                Check(await Read("document.querySelector('pre').querySelector('script')===null") == "true", "Text preview remains encoded literal text");

                await Navigate(8, "!!CSS.highlights.get('key')?.size");
                Check(await Read("document.querySelector('pre').textContent.includes('</script>') && !window.ran") == "true",
                    "Prism colours the literal source without running it");

                Check(await Read("document.getElementById('view').hidden && document.getElementById('read').getAttribute('aria-pressed')==='true'") == "true",
                    "Code opens in Read without a visual mode");
                await Read("Object.defineProperty(navigator,'clipboard',{value:{writeText:async text=>window.copied=text}});document.getElementById('copy').click()");
                Check(await Read("window.copied===document.getElementById('source').textContent && window.copied.includes('</script>')") == "true",
                    "Copy writes literal source without changing the system clipboard");

                var recording = await core.CallDevToolsProtocolMethodAsync("Runtime.evaluate", JsonSerializer.Serialize(new
                {
                    expression = "new Promise(resolve=>{const c=document.createElement('canvas');c.width=32;c.height=32;const s=c.captureStream(10);const r=new MediaRecorder(s,{mimeType:'video/webm;codecs=vp8'});const a=[];r.ondataavailable=e=>a.push(e.data);r.onstop=async()=>{s.getTracks().forEach(t=>t.stop());const b=await new Blob(a).arrayBuffer();resolve(btoa(String.fromCharCode(...new Uint8Array(b))))};r.start();let n=0;const timer=setInterval(()=>{c.getContext('2d').fillStyle=n++%2?'red':'blue';c.getContext('2d').fillRect(0,0,32,32)},80);setTimeout(()=>{clearInterval(timer);r.stop()},1600)})",
                    awaitPromise = true, returnByValue = true
                }));

                using var recorded = JsonDocument.Parse(recording);
                var video = Convert.FromBase64String(recorded.RootElement.GetProperty("result").GetProperty("value").GetString()!);
                await File.WriteAllBytesAsync(bundle.Files[1].Path, video);

                await Navigate(1, "document.querySelector('video')?.readyState>=2");
                Check(await Read("document.querySelector('video').videoWidth===32 && document.querySelector('video').controls") == "true",
                    "A real recorded WebM decodes with native video controls through interception");
                await Read("document.querySelector('video').currentTime=0.5;void 0");

                await Until(async () => await Read("!document.querySelector('video').seeking && document.querySelector('video').currentTime>=0.5 && document.querySelector('video').readyState>=2") == "true");
                Check(true, "Real WebM video seeking completes through intercepted media responses");
                await Navigate(0, "document.querySelector('audio')?.readyState>=2");

                await Read("const a=document.querySelector('audio');a.currentTime=3;void 0");

                await Until(async () => await Read("!document.querySelector('audio').seeking && document.querySelector('audio').currentTime>=3") == "true");
                Check(await Read("document.querySelector('audio').controls && document.querySelector('audio').duration>=5") == "true",
                    "Real WAV metadata and seeking work with intercepted byte-range responses");
                await Navigate(4, "document.querySelector('img')?.naturalWidth===1");
                Check(true, "Image previews render through the private resource route");
                await Navigate(2, "document.body.textContent.includes('No preview')");
                Check(await Read("document.body.textContent.includes('Test payload')") == "false", "Archives remain opaque fallback previews");
                await Navigate(5, "document.querySelector('iframe')!==null");
                Check(core.Settings.IsWebMessageEnabled == false
                    && await Read("document.querySelector('iframe').getAttribute('sandbox')==='allow-scripts allow-pointer-lock'") == "true",
                    "HTML preview keeps its sandbox and receives no native message bridge");
                await Until(async () => frame != null && await frame.ExecuteScriptAsync(
                    "document.body.dataset.network==='blocked' && document.body.dataset.bridge==='undefined' && document.body.dataset.storage==='SecurityError'") == "true");

                await frame!.ExecuteScriptAsync("document.querySelector('button').click()");
                Check(await frame.ExecuteScriptAsync("document.querySelector('button').textContent==='Played'") == "true",
                    "Sandboxed HTML remains playable while native access, origin storage and external fetch stay blocked");

                Check(await Read("document.getElementById('copy').getBoundingClientRect().right === document.querySelector('nav').getBoundingClientRect().right && document.getElementById('raw').getBoundingClientRect().right === document.getElementById('copy').getBoundingClientRect().left - 13") == "true",
                    "Preview modes and Copy share the top right of the resource preview");
                await Read("document.getElementById('read').click()");

                await Until(async () => await Read("!!CSS.highlights.get('key')?.size && document.getElementById('visual').hidden") == "true");

                await Read("document.getElementById('raw').click()");
                Check(await Read("CSS.highlights.size===0 && !document.getElementById('source').hidden && document.getElementById('raw').getAttribute('aria-pressed')==='true'") == "true",
                    "Raw removes colouring and keeps source visible");
                await Read("document.getElementById('read').click()");

                await Until(async () => await Read("!!CSS.highlights.get('key')?.size") == "true");

                await Read("document.getElementById('view').click()");
                Check(await frame.ExecuteScriptAsync("document.querySelector('button').textContent==='Played'") == "true",
                    "Reading HTML source preserves the running preview");
            }
            finally
            {
                Call(browser, "CloseBrowser");
                window.Close();
            }

            var abandoned = await Response(audioUri);
            var bodyStream = (Stream)Property(abandoned, "Body");
            Check(bodyStream.ReadByte() >= 0, "An unfinished media response owns an open stream");
            var preparing = Enumerable.Range(0, 20).Select(_ => Response(audioUri)).ToArray();
            await lifetime.DisposeAsync();

            try { await Task.WhenAll(preparing); }
            catch (Exception error) when (error is OperationCanceledException or ObjectDisposedException)
            {
                // Preparation races dismissal: each request either completed or was cancelled.
            }
            Check(preparing.All(task => task.IsCompleted), "Dismissal drains concurrent response preparation");

            using (var exclusive = new FileStream(bundle.Files[0].Path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                Check(exclusive.Length == Wave().Length, "Dismissal releases unfinished media handles before staging cleanup");
        }

        private static byte[] Wave()
        {
            using var memory = new MemoryStream();
            using var writer = new BinaryWriter(memory, Encoding.ASCII, true);
            const int samples = 8000 * 6;
            writer.Write(Encoding.ASCII.GetBytes("RIFF"));
            writer.Write(36 + samples * 2);
            writer.Write(Encoding.ASCII.GetBytes("WAVEfmt "));
            writer.Write(16);
            writer.Write((short)1);
            writer.Write((short)1);
            writer.Write(8000);
            writer.Write(16000);
            writer.Write((short)2);
            writer.Write((short)16);
            writer.Write(Encoding.ASCII.GetBytes("data"));
            writer.Write(samples * 2);
            for (var index = 0; index < samples; index++)
                writer.Write((short)(Math.Sin(index * 440 * Math.PI * 2 / 8000) * 500));

            return memory.ToArray();
        }

        private static async Task Until(Func<Task<bool>> condition)
        {
            var clock = Stopwatch.StartNew();
            while (await condition() == false)
            {
                if (clock.Elapsed > TimeSpan.FromSeconds(15))
                    throw new TimeoutException(
                        "Resource preview browser did not reach the expected state.");

                await Task.Delay(30);
            }
        }

        private static object Property(object owner, string name)
            => owner.GetType().GetProperty(name)!.GetValue(owner)!;

        private static object? Call(object owner, string method, params object[] arguments)
            => owner.GetType().GetMethod(method)!.Invoke(owner, arguments);

        private static void Check(bool passed, string message)
        {
            if (passed == false)
                throw new InvalidOperationException(message);

            Console.WriteLine("PASS " + message);
        }
    }
}
