using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using Microsoft.Web.WebView2.Core;

namespace GameStudio.App.NativeUiTests
{
    internal static class LinkedDiffChecks
    {
        public static void Run()
        {
            const string id = "diff-20261126-000000-linked";
            const string patch = "example.js\n<<<<<<< SEARCH\nold\n=======\nnew\n>>>>>>> REPLACE\n";
            const string json = "GAMESTUDIO_DIFF_BEGIN:" + id + "\n" + patch + "GAMESTUDIO_DIFF_END:" + id;

            using var port = new TcpListener(IPAddress.Loopback, 0);
            port.Start();
            var address = "http://127.0.0.1:" + ((IPEndPoint)port.LocalEndpoint).Port + "/";
            port.Stop();
            using var server = new HttpListener();
            server.Prefixes.Add(address);
            server.Start();
            var downloads = 0;
            var slowStarted = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var slowRelease = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

            var serving = Task.Run(async () =>
            {
                try
                {
                    while (server.IsListening)
                    {
                        var request = await server.GetContextAsync();

                        var artifact = request.Request.Url!.AbsolutePath.Contains("DIFF", StringComparison.OrdinalIgnoreCase)
                            || request.Request.Url.AbsolutePath.EndsWith("/artifact.patch", StringComparison.OrdinalIgnoreCase);

                        if (request.Request.Url!.AbsolutePath == "/slow.patch")
                        {
                            slowStarted.TrySetResult(true);
                            await slowRelease.Task;
                        }

                        var authorized = request.Request.Cookies["diff_auth"]?.Value == "fixture";

                        var text = artifact
                            ? json
                            : "<!doctype html><html><body>Private fixture</body></html>";

                        if (artifact)
                        {
                            Interlocked.Increment(ref downloads);

                            request.Response.StatusCode = authorized
                                ? 200
                                : 403;
                        }

                        request.Response.ContentType = artifact
                            ? "text/plain"
                            : "text/html";

                        var bytes = Encoding.UTF8.GetBytes(text);
                        await request.Response.OutputStream.WriteAsync(bytes);
                        request.Response.Close();
                    }
                }
                catch (Exception error) when (error is HttpListenerException or ObjectDisposedException)
                {
                    // Closing this private listener ends the fixture.
                }
            });

            var browser = (Control)Program.Create("BrowserView", "LinkedFixture-" + Guid.NewGuid().ToString("N"));
            var fixtureUri = new Uri("https://linked-fixture.invalid/");
            browser.GetType().GetMethod("ConfigureAiOrigins")!.Invoke(browser, new object[] { fixtureUri, fixtureUri });
            using var fixtureHtml = new MemoryStream(Encoding.UTF8.GetBytes("<!doctype html><html><body>Private fixture</body></html>"));

            var window = new Window
            {
                Width = 500, Height = 350, ShowActivated = false,
                Position = new PixelPoint(-3000, 40), Content = browser
            };

            var frameStreams = new List<MemoryStream>();

            try
            {
                window.Show();
                Program.Pump((Task)browser.GetType().GetProperty("WhenInitialized")!.GetValue(browser)!, 45);
                var core = ((CoreWebView2Controller)Program.Field(browser, "_controller")).CoreWebView2;
                core.AddWebResourceRequestedFilter(fixtureUri.AbsoluteUri, CoreWebView2WebResourceContext.All, CoreWebView2WebResourceRequestSourceKinds.Document);

                core.WebResourceRequested += (_, request) =>
                {
                    request.Response = core.Environment.CreateWebResourceResponse(fixtureHtml, 200, "OK", "Content-Type: text/html; charset=utf-8");
                };

                void LoadFixture(Action navigate)
                {
                    var loaded = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                    void Loaded(object? sender, CoreWebView2NavigationCompletedEventArgs args)
                        => loaded.TrySetResult(args.IsSuccess);

                    core.NavigationCompleted += Loaded;

                    try
                    {
                        fixtureHtml.Position = 0;
                        navigate();
                        Program.Pump(loaded.Task, 60);
                        if (!loaded.Task.Result)
                            throw new Exception("The fixture reload failed.");
                    }
                    finally
                    {
                        core.NavigationCompleted -= Loaded;
                    }
                }

                LoadFixture(() => core.Navigate(fixtureUri.AbsoluteUri));
                var clock = Stopwatch.StartNew();
                while (clock.ElapsedMilliseconds < 15000)
                {
                    var ready = core.ExecuteScriptAsync("document.body?.textContent==='Private fixture'");
                    Program.Pump(ready);
                    if (ready.Result == "true")
                        break;
                    Program.Pump(Task.Delay(25));
                }
                if (clock.ElapsedMilliseconds >= 15000)
                    throw new Exception("Private link fixture did not load.");

                var cookie = core.CookieManager.CreateCookie("diff_auth", "fixture", "127.0.0.1", "/");
                core.CookieManager.AddOrUpdateCookie(cookie);
                var packet = Program.Create("ProjectPacketDto", Array.Empty<string>(), "fixture prompt", "", id, "Fixture");
                packet.GetType().GetProperty("ActivityId")!.SetValue(packet, "task-linked-fixture");
                var idle = Program.Create("ProjectPacketDto", Array.Empty<string>(), "", "", id, "Fixture");
                Script("document.body.innerHTML='<pre><code></code></pre>';document.querySelector('code').textContent="
                    + JsonSerializer.Serialize(json.Replace(id, "diff-other") + Environment.NewLine + json));
                for (var pass = 0; pass < 2; pass++)
                {
                    if (pass == 1)
                        Script("document.body.replaceChildren();const a=document.createElement('a');a.href='data:text/plain,'+encodeURIComponent(" + JsonSerializer.Serialize(json) + ");a.download='artifact.patch';a.textContent='File';document.body.append(a)");

                    var discovery = (Task<IReadOnlyList<string>>)browser.GetType().GetMethod("DiscoverPatchesAsync")!
                        .Invoke(browser, new object[] { idle, (Func<bool>)(() => true), CancellationToken.None })!;

                    Program.Pump(discovery);
                    if (discovery.Result.Count != 1 || discovery.Result[0].TrimEnd() != patch.TrimEnd())
                        throw new InvalidOperationException("Idle discovery must return only the existing matching reply on pass " + pass);
                }
                Console.WriteLine("PASS Independent scans find existing routed patches without a live request");
                Script("document.body.textContent='Private fixture'");
                Program.Pump((Task)browser.GetType().GetMethod("BeginDiffWatchAsync")!.Invoke(browser, new[] { packet })!);
                var manual = browser.GetType().GetMethod("ReadCodeFromPageAsync")!;
                Func<bool> current = () => true;

                Task<string> CheckPage(object request)
                    => (Task<string>)manual.Invoke(browser, new object[] { request, CancellationToken.None, current })!;

                var stale = Program.Create("ProjectPacketDto", Array.Empty<string>(), "fixture prompt", "", id, "Fixture");
                var refused = CheckPage(stale);
                Program.Pump(refused);
                if (!refused.Result.Contains("no longer available", StringComparison.Ordinal))
                    throw new InvalidOperationException("A stale request reused the current page binding.");

                Script("document.body.innerHTML='<figure><button onclick=\"window.manualCopies++\">Copy code</button><pre><code>GAMESTUDIO_DIFF_BEGIN:"
                    + id + "\\npartial</code></pre></figure>';window.manualCopies=0");

                var gate = (SemaphoreSlim)Program.Field(Program.Field(browser, "_responses"), "_watchGate");
                gate.Wait();
                var check = CheckPage(packet);
                gate.Release();
                Program.Pump(check);
                var copied = core.ExecuteScriptAsync("window.manualCopies");
                Program.Pump(copied);
                if (copied.Result != "1")
                    throw new InvalidOperationException("Expected one manual copy for the bound diff: " + check.Result);
                Console.WriteLine("PASS Queued page check uses the diff binding despite a distinct activity ID and refuses stale requests");
                Script("document.body.replaceChildren()");
                if (Environment.GetEnvironmentVariable("SCG_FRAME_ONLY") != "1")
                {
                    var href = address + "files/%44IFF-20261126-000000-LINKED.PATCH?signature=a%2Bb";
                    Script("const a=document.createElement('a');a.href=" + JsonSerializer.Serialize(href) + ";a.textContent='Download';document.body.append(a)");
                    WaitForPatch("Authenticated encoded HTTP artifact");
                    RequireOrigin(json, "download");
                    WaitForPatch("Cached artifact");
                    if (downloads != 1)
                        throw new Exception("Authenticated HTTP download was not cached.");

                    Script("document.body.replaceChildren();const a=document.createElement('a');a.href=" + JsonSerializer.Serialize(address + "unmarked.patch?token=native-private")
                        + ";a.textContent='Download';document.body.append(a)");
                    if (ReadUntilComplete().Count != 0)
                        throw new Exception(
                            "Unmarked HTML was accepted as a patch.");
                    var ignoredStatus = browser.GetType().GetProperty("LastDiffRead")!.GetValue(browser)!;

                    var ignored = JsonSerializer.SerializeToElement(ignoredStatus.GetType().GetProperty("IgnoredDownloads")!.GetValue(ignoredStatus))
                        .EnumerateArray().Single();

                    if (ignored.GetProperty("Status").GetInt32() != 200 || ignored.GetProperty("ContentType").GetString() != "text/html"
                        || ignored.GetProperty("Reason").GetString() != "html-without-matching-envelope"
                        || ignored.GetRawText().Contains("native-private") || ignored.GetRawText().Contains("Private fixture"))
                        throw new Exception(
                            "Native ignored-download evidence lost transport details or exposed page content.");
                    Console.WriteLine("PASS Actual WebView acquisition retains ignored HTML status, content type and marker reason without page text or URL secrets.");

                    Script("document.body.replaceChildren();const a=document.createElement('a');a.href=" + JsonSerializer.Serialize(address + "files/artifact.patch") + ";a.textContent='Artifact';document.body.append(a)");
                    WaitForPatch("Authenticated generic HTTP patch artifact");

                    Script("document.body.replaceChildren();const a=document.createElement('a');a.href=URL.createObjectURL(new Blob([" + JsonSerializer.Serialize(json) + "],{type:'text/plain'}));a.download='" + id + ".patch';a.textContent='Download';document.body.append(a)");
                    WaitForPatch("Browser-owned blob artifact");
                    Script("document.body.replaceChildren();const a=document.createElement('a');a.href='data:text/plain,'+encodeURIComponent(" + JsonSerializer.Serialize(json) + ");a.download='" + id + ".patch';a.textContent='Download';document.body.append(a)");
                    WaitForPatch("Data artifact");
                    Script("document.body.replaceChildren();const a=document.createElement('a');a.href=URL.createObjectURL(new Blob([" + JsonSerializer.Serialize(json) + "],{type:'text/plain'}));a.download='';a.textContent='File';document.body.append(a)");
                    WaitForPatch("Nameless generic download artifact");
                    Script("document.body.replaceChildren();const a=document.createElement('a');a.href='data:text/plain,'+encodeURIComponent(" + JsonSerializer.Serialize(json) + ");a.download='artifact.patch';a.textContent='File';document.body.append(a)");
                    WaitForPatch("Generic patch artifact without request filename");
                    Script("document.body.replaceChildren();const a=document.createElement('a');a.href=" + JsonSerializer.Serialize(address + "slow.patch")
                        + ";a.textContent='Download';document.body.append(a);const code=document.createElement('pre');code.textContent=" + JsonSerializer.Serialize(json) + ";document.body.append(code)");
                    var immediate = (Task)browser.GetType().GetMethod("ReadDiffCandidatesAsync")!.Invoke(browser, new object[] { id, CancellationToken.None })!;
                    Program.Pump(slowStarted.Task, 15);
                    Program.Pump(Task.WhenAny(immediate, Task.Delay(3000)));
                    if (immediate.IsCompleted == false)
                        throw new Exception(
                            "An unfinished HTTP download blocked an inline patch.");
                    RequirePatch((IReadOnlyList<string>)immediate.GetType().GetProperty("Result")!.GetValue(immediate)!, "Inline patch while HTTP download is blocked");
                    RequireOrigin(patch, "page-dom");
                    if (slowRelease.Task.IsCompleted)
                        throw new Exception(
                            "Slow download was released before the inline-patch assertion.");
                    slowRelease.TrySetResult(true);

                    Script("document.body.replaceChildren();const pre=document.createElement('pre');pre.textContent=" + JsonSerializer.Serialize(json) + ";document.body.append(pre)");
                    WaitForPatch("Marked readonly code artifact through actual native candidate transport");
                    var artifactStatus = browser.GetType().GetProperty("LastDiffRead")!.GetValue(browser)!;
                    var artifactMetadata = (string)artifactStatus.GetType().GetProperty("Metadata")!.GetValue(artifactStatus)!;
                    using var artifactCounts = JsonDocument.Parse(artifactMetadata);
                    if (artifactCounts.RootElement.GetProperty("artifactCandidates").GetInt32() != 1)
                        throw new Exception("The native reader lost artifact diagnostics.");

                    Script("document.body.replaceChildren();window.fixtureCopyClicks=0;const pre=document.createElement('pre');const figure=document.createElement('figure');const caption=document.createElement('figcaption');caption.textContent='text';const copy=document.createElement('button');copy.textContent='Copy code';copy.onclick=()=>window.fixtureCopyClicks++;caption.append(copy);const code=document.createElement('code');code.textContent="
                        + JsonSerializer.Serialize(json) + ";figure.append(caption,code);pre.append(figure);document.body.append(pre)");
                    WaitForPatch("Decorated nested code excludes its viewer toolbar through native transport");
                    var decoratedState = browser.GetType().GetProperty("LastDiffRead")!.GetValue(browser)!;
                    var decoratedMetadata = (string)decoratedState.GetType().GetProperty("Metadata")!.GetValue(decoratedState)!;
                    using var decoratedCounts = JsonDocument.Parse(decoratedMetadata);
                    if (decoratedCounts.RootElement.GetProperty("artifactIncomplete").GetInt32() != 0)
                        throw new Exception(
                            "Viewer chrome produced a false incomplete artifact.");

                    var untouchedViewer = core.ExecuteScriptAsync("window.fixtureCopyClicks===0&&document.querySelector('figcaption').firstChild.data==='text'");
                    Program.Pump(untouchedViewer);
                    if (untouchedViewer.Result != "true")
                        throw new Exception(
                            "Nested code discovery clicked or changed the viewer toolbar.");

                    Script("document.body.replaceChildren();const pre=document.createElement('pre');const control=document.createElement('button');control.textContent='Expand';pre.append(control);const body=document.createElement('div');body.hidden=true;const code=document.createElement('code');code.textContent=" + JsonSerializer.Serialize(json) + ";body.append(code);pre.append(body);document.body.append(pre)");
                    WaitForPatch("Collapsed code text is read without expanding its controls");
                    var collapsedState = browser.GetType().GetProperty("LastDiffRead")!.GetValue(browser)!;
                    var collapsedMetadata = (string)collapsedState.GetType().GetProperty("Metadata")!.GetValue(collapsedState)!;
                    using var collapsedCounts = JsonDocument.Parse(collapsedMetadata);
                    if (collapsedCounts.RootElement.GetProperty("collapsedCodeTextNodes").GetInt32() < 1)
                        throw new Exception("Collapsed code diagnostics did not record eligible text.");

                    var unchanged = core.ExecuteScriptAsync("document.querySelector('pre>div').hidden===true");
                    Program.Pump(unchanged);
                    if (unchanged.Result != "true")
                        throw new Exception("Reading collapsed code changed its visibility.");

                    var childMarkup = "<pre><code>" + WebUtility.HtmlEncode(json) + "</code></pre>";
                    Script("document.body.replaceChildren();const wrapper=document.createElement('div');wrapper.setAttribute('role','button');document.body.append(wrapper);const frame=document.createElement('iframe');frame.srcdoc=" + JsonSerializer.Serialize(childMarkup) + ";wrapper.append(frame)");
                    var frameReady = Stopwatch.StartNew();

                    while (frameReady.Elapsed < TimeSpan.FromSeconds(10))
                    {
                        var ready = core.ExecuteScriptAsync("!!document.querySelector('iframe')?.contentDocument?.querySelector('pre')");
                        Program.Pump(ready);
                        if (ready.Result == "true")
                            break;

                        Program.Pump(Task.Delay(50));
                    }

                    WaitForPatch("Accessible iframe artifact behind a preview button through native transport");
                    var frameStatus = browser.GetType().GetProperty("LastDiffRead")!.GetValue(browser)!;
                    var frameMetadata = (string)frameStatus.GetType().GetProperty("Metadata")!.GetValue(frameStatus)!;
                    using var frameCounts = JsonDocument.Parse(frameMetadata);
                    if (frameCounts.RootElement.GetProperty("nativeFrameDocuments").GetInt32() != 1)
                        throw new Exception("The native reader lost iframe diagnostics.");

                }

                var nativeFrames = new List<CoreWebView2Frame>();
                core.FrameCreated += (_, args) => nativeFrames.Add(args.Frame);
                core.AddWebResourceRequestedFilter("https://frame-reader.invalid/*", CoreWebView2WebResourceContext.All, CoreWebView2WebResourceRequestSourceKinds.Document);
                core.AddWebResourceRequestedFilter("https://nested-frame-reader.invalid/*", CoreWebView2WebResourceContext.All, CoreWebView2WebResourceRequestSourceKinds.Document);

                core.WebResourceRequested += (_, args) =>
                {
                    var target = new Uri(args.Request.Uri);
                    if (target.Host is not ("frame-reader.invalid" or "nested-frame-reader.invalid"))
                        return;

                    var markup = "<pre>" + WebUtility.HtmlEncode(json) + "</pre>";
                    if (target.AbsolutePath == "/empty")
                        markup = "<p>No response here</p>";
                    else if (target.AbsolutePath == "/nested")
                        markup = "<iframe src='https://nested-frame-reader.invalid/code'></iframe>";

                    var stream = new MemoryStream(Encoding.UTF8.GetBytes("<!doctype html><html><body>" + markup + "</body></html>"));

                    frameStreams.Add(stream);
                    args.Response = core.Environment.CreateWebResourceResponse(stream, 200, "OK", "Content-Type: text/html; charset=utf-8");
                };

                Script("document.body.replaceChildren();const iframe=document.createElement('iframe');iframe.src='https://frame-reader.invalid/code';document.body.append(iframe)");
                WaitForFrame();
                RequirePatch(ReadUntilComplete(), "Cross-origin iframe patch through native candidate transport");
                var nativeFrame = nativeFrames.Last();
                Program.Pump(core.ExecuteScriptAsync("document.querySelector('iframe').contentDocument===null"));
                var inaccessible = core.ExecuteScriptAsync("document.querySelector('iframe').contentDocument===null");
                Program.Pump(inaccessible);
                if (inaccessible.Result != "true")
                    throw new Exception("The fixture is not genuinely cross-origin to its parent.");

                var nativeStatus = browser.GetType().GetProperty("LastDiffRead")!.GetValue(browser)!;
                var nativeMetadata = (string)nativeStatus.GetType().GetProperty("Metadata")!.GetValue(nativeStatus)!;
                using var nativeCounts = JsonDocument.Parse(nativeMetadata);
                if (nativeCounts.RootElement.GetProperty("nativeFrameDocuments").GetInt32() != 1
                    || nativeMetadata.Contains("frame-reader.invalid") || nativeMetadata.Contains("auth ✓"))
                    throw new Exception("Native frame diagnostics lost counts or exposed content/URLs.");

                Program.Pump(nativeFrame.ExecuteScriptAsync("const old=document.querySelector('pre'),next=old.cloneNode(true);next.hidden=true;old.replaceWith(next)"));
                RequirePatch(ReadUntilComplete(), "Collapsed code in a visible cross-origin frame");
                Program.Pump(nativeFrame.ExecuteScriptAsync("document.querySelector('pre').hidden=false"));

                Script("document.querySelector('iframe').hidden=true");
                if (ReadUntilComplete().Count != 0)
                    throw new Exception("Hidden cross-origin frame was scanned.");

                Script("document.querySelector('iframe').hidden=false;document.body.contentEditable='true'");
                if (ReadUntilComplete().Count != 0)
                    throw new Exception("Editable ancestor admitted a cross-origin preview.");

                Script("document.body.contentEditable='false'");
                Program.Pump(nativeFrame.ExecuteScriptAsync("document.querySelector('pre').textContent=" + JsonSerializer.Serialize(json.Replace(id, id.ToUpperInvariant()))));
                if (ReadUntilComplete().Count != 0)
                    throw new Exception("Wrong exact diffId escaped the native frame reader.");

                Program.Pump(nativeFrame.ExecuteScriptAsync("document.querySelector('pre').textContent=" + JsonSerializer.Serialize(json)));
                Program.Pump((Task)browser.GetType().GetMethod("BeginDiffWatchAsync")!.Invoke(browser, new[] { packet })!);
                if (ReadUntilComplete().Count != 0)
                    throw new Exception("An unchanged baseline child artifact was accepted.");

                Program.Pump(nativeFrame.ExecuteScriptAsync("document.querySelector('pre').textContent=" + JsonSerializer.Serialize(json + " ")));
                if (ReadUntilComplete().Count != 0)
                    throw new Exception("Whitespace outside the response replayed an unchanged baseline body.");

                Program.Pump(nativeFrame.ExecuteScriptAsync("const pre=document.querySelector('pre');pre.replaceWith(pre.cloneNode(true))"));
                RequirePatch(ReadUntilComplete(), "Identical edits in a later native container remain observable for repeat feedback");

                var largeDocument = nativeFrame.ExecuteScriptAsync("(()=>{document.body.replaceChildren();for(let i=0;i<7000;i++){const span=document.createElement('span');span.textContent='unrelated';document.body.append(span)}const pre=document.createElement('pre');pre.textContent=" + JsonSerializer.Serialize(json) + ";document.body.append(pre);return document.body.childElementCount})()");
                Program.Pump(largeDocument);
                if (largeDocument.Result != "7001")
                    throw new Exception("The large native snapshot fixture was not constructed.");
                Program.Pump((Task)browser.GetType().GetMethod("BeginDiffWatchAsync")!.Invoke(browser, new[] { packet })!);
                var snapshot = browser.GetType().GetProperty("LastDiffRead")!.GetValue(browser)!;
                var snapshotMetadata = (string)snapshot.GetType().GetProperty("Metadata")!.GetValue(snapshot)!;
                using var snapshotCounts = JsonDocument.Parse(snapshotMetadata);
                var snapshotRoot = snapshotCounts.RootElement;
                if (snapshotRoot.GetProperty("snapshotComplete").GetBoolean() == false
                    || snapshotRoot.GetProperty("snapshotNodes").GetInt64() < 14000
                    || snapshotRoot.GetProperty("snapshotSlices").GetInt64() < 2)
                    throw new Exception("Native initial snapshot did not finish all chunks or retain its completion diagnostics.");

                if (ReadUntilComplete().Count != 0)
                    throw new Exception("Old code beyond the first native snapshot chunk was imported as new.");

                Console.WriteLine("PASS Native initial snapshot completes beyond 14,000 nodes and logs its chunks before posting");

                var correctedPatch = patch.Replace("\nnew\n", "\ncorrected\n");
                var correctedResponse = json.Replace(patch, correctedPatch);
                Program.Pump(nativeFrame.ExecuteScriptAsync("document.querySelector('pre').textContent=" + JsonSerializer.Serialize(correctedResponse)));
                var heartbeats = 0;
                var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(10) };
                timer.Tick += (_, _) => heartbeats++;
                timer.Start();
                var discoveryClock = Stopwatch.StartNew();
                var singlePass = Read();
                timer.Stop();
                Console.WriteLine("DISCOVERY_TIMING " + discoveryClock.ElapsedMilliseconds + "ms UI ticks=" + heartbeats);
                if (singlePass.Contains(correctedPatch) == false || discoveryClock.Elapsed > TimeSpan.FromSeconds(10) || heartbeats == 0)
                    throw new Exception("A large changed frame was not found promptly in one asynchronous read.");

                Console.WriteLine("PASS Large changed frame completes in one read without two-second gaps and keeps native UI responsive");
                if (singlePass.Contains(correctedPatch) == false)
                    throw new Exception("A genuinely corrected native frame response was lost.");

                Console.WriteLine("PASS Native frame per-container observations, unchanged polling and new correction detection");
                var correctedContext = browser.GetType().GetMethod("GetReadContext")!.Invoke(browser, new object[] { id })!;
                var fresh = (IReadOnlyList<string>)correctedContext.GetType().GetProperty("NewCandidates")!.GetValue(correctedContext)!;
                if (fresh.Contains(correctedPatch) == false)
                    throw new Exception("New corrected response lost its candidate-specific observation.");

                Read();
                var unchangedContext = browser.GetType().GetMethod("GetReadContext")!.Invoke(browser, new object[] { id })!;
                if (((IReadOnlyList<string>)unchangedContext.GetType().GetProperty("NewCandidates")!.GetValue(unchangedContext)!).Count != 0)
                    throw new Exception("An unchanged artifact was marked as a new response.");

                Console.WriteLine("PASS Candidate-specific response observations survive native transport and distinguish unchanged reads");
                var siblingPatch = patch.Replace("\nnew\n", "\nsibling-change\n");
                var siblingResponse = json.Replace(patch, siblingPatch);
                Program.Pump(nativeFrame.ExecuteScriptAsync("const sibling=document.createElement('pre');sibling.id='fresh-sibling';sibling.textContent=" + JsonSerializer.Serialize(siblingResponse) + ";document.body.append(sibling)"));
                var siblingRead = Read();
                var siblingContext = browser.GetType().GetMethod("GetReadContext")!.Invoke(browser, new object[] { id })!;
                var siblingObservations = (IReadOnlyList<string>)siblingContext.GetType().GetProperty("NewCandidates")!.GetValue(siblingContext)!;
                if (siblingRead.Contains(correctedPatch) == false || siblingRead.Contains(siblingPatch) == false
                    || siblingObservations.Contains(siblingPatch) == false || siblingObservations.Contains(correctedPatch))
                    throw new Exception("A fresh sibling response contaminated the unchanged candidate's replay signal.");

                Program.Pump(nativeFrame.ExecuteScriptAsync("document.getElementById('fresh-sibling').remove()"));
                Console.WriteLine("PASS A new sibling code block marks only its own candidate, never the unchanged older patch");


                Script("document.querySelector('iframe').src='https://frame-reader.invalid/nested'");
                WaitForFrame("/nested");
                RequirePatch(ReadUntilComplete(), "Nested cross-origin native frame response");
                Program.Pump((Task)browser.GetType().GetMethod("StopDiffWatchAsync")!.Invoke(browser, new object[] { id })!);
                Program.Pump((Task)browser.GetType().GetMethod("RetryDiffWatchAsync")!.Invoke(browser, new[] { packet })!);
                RequirePatch(ReadUntilComplete(), "Native frame response after exact-request Restart");
                var reader = Program.Field(browser, "_frameReader");
                var readFrame = reader.GetType().GetMethod("ReadAsync")!;
                Program.Pump((Task)readFrame.Invoke(reader, new object[] { new { mode = "poll", id, recover = true }, CancellationToken.None })!);
                Script("document.querySelector('iframe').src='https://frame-reader.invalid/empty'");
                WaitForFrame("/empty");
                if (ReadUntilComplete().Count != 0)
                    throw new Exception("A navigated native frame leaked its previous candidate.");

                Script("document.querySelector('iframe').src='https://frame-reader.invalid/code'");
                WaitForFrame();
                RequirePatch(ReadUntilComplete(), "Native frame after navigation back to code");
                Program.Pump((Task)readFrame.Invoke(reader, new object[] { new { mode = "poll", id, recover = true }, CancellationToken.None })!);
                Script("document.querySelector('iframe').remove()");
                if (ReadUntilComplete().Count != 0)
                    throw new Exception("A detached native frame leaked its previous candidate.");

                Script("const pre=document.createElement('pre');pre.textContent=" + JsonSerializer.Serialize(json) + ";document.body.append(pre)");
                Console.WriteLine("PASS Native cross-origin/nested patch, parent DOM denial, exact ID, baseline changes, hidden/editable exclusions, navigation, detach, Restart and diagnostic privacy.");

                void WaitForFrame(string expectedPath = "/code")
                {
                    var deadline = Stopwatch.StartNew();
                    while (deadline.Elapsed < TimeSpan.FromSeconds(15))
                    {
                        foreach (var frame in nativeFrames.Where(item => item.IsDestroyed() == 0).ToArray())
                        {
                            var ready = frame.ExecuteScriptAsync("document.readyState==='complete'&&location.pathname===" + JsonSerializer.Serialize(expectedPath));
                            Program.Pump(ready);
                            if (ready.Result == "true")
                                return;
                        }

                        Program.Pump(Task.Delay(50));
                    }

                    throw new Exception("Private cross-origin frame did not become ready at " + expectedPath);
                }

                IReadOnlyList<string> ReadUntilComplete()
                {
                    for (var attempt = 0; attempt < 100; attempt++)
                    {
                        var values = Read();
                        var status = browser.GetType().GetProperty("LastDiffRead")!.GetValue(browser)!;
                        var phase = (string)status.GetType().GetProperty("Status")!.GetValue(status)!;
                        if (phase != "scanning")
                            return values;

                        Program.Pump(Task.Delay(25));
                    }

                    throw new Exception("Native frame scan did not finish its bounded pass.");
                }

                var diagnostic = browser.GetType().GetProperty("LastDiffRead")!.GetValue(browser)!;
                var metadata = JsonSerializer.Serialize(diagnostic.GetType().GetProperty("Metadata")!.GetValue(diagnostic));
                if (metadata.Contains("signature") || metadata.Contains("diff_auth") || metadata.Contains("auth ✓"))
                    throw new Exception("Link diagnostics exposed private download data.");

                Program.Pump((Task)browser.GetType().GetMethod("StopDiffWatchAsync")!.Invoke(browser, new object[] { id })!);
                Program.Pump((Task)browser.GetType().GetMethod("RetryDiffWatchAsync")!.Invoke(browser, new[] { packet })!);
                WaitForPatch("Restarted artifact watch");
                if (Environment.GetEnvironmentVariable("SCG_FRAME_ONLY") != "1")
                    Console.WriteLine("PASS Actual WebView reader discovers case/encoded links, uses URI-scoped authentication, reads blob/data, caches and restarts; diagnostics omit secrets.");

                const string otherId = "pair-other-game";
                var otherPacket = Program.Create("ProjectPacketDto", Array.Empty<string>(), "other prompt", "", otherId, "Other game");
                Program.Pump((Task)browser.GetType().GetMethod("BeginDiffWatchAsync")!.Invoke(browser, new[] { otherPacket })!);
                Script("document.body.replaceChildren();for(const text of " + JsonSerializer.Serialize(new[] { json, json.Replace(id, otherId) })
                    + "){const pre=document.createElement('pre');pre.textContent=text;document.body.append(pre)}");
                RequirePatch(ReadUntilComplete(), "First game after second game arms the same provider browser");
                var otherRead = (Task)browser.GetType().GetMethod("ReadDiffCandidatesAsync")!.Invoke(browser, new object[] { otherId, CancellationToken.None })!;
                Program.Pump(otherRead);
                RequirePatch((IReadOnlyList<string>)otherRead.GetType().GetProperty("Result")!.GetValue(otherRead)!, "Second game on the shared provider browser");
                Program.Pump((Task)browser.GetType().GetMethod("StopDiffWatchAsync")!.Invoke(browser, new object[] { otherId })!);
                RequirePatch(ReadUntilComplete(), "Stopping another game's listener preserves the original listener");
                Console.WriteLine("PASS Independent stable bindings share one retained provider page and stop independently.");
                Script("window.savedTreeWalker=document.createTreeWalker;document.createTreeWalker=()=>{throw new Error('fixture scanner failure')}");

                try
                {
                    Read();
                    throw new Exception("A JavaScript scanner failure became an empty result.");
                }
                catch (InvalidOperationException error) when (error.Message.Contains("fixture scanner failure"))
                {
                    if (error.Data["javascriptException"] is not string stack || stack.Contains("stack") == false)
                        throw new Exception("JavaScript error lost its detailed evidence.");

                    Console.WriteLine("PASS Native scanner errors retain JavaScript name, message and stack instead of reporting waiting");
                }
                finally
                {
                    Script("document.createTreeWalker=window.savedTreeWalker;delete window.savedTreeWalker");
                }


                Script("window['__gameStudioPendingDiff:" + id + "'].id='foreign-request'");
                var lost = (Task<string>)readFrame.Invoke(reader, new object[] { new { mode = "poll", id, recover = true }, CancellationToken.None })!;
                Program.Pump(lost);
                using var lostReply = JsonDocument.Parse(lost.Result);
                if (lostReply.RootElement.GetProperty("status").GetString() != "lost")
                    throw new Exception("Native frame aggregation hid lost top-level request identity.");

                Console.WriteLine("PASS Native aggregation preserves lost top-level request identity.");

                // Hold the real script queue so the transition always wins, even on a fast machine.
                var scriptGate = (SemaphoreSlim)Program.Field(Program.Field(browser, "_responseReader"), "_gate");
                // Losing selection while the native reader is occupied must suppress the user gesture.
                var selected = true;
                Func<bool> stillSelected = () => selected;
                if (!scriptGate.Wait(0))
                    throw new InvalidOperationException("A previous script was still running.");

                Task switching;

                try
                {
                    switching = (Task)manual.Invoke(browser, new object[] { packet, CancellationToken.None, stillSelected })!;
                    if (switching.IsCompleted)
                        throw new Exception("The explicit read never queued.");

                    selected = false;
                }
                finally
                {
                    scriptGate.Release();
                }

                try
                {
                    Program.Pump(switching);
                    throw new Exception("A queued gesture survived a game switch.");
                }
                catch (InvalidOperationException error) when (error.Message.Contains("before reading its code", StringComparison.Ordinal))
                {
                    Console.WriteLine("PASS Changing selection prevents a queued page action before dispatch.");
                }

                void RejectDelayedPoll(Action interrupt, string reason, bool listenerSurvives = false)
                {
                    Program.Pump((Task)browser.GetType().GetMethod("RetryDiffWatchAsync")!.Invoke(browser, new[] { packet })!);
                    if (!scriptGate.Wait(0))
                        throw new InvalidOperationException("A previous script was still running.");

                    Task<IReadOnlyList<string>> pending;

                    try
                    {
                        pending = (Task<IReadOnlyList<string>>)browser.GetType().GetMethod("ReadDiffCandidatesAsync")!
                            .Invoke(browser, new object[] { id, CancellationToken.None })!;

                        if (pending.IsCompleted)
                            throw new InvalidOperationException("The poll never queued.");

                        interrupt();
                        // The waiting caller must settle before the native slot becomes available.
                        Program.Pump(Task.WhenAny(pending));
                    }
                    finally
                    {
                        scriptGate.Release();
                    }

                    if (listenerSurvives)
                    {
                        if (pending.GetAwaiter().GetResult().Count != 0)
                            throw new Exception("Navigation returned candidates from the previous document.");
                    }
                    else if (!pending.IsCanceled)
                        throw new Exception("The stopped poll was not cancelled after " + reason, pending.Exception);

                    if (browser.GetType().GetMethod("GetReadContext")!.Invoke(browser, new object[] { id }) != null)
                        throw new Exception("Stale response evidence survived " + reason);

                    Console.WriteLine("PASS Queued poll discarded after " + reason);
                }

                RejectDelayedPoll(() => Program.Pump((Task)browser.GetType().GetMethod("StopDiffWatchAsync")!
                    .Invoke(browser, new object[] { id })!), "stopping a listener");
                RejectDelayedPoll(() => LoadFixture(core.Reload), "same-address reload", listenerSurvives: true);
                Read();
                if (browser.GetType().GetMethod("GetReadContext")!.Invoke(browser, new object[] { id }) == null)
                    throw new Exception("The listener failed to resume after navigation.");

                // This time start the actual native action, then close before pumping its reply.
                var capturing = CheckPage(packet);
                if (capturing.IsCompleted || scriptGate.CurrentCount != 0)
                    throw new Exception("The native capture did not start.");

                browser.GetType().GetMethod("CloseBrowser")!.Invoke(browser, null);
                Program.Pump(capturing);
                if (!capturing.Result.Contains("no longer available", StringComparison.Ordinal)
                    || browser.GetType().GetMethod("GetReadContext")!.Invoke(browser, new object[] { id }) != null)
                    throw new Exception("Closed browser retained a capture or stale evidence.");

                Console.WriteLine("PASS Reload resumes listening and closing during an active native capture discards its reply.");

                void Script(string script)
                {
                    Program.Pump(core.ExecuteScriptAsync("(()=>{" + script + "})()"));
                }

                void RequireOrigin(string candidate, string expected)
                {
                    var context = browser.GetType().GetMethod("GetReadContext")!.Invoke(browser, new object[] { id })!;
                    var origins = (IReadOnlyDictionary<string, string>)context.GetType().GetProperty("Origins")!.GetValue(context)!;
                    if (origins.GetValueOrDefault(candidate) != expected
                        || string.IsNullOrWhiteSpace((string)context.GetType().GetProperty("ReadId")!.GetValue(context)!))
                        throw new Exception(
                            "A completed read lost its exact candidate origin or correlation identity.");

                    if (browser.GetType().GetMethod("GetReadContext")!.Invoke(browser, new object[] { "other-binding" }) != null)
                        throw new Exception(
                            "Read provenance leaked into a different game-agent binding.");

                    Console.WriteLine("PASS Read context identifies " + expected + " independently of other acquisitions.");
                }

                void WaitForPatch(string label)
                {
                    var deadline = Stopwatch.StartNew();
                    while (deadline.Elapsed < TimeSpan.FromSeconds(15))
                    {
                        var values = Read();
                        if (values.Contains(patch) || values.Contains(json))
                        {
                            RequirePatch(values, label);
                            return;
                        }
                        Program.Pump(Task.Delay(20));
                    }
                    throw new Exception(label + " was not received.");
                }

                IReadOnlyList<string> Read()
                {
                    var read = (Task)browser.GetType().GetMethod("ReadDiffCandidatesAsync")!.Invoke(browser, new object[] { id, CancellationToken.None })!;
                    Program.Pump(read, 45);

                    return (IReadOnlyList<string>)read.GetType().GetProperty("Result")!.GetValue(read)!;
                }

                static void RequirePatch(IReadOnlyList<string> candidates, string label)
                {
                    if (candidates.Contains(patch) == false && candidates.Contains(json) == false)
                        throw new Exception(label + " was not returned for canonical validation.");

                    Console.WriteLine("PASS " + label);
                }
            }
            catch (Exception error)
            {
                // Preserve the primary assertion if native teardown also fails.
                Console.WriteLine("FIXTURE_FAILURE " + error);
                var status = browser.GetType().GetProperty("LastDiffRead")!.GetValue(browser);
                if (status == null)
                    throw;
                Console.WriteLine("FIXTURE_STATUS " + status.GetType().GetProperty("Metadata")!.GetValue(status));
                var frameReader = Program.Field(browser, "_frameReader");
                var registry = (System.Collections.IDictionary)Program.Field(frameReader, "_frames");
                foreach (System.Collections.DictionaryEntry item in registry)
                {
                    var entry = item.Value!;
                    Console.WriteLine("FIXTURE_FRAME " + JsonSerializer.Serialize(new
                    {
                        depth = entry.GetType().GetProperty("Depth")!.GetValue(entry),
                        version = entry.GetType().GetProperty("Version")!.GetValue(entry),
                        parentVersion = entry.GetType().GetProperty("ParentVersion")!.GetValue(entry),
                        ready = entry.GetType().GetProperty("Ready")!.GetValue(entry),
                        sources = entry.GetType().GetProperty("Sources")!.GetValue(entry)
                    }));
                }

                throw;
            }
            finally
            {
                browser.GetType().GetMethod("CloseBrowser")!.Invoke(browser, null);
                window.Close();
                foreach (var stream in frameStreams)
                    stream.Dispose();

                slowRelease.TrySetResult(true);
                server.Close();
                Program.Pump(serving);
            }
        }
    }
}
