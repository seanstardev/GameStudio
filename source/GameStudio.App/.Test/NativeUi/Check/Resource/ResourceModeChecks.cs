using System;
using System.Collections.Generic;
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
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using GameStudio.Engine;
using Microsoft.Web.WebView2.Core;

namespace GameStudio.App.NativeUiTests
{
    internal static class ResourceModeChecks
    {
        public static void Run()
        {
            var root = Path.Combine(AppContext.BaseDirectory, "resource-mode-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            var library = new ResourceLibraryStore(root);
            var browser = (Control)Program.Create("BrowserView", "resource-mode-" + Guid.NewGuid().ToString("N"));
            var window = new Window { Width = 950, Height = 800, Position = new PixelPoint(-3000, 30), ShowActivated = false, Content = browser };
            window.Show();
            object? adapter = null;
            var captures = new List<object>();

            try
            {
                Program.Pump((Task)Property(browser, "WhenInitialized"), 30);
                var core = ((CoreWebView2Controller)Program.Field(browser, "_controller")).CoreWebView2;

                core.PermissionRequested += (_, args) =>
                {
                    if (args.PermissionKind == CoreWebView2PermissionKind.MultipleAutomaticDownloads)
                    {
                        args.State = CoreWebView2PermissionState.Allow;
                        args.SavesInProfile = false;
                        args.Handled = true;
                    }
                };

                var loaded = new TaskCompletionSource();
                core.NavigationCompleted += (_, _) => loaded.TrySetResult();
                core.AddWebResourceRequestedFilter("https://resource-mode.invalid/*", CoreWebView2WebResourceContext.All);

                core.WebResourceRequested += (_, args) => args.Response = core.Environment.CreateWebResourceResponse(
                    new MemoryStream(Encoding.UTF8.GetBytes("<!doctype html><body><p id='story'>A story <b>with bold words</b>.</p><p>Next paragraph.</p></body>")),
                    200, "OK", "Content-Type: text/html; charset=utf-8");

                browser.GetType().GetMethod("ConfigureAiOrigins")!.Invoke(browser, new object[] { new Uri("https://resource-mode.invalid/"), new Uri("https://resource-mode.invalid/") });
                core.Navigate("https://resource-mode.invalid/");
                // Initial renderer startup is separate from the capture and reservation deadlines.
                Program.Pump(loaded.Task, 60);
                adapter = Program.Create("BrowserResourceCapture", core, library, "Original game", "Fixture agent");
                var captureEvent = adapter.GetType().GetEvent("CapturedEvt")!;
                Action<object> received = capture => captures.Add(capture);
                captureEvent.AddEventHandler(adapter, Delegate.CreateDelegate(captureEvent.EventHandlerType!, received.Target, received.Method));
                var bytes = Encoding.UTF8.GetBytes("Downloaded text\nwith <literal> markup & Unicode Ω.");
                Download("capture.txt", bytes);
                Wait(() => captures.Count == 1);
                var draft = captures[0];
                Program.Pump((Task)Property(draft, "Ready"), 20);
                var bundle = (ResourceBundleDto)Property(draft, "Bundle");
                Check(File.ReadAllBytes(bundle.Files[0].Path).SequenceEqual(bytes), "Native downloads retain exact bytes in owned resource staging");
                Check((string)Property(draft, "ProjectName") == "Original game", "Capture retains its originating game");
                Program.Pump(((IAsyncDisposable)draft).DisposeAsync().AsTask());
                Check(Directory.Exists(bundle.Directory) == false, "Discard removes only the capture's owned staging");
                adapter.GetType().GetProperty("Enabled")!.SetValue(adapter, false);
                CheckUnclaimed("ordinary.txt");
                adapter.GetType().GetProperty("Enabled")!.SetValue(adapter, true);
                var request = Program.Create("DiffClipboardRequestDto", "diff-fixture", "launch", "activity");
                var pending = Array.CreateInstance(request.GetType(), 1);
                pending.SetValue(request, 0);
                foreach (var (filename, body) in new[] { ("change.patch", "*** Begin Patch\n*** End Patch"), ("incorrect.diff", "broken"), ("answer.txt", "broken") })
                {
                    Download(filename, Encoding.UTF8.GetBytes("GAMESTUDIO_DIFF_BEGIN:diff-fixture\r\n" + body + "\nGAMESTUDIO_DIFF_END:diff-fixture"));
                    Wait(() => captures.Count == 2);
                    var captured = captures[1];
                    Program.Pump((Task)Property(captured, "Ready"), 20);
                    Check(Matches(captured) == 1, "Matching routing markers reach validation even for invalid bodies " + filename);
                    Check(Matches(captured, false) == 0, "No pending request leaves download in Resources");
                    Program.Pump(((IAsyncDisposable)captured).DisposeAsync().AsTask());
                    captures.RemoveAt(1);
                }

                int Matches(object capture, bool listening = true)
                {
                    var requests = listening
                        ? pending
                        : Array.CreateInstance(request.GetType(), 0);


                    var task = (Task)capture.GetType().GetMethod("FindDiffsAsync")!.Invoke(capture, new object[] { requests })!;
                    Program.Pump(task);
                    return ((System.Collections.IEnumerable)Property(task, "Result")).Cast<object>().Count();
                }

                var lease = (IDisposable)Program.Create("ResourceAttachmentLease", core, "reserved.txt");
                using (lease)
                    CheckUnclaimed("reserved.txt");

                var imageUrl = core.ExecuteScriptAsync("(()=>{const c=document.createElement('canvas');c.width=c.height=80;c.getContext('2d').fillRect(0,0,80,80);return c.toDataURL();})()");
                Program.Pump(imageUrl);
                var imageAddress = JsonSerializer.Deserialize<string>(imageUrl.Result)!;
                var imageDraft = Program.Create("ResourceCaptureSession", library, "Original game", "Fixture agent");
                captures.Add(imageDraft);

                var imageWork = (Task)adapter.GetType().GetMethod("CaptureTargetAsync", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .Invoke(adapter, new object?[] { imageDraft, null, imageAddress })!;

                Program.Pump(imageWork, 15);
                Program.Pump((Task)Property(imageDraft, "Ready"), 15);
                var imageBundle = (ResourceBundleDto)Property(imageDraft, "Bundle");
                Check(imageBundle.Files[0].MediaType == "image/png" && File.ReadAllBytes(imageBundle.Files[0].Path)[0] == 137,
                    "Generated image capture stages actual PNG bytes rather than its URL");
                Program.Pump(((IAsyncDisposable)imageDraft).DisposeAsync().AsTask());

                Program.Pump(core.ExecuteScriptAsync("document.body.innerHTML=\"<p id='story'>A story <b>with bold words</b>.</p><p>Next paragraph.</p>\";document.querySelector('p:last-child').append(' selected sentence'.repeat(1000));"));

                adapter.GetType().GetProperty("Enabled")!.SetValue(adapter, false);
                var menu = new TaskCompletionSource();
                void Context(object? sender, CoreWebView2ContextMenuRequestedEventArgs args)
                {
                    Check(args.MenuItems[0].Label == "Add as Game Studio resource" && args.MenuItems[1].Kind == CoreWebView2ContextMenuItemKind.Separator,
                        "Selected text menu starts with resource capture and a separator");
                    Check(args.ContextMenuTarget.SelectionText.Contains("with bold words") && args.ContextMenuTarget.SelectionText.Contains("<b>") == false,
                        "Native selected text contains rendered words without HTML elements");
                    args.Handled = true;
                    args.SelectedCommandId = args.MenuItems[0].CommandId;
                    menu.TrySetResult();
                }

                core.ContextMenuRequested += Context;
                Program.Pump(core.ExecuteScriptAsync("const r=document.createRange();r.selectNodeContents(document.body);const s=getSelection();s.removeAllRanges();s.addRange(r);"));
                Program.Pump(core.CallDevToolsProtocolMethodAsync("Input.dispatchMouseEvent", "{\"type\":\"mousePressed\",\"x\":30,\"y\":20,\"button\":\"right\",\"clickCount\":1}"));
                Program.Pump(core.CallDevToolsProtocolMethodAsync("Input.dispatchMouseEvent", "{\"type\":\"mouseReleased\",\"x\":30,\"y\":20,\"button\":\"right\",\"clickCount\":1}"));
                Program.Pump(menu.Task, 10);
                core.ContextMenuRequested -= Context;
                Wait(() => captures.Count == 3);
                var textDraft = captures[2];
                Program.Pump((Task)Property(textDraft, "Ready"), 20);
                var original = (string)Property(textDraft, "OriginalText");
                Check(original.Length > 15000, "Long text selections are captured beyond a short menu preview");
                Check(original.Contains("Next paragraph.") && original.Contains("\n"), "Plain-text selection preserves paragraph breaks");
                Check(original.Contains("with bold words") && original.Contains("<b>") == false,
                    "Context-menu action produces a plain-text resource draft");
                var agent = Program.Create("AgentDefinitionDto", "fixture", "Fixture agent", "favicon", "https://example.invalid/", "", false, "", Array.Empty<string>());

                var preview = (Task)browser.GetType().Assembly.GetType("GameStudio.App.ResourcePreviewView")!
                    .GetMethod("ShowCaptureAsync")!.Invoke(null, new[] { window, textDraft, agent })!;

                Wait(() => window.OwnedWindows.Any(view => view.GetVisualDescendants().OfType<TextBox>().Any(text => AutomationProperties.GetAutomationId(text) == "ResourceTextEditor")));
                var overlay = window.OwnedWindows.Last();
                OverlayLoadingChecks.WaitReady(overlay);
                var editor = overlay.GetVisualDescendants().OfType<TextBox>().Single(text => AutomationProperties.GetAutomationId(text) == "ResourceTextEditor");
                Check((bool)Property(textDraft, "CheckForDiff") == false, "Explicit selection snapshots the disabled Auto detect preference");
                Check(Matches(textDraft) == 0, "Explicit capture with Auto detect off stays a resource");
                var vertical = editor.GetVisualDescendants().OfType<ScrollBar>().Single(bar => bar.Orientation == Avalonia.Layout.Orientation.Vertical);
                Wait(() => vertical.IsVisible && vertical.Bounds.Width <= 8 && vertical.Bounds.Width > 0);
                Check(vertical.Bounds.Width == 6, "Long text uses the shared six-DIP scrollbar");
                var undo = FindButton(overlay, "ResourceTextReset");
                var cancel = FindButton(overlay, "ResourceCancel");
                var save = FindButton(overlay, "ResourceSave");

                Check(AutomationProperties.GetName(undo) == "Undo edit" && undo.IsEnabled == false,
                    "Undo edit starts disabled for unmodified agent text");
                CheckFooter();
                var size = overlay.GetVisualDescendants().OfType<TextBlock>().Single(text => AutomationProperties.GetAutomationId(text) == "ResourcePayloadSize");

                editor.Text = new string('é', 1024);
                Check(Equals(ToolTip.GetTip(size), 2048.ToString("N0") + " bytes"), "Edited resource reports UTF-8 bytes");

                editor.Text = original + " ";
                Check(undo.IsEnabled, "A whitespace change enables Undo edit");
                editor.Text = original;
                Check(undo.IsEnabled == false, "Manually restoring the source disables Undo edit");
                editor.Text = "";
                Check(undo.IsEnabled, "Clearing the capture enables Undo edit");
                CheckFooter();
                undo.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Check(Equals(ToolTip.GetTip(size), Encoding.UTF8.GetByteCount(original).ToString("N0") + " bytes"), "Undo restores the original resource size");
                Check(editor.Text == original && undo.IsEnabled == false, "Undo edit restores the exact capture and disables itself");

                void CheckFooter()
                {
                    overlay.UpdateLayout();
                    var captions = new[] { cancel, save, undo }.Select(button => button.GetVisualDescendants().OfType<TextBlock>().Single()).ToArray();
                    var centres = captions.Select(text => text.TranslatePoint(new Point(0, text.Bounds.Height / 2), overlay)!.Value.Y).ToArray();
                    Check(centres.Max() - centres.Min() <= 0.5 && captions.All(text => text.FontSize == captions[0].FontSize),
                        "Cancel, Save and Undo edit share a caption baseline");
                }

                editor.Text = "An edited story\nSecond line.";
                var name = overlay.GetVisualDescendants().OfType<TextBox>().Single(text => AutomationProperties.GetAutomationId(text) == "ResourceNameInput");
                name.Text = "Captured story";
                Wait(() => !vertical.IsVisible);
                var global = overlay.GetVisualDescendants().OfType<Button>().Single(button => AutomationProperties.GetAutomationId(button) == "ResourceDestination-Global");
                global.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                using (var image = new RenderTargetBitmap(new PixelSize((int)overlay.ClientSize.Width, (int)overlay.ClientSize.Height)))
                {
                    image.Render(overlay);
                    image.Save(Path.Combine(AppContext.BaseDirectory, "resource-text-editor.png"));
                }
                FindButton(overlay, "ResourceSave").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Program.Pump(preview, 20);
                var saved = (ResourceBundleDto)Property(textDraft, "Bundle");
                Check(saved.Scope == "Global" && File.ReadAllText(saved.Files[0].Path) == editor.Text,
                    "Resource overlay saves edited text into the selected library");
                Program.Pump(((IAsyncDisposable)textDraft).DisposeAsync().AsTask());

                var reopen = (Task)browser.GetType().Assembly.GetType("GameStudio.App.ResourcePreviewView")!
                    .GetMethod("ShowSavedAsync")!.Invoke(null, new object[] { window, saved, agent, new[] { saved.Name }, true, library })!;

                Wait(() => window.OwnedWindows.Any(view => view.GetVisualDescendants().OfType<TextBox>().Any(text => AutomationProperties.GetAutomationId(text) == "ResourceTextEditor")));
                var review = window.OwnedWindows.Last();
                OverlayLoadingChecks.WaitReady(review);
                var story = review.GetVisualDescendants().OfType<TextBox>().Single(text => AutomationProperties.GetAutomationId(text) == "ResourceTextEditor");
                var commit = FindButton(review, "ResourceSaveEdits");
                var reset = FindButton(review, "ResourceTextReset");
                Check(!commit.IsEnabled && !reset.IsEnabled && story.Text == editor.Text, "Saved story opens clean");
                story.Text += " revised";
                Check(commit.IsEnabled && reset.IsEnabled && !FindButton(review, "ResourceRename").IsEnabled, "Dirty draft protects management actions");
                commit.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Wait(() => !commit.IsEnabled && story.IsEffectivelyEnabled);
                Check(ComposedAlignmentChecks.Audit(review, "resource-edits") == 0, "Saved editor buttons align");
                var revised = story.Text;
                Check(File.ReadAllText(saved.Files[0].Path) == revised, "Saved story persisted");
                story.Text = "temporary";
                reset.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Check(story.Text == revised && !commit.IsEnabled, "Undo edit restores the last successful save");
                story.Text = "conflicting draft";
                File.WriteAllText(saved.Files[0].Path, "external edit");
                commit.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Wait(() => story.IsEffectivelyEnabled);
                Check(commit.IsEnabled && story.Text == "conflicting draft" && File.ReadAllText(saved.Files[0].Path) == "external edit",
                    "A stale save preserves the external file and the draft");
                reset.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                review.Close();
                Program.Pump(reopen, 10);

                var source = (Control)Program.Create("SourceContextView");
                var posting = (Control)Program.Create("PostingBarView", source, new ToggleButton());
                var mode = (CheckBox)Property(posting, "ResourceMode");
                Check(mode.IsChecked == true && mode.IsVisible == false, "Resource mode starts checked and hidden");
                mode.IsVisible = true;
                window.Content = posting;
                window.Height = 180;
                window.UpdateLayout();
                Program.Pump(Task.Delay(100));
                Check(posting.IsVisualAncestorOf((Control)Program.Field(posting, "_camera")) == false,
                    "Resource tools no longer contain the separate camera toggle");
                var caption = (Panel)mode.Content!;
                var label = caption.Children.OfType<TextBlock>().Single();
                var indicator = (Control)Program.Field(mode, "_indicator");
                Check(label.Text == "Auto detect" && caption.Children[0] is Viewbox,
                    "Auto detect retains the Resource SVG before its caption");
                foreach (var width in new[] { 1000, 520, 340 })
                {
                    window.Width = width;
                    window.UpdateLayout();
                    Program.Pump(Task.Delay(40));
                    var captionRight = caption.TranslatePoint(new Point(caption.Bounds.Width, 0), mode)!.Value.X;
                    var indicatorLeft = indicator.TranslatePoint(default, mode)!.Value.X;
                    Check(indicatorLeft > captionRight,
                        "Auto detect checkbox indicator remains to the right of icon and label at width " + width);
                }

                using (var image = new RenderTargetBitmap(new PixelSize((int)window.ClientSize.Width, (int)window.ClientSize.Height)))
                {
                    image.Render(window);
                    image.Save(Path.Combine(AppContext.BaseDirectory, "resource-mode-toolbar.png"));
                }

                window.Width = 450;
                window.UpdateLayout();
                Program.Pump(Task.Delay(100));
                using (var image = new RenderTargetBitmap(new PixelSize((int)window.ClientSize.Width, (int)window.ClientSize.Height)))
                {
                    image.Render(window);
                    image.Save(Path.Combine(AppContext.BaseDirectory, "resource-mode-toolbar-narrow.png"));
                }

                void Download(string filename, byte[] payload)
                {
                    var script = "(()=>{const a=document.createElement('a');a.download=" + JsonSerializer.Serialize(filename)
                        + ";a.href=URL.createObjectURL(new Blob([Uint8Array.from(atob(" + JsonSerializer.Serialize(Convert.ToBase64String(payload))
                        + "),c=>c.charCodeAt(0))]));document.body.append(a);a.click();})()";

                    Program.Pump(core.CallDevToolsProtocolMethodAsync("Runtime.evaluate", JsonSerializer.Serialize(new { expression = script, userGesture = true })));
                }

                void CheckUnclaimed(string filename)
                {
                    var observed = new TaskCompletionSource<bool>();
                    void Starting(object? sender, CoreWebView2DownloadStartingEventArgs args)
                    {
                        observed.TrySetResult(args.Handled == false);
                        args.Cancel = true;
                    }

                    core.DownloadStarting += Starting;
                    Download(filename, bytes);
                    Program.Pump(observed.Task, 10);
                    core.DownloadStarting -= Starting;
                    Check(observed.Task.Result, "Resource capture leaves disabled/reserved download ownership intact: " + filename);
                }
            }
            finally
            {
                (adapter as IDisposable)?.Dispose();
                browser.GetType().GetMethod("CloseBrowser")!.Invoke(browser, null);
                window.Close();
            }
        }

        private static object Property(object value, string name)
            => value.GetType().GetProperty(name)!.GetValue(value)!;

        private static Button FindButton(Control source, string id)
            => source.GetVisualDescendants().OfType<Button>().Single(button => AutomationProperties.GetAutomationId(button) == id);

        private static void Wait(Func<bool> predicate)
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            while (predicate() == false && clock.Elapsed < TimeSpan.FromSeconds(15))
                Program.Pump(Task.Delay(30));
            Check(predicate(), "Expected native resource state arrived");
        }

        private static void Check(bool value, string message)
        {
            if (value == false)
                throw new InvalidOperationException(message);
            Console.WriteLine("PASS " + message);
        }
    }
}
