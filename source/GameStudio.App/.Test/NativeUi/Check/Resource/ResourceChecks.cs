using System;
using System.Collections;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using GameStudio.Core.Response;
using GameStudio.Engine;
using Microsoft.Web.WebView2.Core;

namespace GameStudio.App.NativeUiTests
{
    internal static class ResourceChecks
    {
        public static void RunPicker()
        {
            var root = Path.Combine(AppContext.BaseDirectory, "resource-picker-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            var library = new ResourceLibraryStore(root);
            var id = "resource-" + Guid.NewGuid().ToString("N");
            var staging = library.CreateStagingAsync(id, CancellationToken.None);
            Program.Pump(staging);
            File.WriteAllText(Path.Combine(staging.Result, "story.txt"), "Private resource picker fixture.");
            var prepared = library.CompleteCaptureAsync(id, "Fixture", "Offline", "story.txt", CancellationToken.None);
            Program.Pump(prepared);
            using var bitmap = new SkiaSharp.SKBitmap(64, 42);
            bitmap.Erase(SkiaSharp.SKColors.SteelBlue);
            using var encoded = bitmap.Encode(SkiaSharp.SKEncodedImageFormat.Png, 100);
            var png = encoded.ToArray();
            Program.Pump(new ResourcePreviewStore(prepared.Result).SaveAsync(png, png));

            try
            {
                VerifyPicker(prepared.Result);
            }
            finally
            {
                Program.Pump(library.DiscardAsync(id));
            }
        }

        public static void Run()
        {
            var root = Path.Combine(AppContext.BaseDirectory, "resource-fixture-" + Guid.NewGuid().ToString("N"));
            FixtureFolders.Directories(root);
            Directory.CreateDirectory(root);
            var files = Program.Create("ProjectFilesProxy", root, true);
            var project = Program.Create("ProjectSessionView", files);
            var browser = (Control)Program.Create("BrowserView", "resource-fixture-" + Guid.NewGuid().ToString("N"));
            var owner = new Window { Width = 1450, Height = 880, Position = new PixelPoint(-3000, 30), ShowActivated = false, Content = browser };
            owner.Show();
            object? session = null;

            try
            {
                Program.Pump((Task)Property(browser, "WhenInitialized"), 30);
                var core = ((CoreWebView2Controller)Program.Field(browser, "_controller")).CoreWebView2;
                core.AddWebResourceRequestedFilter("https://resource-fixture.invalid/*", CoreWebView2WebResourceContext.All);

                core.WebResourceRequested += (_, args) => args.Response = core.Environment.CreateWebResourceResponse(
                    new MemoryStream(Encoding.UTF8.GetBytes("<!doctype html><body><textarea placeholder='Message'></textarea><main></main></body>")),
                    200, "OK", "Content-Type: text/html; charset=utf-8");

                Call(browser, "ConfigureAiOrigins", new Uri("https://resource-fixture.invalid/"), new Uri("https://resource-fixture.invalid/"));
                var navigation = new TaskCompletionSource();
                core.NavigationCompleted += (_, _) => navigation.TrySetResult();
                Call(browser, "Navigate", new Uri("https://resource-fixture.invalid/"));
                Program.Pump(navigation.Task);
                var id = "resource-" + Guid.NewGuid().ToString("N");
                var library = new ResourceLibraryStore(Path.Combine(root, "Workspace"));

                session = Program.Create("ResourceRequestSession", project, browser, library, "Fixture", "Collect this game", "Launch prompt", id,
                    Program.Create("AppLog", (string)Program.Field(library, "_root")));

                var packet = Property(session, "Packet");
                Program.Pump((Task)Call(browser, "BeginDiffWatchAsync", packet)!);
                var downloads = VerifyDownloadsAsync(browser, core, id, root);
                Program.Pump(downloads, 30);
                Program.Pump(ResourceAttachmentChecks.RunAsync(browser, core, id, root), 45);
                var activities = Property(project, "Activities");
                Call(activities, "Begin", id, "Fixture", "Workspace", "Collect this game");
                Call(session, "Start");
                var game = "<!doctype html><html><body style='background:#16372a;color:white'><h1>Resource game</h1><button onclick='this.textContent=\"Played\"'>Play</button><script>window.resourcePlayed=true</script></body></html>";
                var body = "NAME: Resource game\nDESCRIPTION: A playable fixture.\nPAYLOAD: INLINE\nFILENAME: game.html\nCONTENT:\n" + game + "\n";
                var marked = "GAMESTUDIO_RESOURCE_BEGIN:" + id + "\n" + body + "GAMESTUDIO_RESOURCE_END:" + id;
                Program.Pump(core.ExecuteScriptAsync("document.querySelector('main').innerHTML='<pre><code></code></pre>';document.querySelector('code').textContent=" + JsonSerializer.Serialize(marked)));
                Program.Pump((Task)Property(session, "Completion"), 20);
                var bundle = (ResourceBundleDto)Property(session, "Bundle");
                Check(File.ReadAllText(bundle.Files[0].Path) == game + "\n", "Expanded Resource code blocks are detected through the actual WebView2 reader");
                Check((int)Property(activities, "PatchActiveCount") == 0 && (int)Property(activities, "ActiveCount") == 1, "Ready resources remain active without locking patch history");
                Call(activities, "ClearInactive");
                Check(((IEnumerable)Call(activities, "Snapshot")!).Cast<object>().Count() == 1, "Clear finished preserves unsaved resources");
                var opening = OpenPreview(owner, bundle, session);
                Program.Pump(Task.Delay(300));
                var dialog = owner.OwnedWindows.Single();
                OverlayLoadingChecks.WaitReady(dialog);
                var resourceName = dialog.GetVisualDescendants().OfType<TextBox>().Single(input => AutomationProperties.GetAutomationId(input) == "ResourceNameInput");
                resourceName.Text = "Updated resource name";
                Program.Pump(Task.Delay(40));
                Check(dialog.GetVisualDescendants().OfType<TextBlock>().Single(text => AutomationProperties.GetAutomationId(text) == "ResourceNameHeading").Text == "Updated resource name",
                    "The Resource heading follows Name edits without changing internal filenames");
                resourceName.Text = bundle.Name;
                var preview = dialog.GetVisualDescendants().OfType<Control>().Single(control => control.GetType().Name == "BrowserView");
                Program.Pump((Task)Property(preview, "WhenInitialized"), 30);
                var previewCore = ((CoreWebView2Controller)Program.Field(preview, "_controller")).CoreWebView2;
                string result = "";
                for (var attempt = 0; attempt < 80 && result != "true"; attempt++)
                {
                    Program.Pump(Task.Delay(50));
                    var script = previewCore.ExecuteScriptAsync("!!document.querySelector('iframe')");
                    Program.Pump(script);
                    result = script.Result;
                }
                Check(result == "true" && previewCore.Settings.IsWebMessageEnabled == false, "HTML resources render in a browser with no native bridge");
                // The overlay takes its own screenshot after first paint. Wait for publication
                // before asking the same browser for the two comparison frames below.
                var initialIcon = Path.Combine(bundle.Directory, ResourcePreviewStore.IconName);
                var deadline = DateTime.UtcNow.AddSeconds(10);
                while (File.Exists(initialIcon) == false && DateTime.UtcNow < deadline)
                    Program.Pump(Task.Delay(25));

                Check(File.Exists(initialIcon), "First paint publishes an icon before the user closes the resource");

                var tree = previewCore.CallDevToolsProtocolMethodAsync("Page.getFrameTree", "{}");
                Program.Pump(tree);
                using var parsed = JsonDocument.Parse(tree.Result);
                var frame = parsed.RootElement.GetProperty("frameTree").GetProperty("childFrames")[0].GetProperty("frame").GetProperty("id").GetString();
                var world = previewCore.CallDevToolsProtocolMethodAsync("Page.createIsolatedWorld", JsonSerializer.Serialize(new { frameId = frame, worldName = "ResourceTest" }));
                Program.Pump(world);
                using var parsedWorld = JsonDocument.Parse(world.Result);
                var context = parsedWorld.RootElement.GetProperty("executionContextId").GetInt32();

                var play = previewCore.CallDevToolsProtocolMethodAsync("Runtime.evaluate", JsonSerializer.Serialize(new
                {
                    contextId = context, expression = "document.querySelector('button').click();document.querySelector('button').textContent", returnByValue = true
                }));

                Program.Pump(play);
                Check(play.Result.Contains("Played", StringComparison.Ordinal), "The collected game is actually playable in the sandboxed preview");
                var capture = (Task<byte[]>)Call(preview, "CaptureScreenshotAsync")!;
                Program.Pump(capture);
                File.WriteAllBytes(Path.Combine(AppContext.BaseDirectory, "resource-game-preview.png"), capture.Result);
                MainResourceChecks.ActivateFixture(dialog);
                var progress = (Popup)Program.Create("ResourcePreviewProgressView", "Saving preview\u2026", "ResourcePreviewSaving");
                Program.Pump((Task)Call(progress, "ShowAsync", preview)!);
                Check(progress.IsOpen && progress.Child!.GetVisualDescendants().OfType<TextBlock>().Any(text => text.Text == "Saving preview\u2026"),
                    "Saving preview displays the existing spinner in a native popup");
                var whileSaving = (Task<byte[]>)Call(preview, "CaptureScreenshotAsync")!;
                Program.Pump(whileSaving);
                using (var before = SkiaSharp.SKBitmap.Decode(capture.Result))
                using (var during = SkiaSharp.SKBitmap.Decode(whileSaving.Result))
                    Check(before.GetPixel(before.Width / 2, before.Height / 2) == during.GetPixel(during.Width / 2, during.Height / 2),
                        "Saving preview spinner stays outside the captured WebView image");
                Call(progress, "Hide");
                var filesList = dialog.GetVisualDescendants().OfType<ListBox>().SingleOrDefault(list => AutomationProperties.GetAutomationId(list) == "ResourceFiles");
                if (bundle.Files.Count == 1)
                    Check(filesList == null && dialog.GetVisualDescendants().OfType<Control>().Any(c => AutomationProperties.GetAutomationId(c) == "ResourceSingleFile"), "Single file uses compact heading");
                else
                    ThemeChecks.CheckSelected((ListBoxItem)filesList!.ContainerFromIndex(filesList.SelectedIndex)!);
                Save(dialog, "resource-overlay.png");
                var previewSurface = dialog.GetVisualDescendants().OfType<Border>().Single(border => AutomationProperties.GetAutomationId(border) == "ResourcePreviewSurface");
                Check(Math.Abs(previewSurface.Bounds.Height - (owner.ClientSize.Height - 48)) < 2,
                    "Resource review uses the available container height");

                var actionButtons = dialog.GetVisualDescendants().OfType<Button>().Where(button => button.Content is StackPanel panel
                    && panel.Children.OfType<TextBlock>().Any(text => text.Text is "Cancel" or "Save & close")).ToArray();

                Check(actionButtons.Length == 2 && Math.Abs(actionButtons[0].Bounds.Width - actionButtons[1].Bounds.Width) <= 1,
                    "Resource footer actions share the width equally");
                dialog.Close();
                dialog.Close();
                Program.Pump(opening);
                Check(Outcome(opening) == "Closed" && Directory.Exists(bundle.Directory), "Closing the review keeps the staged resource");
                Check(File.Exists(Path.Combine(bundle.Directory, ResourcePreviewStore.SnapshotName))
                    && File.Exists(Path.Combine(bundle.Directory, ResourcePreviewStore.IconName)), "Closing a played resource captures its current preview and a compact icon before teardown");
                File.Copy(Path.Combine(bundle.Directory, ResourcePreviewStore.SnapshotName), Path.Combine(AppContext.BaseDirectory, "resource-captured.snap.png"), true);
                File.Copy(Path.Combine(bundle.Directory, ResourcePreviewStore.IconName), Path.Combine(AppContext.BaseDirectory, "resource-captured.icon.png"), true);
                using (var thumbnail = new Bitmap(Path.Combine(bundle.Directory, ResourcePreviewStore.IconName)))
                    Check(thumbnail.PixelSize.Width <= 256 && thumbnail.PixelSize.Height <= 256, "Resource icons fit the bounded 256-pixel thumbnail size");

                opening = OpenPreview(owner, bundle, session);
                Program.Pump(Task.Delay(200));
                dialog = owner.OwnedWindows.Single();
                OverlayLoadingChecks.WaitReady(dialog);
                var save = dialog.GetVisualDescendants().OfType<Button>().Single(button => button.Content is StackPanel panel && panel.Children.OfType<TextBlock>().Any(text => text.Text == "Save & close"));
                save.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Program.Pump(opening);
                Check(Outcome(opening) == "Saved" && File.Exists(Path.Combine(root, "Workspace", "resource", "Resource game", "game.html")), "Preview Save publishes the resource to the global library");
                Check(Directory.Exists(bundle.Directory) == false, "Successful save releases staging");
                var saved = library.ListAsync("", CancellationToken.None);
                Program.Pump(saved);
                Check(File.Exists(Path.Combine(saved.Result.Single().Directory, ResourcePreviewStore.SnapshotName))
                    && saved.Result.Single().Files.Count == 1, "Preview Save carries its screenshot into the library without adding upload payloads");
                VerifyPicker(saved.Result.Single());
                var previewContent = Program.Create("ResourcePreviewContent", saved.Result.Single());
                var address = (Uri)Property(previewContent, "Address");

                var denied = (Task)Call(previewContent, "ReadAsync", new Uri(address, "files/../.resource.json").AbsoluteUri,
                    "GET", null!, CancellationToken.None)!;

                Program.Pump(denied);
                var deniedResponse = Property(denied, "Result");
                Check((int)Property(deniedResponse, "Status") == 404, "Preview transport cannot expose metadata or arbitrary paths");
                ((Stream)Property(deniedResponse, "Body")).Dispose();
                foreach (var name in new[] { ResourcePreviewStore.IconName, ResourcePreviewStore.SnapshotName })
                {
                    var read = (Task)Call(previewContent, "ReadAsync", new Uri(address, "files/" + name).AbsoluteUri,
                        "GET", null!, CancellationToken.None)!;

                    Program.Pump(read);
                    var response = Property(read, "Result");
                    Check((int)Property(response, "Status") == 404, "Preview metadata stays outside the resource's served payload: " + name);
                    ((Stream)Property(response, "Body")).Dispose();
                }
                Program.Pump(((IAsyncDisposable)previewContent).DisposeAsync().AsTask());
                Program.Pump(VerifyMediaAsync(library), 60);
                Program.Pump(VerifyMultipleFilesAsync(project, browser, core, library), 25);
                Console.WriteLine("PASS Resource native acquisition, playable preview, dismissal, save and history separation.");
            }
            finally
            {
                foreach (var dialog in owner.OwnedWindows.ToArray())
                    dialog.Close();
                if (session is IAsyncDisposable lifetime)
                    Program.Pump(lifetime.DisposeAsync().AsTask());
                Call(browser, "CloseBrowser");
                owner.Close();
                ((IDisposable)files).Dispose();
                ((IDisposable)Property(project, "ActivityPane")).Dispose();
                ((IDisposable)Property(project, "Inventory")).Dispose();
                if (Path.GetFullPath(root).StartsWith(Path.GetFullPath(AppContext.BaseDirectory), StringComparison.OrdinalIgnoreCase) == false)
                    throw new InvalidOperationException(
                        "Resource fixture cleanup escaped its directory.");
                Directory.Delete(root, true);
            }
        }

        private static async Task VerifyMultipleFilesAsync(object project, Control browser, CoreWebView2 core, ResourceLibraryStore library)
        {
            var id = "resource-" + Guid.NewGuid().ToString("N");

            var session = Program.Create("ResourceRequestSession", project, browser, library, "Fixture", "Collect two files", "Launch", id,
                Program.Create("AppLog", (string)Program.Field(library, "_root")));

            await using var lifetime = (IAsyncDisposable)session;
            var activities = Property(project, "Activities");
            Call(activities, "Begin", id, "Fixture", "Workspace", "Collect two files");

            await (Task)Call(browser, "BeginDiffWatchAsync", Property(session, "Packet"))!;
            Call(session, "Start");
            var first = Convert.ToBase64String(Encoding.UTF8.GetBytes("First file"));
            var second = Convert.ToBase64String(new byte[] { 0, 255, 13, 10 });

            var body = "NAME: Two files\nDESCRIPTION: A two-file bundle\nPAYLOAD: DOWNLOAD\nFILE: first.txt\nURL: data:text/plain;base64," + first
                + "\nFILE: second.bin\nURL: data:application/octet-stream;base64," + second + "\n";

            var marked = "GAMESTUDIO_RESOURCE_BEGIN:" + id + "\n" + body + "GAMESTUDIO_RESOURCE_END:" + id;

            await core.ExecuteScriptAsync("document.querySelector('code').textContent=" + JsonSerializer.Serialize(marked));

            await (Task)Property(session, "Completion");
            var bundle = (ResourceBundleDto)Property(session, "Bundle");
            Check(bundle.Files.Count == 2 && File.ReadAllText(bundle.Files[0].Path) == "First file"
                && File.ReadAllBytes(bundle.Files[1].Path).SequenceEqual(new byte[] { 0, 255, 13, 10 }),
                "One Resource activity waits for every listed file and retains them together as one bundle");

            await Task.WhenAll(lifetime.DisposeAsync().AsTask(), lifetime.DisposeAsync().AsTask());
            Check(Directory.Exists(bundle.Directory) == false, "Overlapping discard and shutdown drain once and remove unsaved staging cleanly");
        }

        private static void VerifyPicker(ResourceBundleDto seed)
        {
            var picker = (Control)Program.Create("ResourcePickerView");
            var window = new Window { Width = 1100, Height = 700, Position = new PixelPoint(-3000, 30), ShowActivated = false, Content = picker };
            window.Show();

            try
            {
                var bundles = Enumerable.Range(0, 1001).Select(number => (ResourceBundleDto)Activator.CreateInstance(
                    typeof(ResourceBundleDto), BindingFlags.Instance | BindingFlags.NonPublic, null,
                    new object[] { seed.Id, "Item " + number, "Description", seed.Agent, seed.CreatedAt, seed.Directory, seed.Scope, seed.Files, seed.IsStartingPoint }, null)!).ToArray();

                Call(picker, "Show", (object)bundles);
                Program.Pump(Task.Delay(50));
                var rows = (StackPanel)Program.Field(picker, "_localRows");
                var globals = (StackPanel)Program.Field(picker, "_globalRows");
                var shown = new[] { rows, globals };
                Check(shown.Sum(column => column.Children.Count) <= 204, "Large resource libraries render only a bounded set of matching rows");
                var until = DateTime.UtcNow.AddSeconds(10);
                while (shown.SelectMany(column => column.GetVisualDescendants()).OfType<Image>().Any() == false && DateTime.UtcNow < until)
                    Program.Pump(Task.Delay(30));
                Check(shown.SelectMany(column => column.GetVisualDescendants()).OfType<Image>().Any(), "The Resources dropdown displays saved preview thumbnails");
                var filter = (TextBox)Program.Field(picker, "_filter");
                filter.Text = "Item 1000";
                Program.Pump(Task.Delay(40));
                Check(shown.SelectMany(column => column.GetVisualDescendants()).OfType<TextBlock>().Any(text => text.Text == "Item 1000"), "Resource search can find older entries beyond the initial display bound");
                ResourceBundleDto Item(string name, string scope)
                    => (ResourceBundleDto)Activator.CreateInstance(typeof(ResourceBundleDto), BindingFlags.Instance | BindingFlags.NonPublic,
                        null, new object[] { seed.Id, name, "Private fixture", seed.Agent, seed.CreatedAt, seed.Directory, scope, seed.Files, false }, null)!;

                var local = Item("Implementation plan for the next village scene", "Fixture game");
                var shared = Item("Shared story outline", "Global");
                var mixed = new[] { shared, local, Item("Shared prototype", "Global") };
                Call(picker, "Show", (object)mixed);
                Program.Pump(Task.Delay(100));
                var opener = Program.Field(picker, "_open");
                var popup = (Popup)Program.Field(opener, "_popup");
                var body = (Border)popup.Child!;
                Check(rows.GetVisualDescendants().OfType<TextBlock>().Any(text => text.Text == local.Name)
                    && globals.GetVisualDescendants().OfType<TextBlock>().Any(text => text.Text == shared.Name),
                    "Unsorted resources stay in their own game/global columns");
                Check(rows.TranslatePoint(default, body)!.Value.X < globals.TranslatePoint(default, body)!.Value.X,
                    "Game is left of Global");
                var headings = body.GetVisualDescendants().OfType<TextBlock>().Where(text => text.Text is "Game" or "Global").ToArray();
                Check(headings.Length == 2 && headings.All(text => text.FontSize == 15 && text.FontWeight == FontWeight.SemiBold),
                    "Both permanent scope headings use the stronger shared typography");
                Check(body.GetVisualDescendants().OfType<Border>().Any(border => AutomationProperties.GetAutomationId(border) == "ResourceScopeDivider" && border.Bounds.Height > 40),
                    "A themed vertical divider separates the scope columns");
                Check(body.Bounds.Width > 800, "Resource popup uses the wider available owner space");
                var eye = body.GetVisualDescendants().OfType<Button>().First(button => AutomationProperties.GetName(button)?.StartsWith("Preview ", StringComparison.Ordinal) == true);
                Check(eye.Content is Viewbox && eye.Bounds.Width == 32 && eye.Bounds.Height == 32,
                    "Preview is a compact accessible eye icon button");
                var row = (Grid)eye.Parent!;
                var centre = eye.TranslatePoint(new Point(0, eye.Bounds.Height / 2), row)!.Value.Y;
                Check(Math.Abs(centre - row.Bounds.Height / 2) <= 1, "Eye action is vertically centred beside its resource card");
                RenderPopup("resource-picker-columns.png");
                window.Width = 580;
                Program.Pump(Task.Delay(60));
                ((Button)opener).GetType().GetMethod("CloseMenu")!.Invoke(opener, null);
                ((Button)opener).GetType().GetMethod("OpenMenu")!.Invoke(opener, null);
                Program.Pump(Task.Delay(60));
                Check(body.Bounds.Width <= window.ClientSize.Width - 20, "Wide resource popup remains bounded to a narrower owner");
                RenderPopup("resource-picker-columns-narrow.png");
                filter.Text = "Shared";
                Program.Pump(Task.Delay(40));
                Check(Contains(rows, "No matching resources.") && Contains(globals, shared.Name),
                    "Filtering one populated scope empty leaves the other scope's matches visible");
                filter.Text = "not present anywhere";
                Program.Pump(Task.Delay(40));
                Check(Contains(rows, "No matching resources.") && Contains(globals, "No matching resources."),
                    "Both populated columns identify filter-empty results");
                Call(picker, "Show", (object)new[] { local });
                filter.Text = "not present anywhere";
                Program.Pump(Task.Delay(40));
                Check(Contains(rows, "No matching resources.") && Contains(globals, "No global resources."),
                    "An empty library is distinguished from a filtered populated library");
                RenderPopup("resource-picker-filter-empty.png");
                Call(picker, "Show", (object)Array.Empty<ResourceBundleDto>());
                Check(Contains(rows, "No resources for this game.") && Contains(globals, "No global resources."),
                    "Both scopes state clearly when they contain no resources");
                RenderPopup("resource-picker-empty.png");
                ResourceBundleDto? previewed = null;
                picker.GetType().GetEvent("PreviewRequestedEvt")!.AddEventHandler(picker, new Action<ResourceBundleDto>(bundle => previewed = bundle));
                Call(picker, "Show", (object)mixed);
                body.GetVisualDescendants().OfType<Button>().Single(button => AutomationProperties.GetName(button) == "Preview " + shared.Name)
                    .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Check(ReferenceEquals(previewed, shared) && popup.IsOpen == false, "Eye action previews its exact resource and dismisses the popup");

                void RenderPopup(string filename)
                {
                    body.UpdateLayout();
                    using var render = new RenderTargetBitmap(new PixelSize((int)Math.Ceiling(body.Bounds.Width), (int)Math.Ceiling(body.Bounds.Height)));
                    render.Render(body);
                    render.Save(Path.Combine(AppContext.BaseDirectory, filename));
                }

                static bool Contains(Control column, string text)
                    => column.GetVisualDescendants().OfType<TextBlock>().Any(label => label.Text == text);

                Call(picker, "Reset");
            }
            finally
            {
                window.Close();
            }
        }

        private static async Task VerifyDownloadsAsync(Control browser, CoreWebView2 core, string id, string root)
        {
            var blobText = await core.ExecuteScriptAsync("URL.createObjectURL(new Blob([new Uint8Array(400000).map((_,i)=>i%251)],{type:'application/octet-stream'}))");
            var blob = new Uri(JsonSerializer.Deserialize<string>(blobText)!);
            var destination = Path.Combine(root, "blob.bin");

            await (Task)Call(browser, "DownloadResourceAsync", id, blob, destination, 500000L, CancellationToken.None)!;
            Check(File.ReadAllBytes(destination).SequenceEqual(Enumerable.Range(0, 400000).Select(number => (byte)(number % 251))), "Blob downloads stream multiple binary chunks without text conversion");
            var reachedCookie = "";
            var expected = Enumerable.Range(0, 1024).Select(number => (byte)(number % 256)).ToArray();
            FixtureHttpServer? endpoint = null;

            await using var server = endpoint = new FixtureHttpServer((path, cookie) =>
            {
                if (path == "/start")
                    return new FixtureHttpResponseDto(302, "text/plain", Array.Empty<byte>(),
                        "Location: http://localhost:" + endpoint!.Address.Port + "/binary\r\n");
                if (path == "/binary")
                {
                    reachedCookie = cookie;

                    return new FixtureHttpResponseDto(200, "application/octet-stream", expected);
                }
                if (path == "/script")
                    return new FixtureHttpResponseDto(200, "text/html", Encoding.UTF8.GetBytes(
                        "<!doctype html><html><head><script>location.href='/binary';</script></head></html>"));

                return new FixtureHttpResponseDto(404, "text/plain", Array.Empty<byte>());
            });

            var address = server.Address;
            core.CookieManager.AddOrUpdateCookie(core.CookieManager.CreateCookie("first", "one", "127.0.0.1", "/"));
            core.CookieManager.AddOrUpdateCookie(core.CookieManager.CreateCookie("second", "two", "localhost", "/"));
            var file = Path.Combine(root, "http.bin");

            await (Task)Call(browser, "DownloadResourceAsync", id, new Uri(address, "/start"), file, 2048L, CancellationToken.None)!;
            Check(File.ReadAllBytes(file).SequenceEqual(expected), "HTTP redirects preserve binary download bytes");
            Check(reachedCookie.Contains("second=two", StringComparison.Ordinal) && reachedCookie.Contains("first=one", StringComparison.Ordinal) == false, "Redirects obtain cookies for each target without forwarding the previous host's cookie");
            var scripted = Path.Combine(root, "script.bin");

            await (Task)Call(browser, "DownloadResourceAsync", id, new Uri(address, "/script"), scripted, 2048L, CancellationToken.None)!;
            Check(File.ReadAllBytes(scripted).SequenceEqual(expected), "Declarative HTML redirect wrappers work for resource downloads");

            try
            {
                await (Task)Call(browser, "DownloadResourceAsync", id, new Uri(address, "/binary"), Path.Combine(root, "limited.bin"), 10L, CancellationToken.None)!;
                throw new InvalidOperationException(
                    "An oversize resource download was accepted.");
            }
            catch (IOException)
            {
                Check(true, "Binary download size limits remain enforced");
            }


        }

        private static Task VerifyMediaAsync(ResourceLibraryStore library)
            => PreviewTransportChecks.RunAsync(library);

        private static Task OpenPreview(Control owner, ResourceBundleDto bundle, object session)
            => (Task)session.GetType().Assembly.GetType("GameStudio.App.ResourcePreviewView")!.GetMethod("ShowAsync")!.Invoke(null, new object?[] { owner, bundle, session, null })!;

        private static string Outcome(Task opening)
            => opening.GetType().GetProperty("Result")!.GetValue(opening)!.ToString()!;

        private static object Property(object owner, string name)
            => owner.GetType().GetProperty(name)!.GetValue(owner)!;

        private static object? Call(object owner, string method, params object[] arguments)
            => owner.GetType().GetMethod(method)!.Invoke(owner, arguments);

        private static void Save(Window window, string name)
        {
            var control = (Control)window.Content!;
            using var image = new RenderTargetBitmap(new PixelSize((int)window.ClientSize.Width, (int)window.ClientSize.Height));
            image.Render(control);
            image.Save(Path.Combine(AppContext.BaseDirectory, name));
        }

        private static void Check(bool value, string message)
        {
            if (value == false)
                throw new InvalidOperationException(message);
            Console.WriteLine("PASS " + message);
        }
    }
}
