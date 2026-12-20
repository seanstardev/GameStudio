using System;
using System.Collections;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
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
    internal static class MainResourceChecks
    {
        public static void Run(bool snapshotsOnly = false, bool copiesOnly = false, bool creationOnly = false, bool failCloseWarning = false)
        {
            var source = new DirectoryInfo(AppContext.BaseDirectory);
            while (File.Exists(Path.Combine(source.FullName, "GameStudio.sln")) == false)
                source = source.Parent
                    ?? throw new DirectoryNotFoundException(
                        "Source checkout missing.");

            var repo = source.FullName;
            // Keep generated handoff paths within Chromium's Windows file path limit even in deep build folders.
            var root = Path.Combine(AppContext.BaseDirectory, Path.GetRandomFileName());
            FixtureFolders.Directories(root);
            Directory.CreateDirectory(Path.Combine(root, "Workspace", "games"));
            Directory.CreateDirectory(Path.Combine(root, "Data", "Agent", "Patch"));
            FixtureFolders.Use(root);
            var template = File.ReadAllBytes(Path.Combine(repo, "source", "GameStudio.Content", "Data", "Template", "game-template.html"));
            File.WriteAllBytes(Path.Combine(root, "Data", "Template", "game-template.html"), template);
            var workspace = new ProjectWorkspace(Path.Combine(root, "Workspace"));
            Program.Pump(workspace.CreateAsync("First", template));
            Program.Pump(workspace.CreateAsync("Second", template));
            ResourceBundleDto? creationResource = null;
            if (creationOnly || snapshotsOnly)
            {
                var library = new ResourceLibraryStore(Path.Combine(root, "Workspace"));
                var imported = library.ImportHtmlAsync("prototype.html", Encoding.UTF8.GetBytes("<!doctype html><title>Prototype</title><h1>Keep this prototype</h1>"));
                Program.Pump(imported);
                var saving = library.SaveAsync(imported.Result, "Prototype", null, System.Threading.CancellationToken.None);
                Program.Pump(saving);
                creationResource = saving.Result;
                Program.Pump(library.DiscardAsync(imported.Result.Id));
            }
            if (copiesOnly)
            {
                Program.Pump(workspace.CreateAsync("Closed base", template));
                Program.Pump(workspace.CreateAsync("Empty base", template));
                var progress = TestUserPlanner.Create(new FileProjectStorage(Path.Combine(root, "Workspace", "games", "Closed base")));
                Program.Pump(progress.WriteAsync("user", "slot", "{\"level\":5}", null));
            }
            var settings = Program.Create("AppSettings", Path.Combine(root, "Workspace"));

            FixtureFolders.Use(root);
            Call(settings, "SaveOpenGames", root, new[] { "First", "Second" }, "First");
            var catalog = Program.Create("AgentCatalogStore", Path.Combine(root, "Workspace"));
            var agent = Program.Create("AgentDefinitionDto", "fixture", "Resource fixture", "favicon", "https://main-resource.invalid/", "Fixture", false, "", Array.Empty<string>());
            var agents = Array.CreateInstance(agent.GetType(), 15);
            agents.SetValue(agent, 0);
            for (var index = 1; index < agents.Length; index++)
                agents.SetValue(Program.Create("AgentDefinitionDto", "fixture-" + index, "Provider " + index, "favicon", "https://main-resource.invalid/", "Fixture", false, "", Array.Empty<string>()), index);
            Call(catalog, "Save", Program.Create("AgentCatalogDto", agents, Array.Empty<string>()));
            var main = (Window)Program.Create("MainWindowView");
            Program.Set(main, "_settings", settings);
            Program.Set(main, "_agentCatalog", catalog);
            main.Position = new PixelPoint(-3000, 30);
            main.ShowActivated = false;

            try
            {
                main.Show();
                Program.Pump((Task)Program.Field(main, "_startupTask"), 60);
                var projectPanels = Property(Program.Field(main, "_activeProject"), "Panels");
                Program.Pump((Task)Property(Program.Field(projectPanels, "_resource"), "Completion"));
                if (!copiesOnly && !snapshotsOnly)
                {
                    Check(Program.Field(projectPanels, "_selected").ToString() == (creationOnly
                        ? "Resource"
                        : "Activities"),
                        "Initial selection respects available game and global resources");
                    Check((bool)Property(projectPanels, "IsCollapsed") == !creationOnly, "Only an empty bottom panel starts collapsed");
                }
                VerifyMinimumLayout(main);
                var first = Program.Field(main, "_activeProject");
                if (copiesOnly)
                {
                    VerifyGameCopy(main, first, root);

                    return;
                }
                var ai = Program.Field(main, "_ai");
                Program.Pump((Task)Property(ai, "WhenInitialized"), 30);
                var core = ((CoreWebView2Controller)Program.Field(ai, "_controller")).CoreWebView2;
                core.AddWebResourceRequestedFilter("https://main-resource.invalid/*", CoreWebView2WebResourceContext.All);

                core.WebResourceRequested += (_, args) => args.Response = core.Environment.CreateWebResourceResponse(
                    new MemoryStream(Encoding.UTF8.GetBytes("<!doctype html><input type='file' multiple style='display:block'><textarea id='prompt' style='width:500px;height:300px'>Old draft</textarea><main></main><script>window.sent=0</script><button onclick='sent++'>Send</button>")),
                    200, "OK", "Content-Type: text/html; charset=utf-8");

                Call(ai, "Navigate", new Uri("https://main-resource.invalid/chat"));
                for (var attempt = 0; attempt < 120 && Read(core, "!!document.querySelector('#prompt')") != "true"; attempt++)
                    Program.Pump(Task.Delay(25));
                if (creationOnly)
                {
                    VerifyCreation(main, first, root, core, creationResource!);

                    return;
                }
                if (snapshotsOnly)
                {
                    VerifySnapshotUpload(main, first, core, creationResource!);

                    return;
                }
                var prompt = Property(first, "Workspace");
                var mode = prompt.GetType().GetProperty("SelectedMode")!.PropertyType;
                Call(prompt, "SelectMode", Enum.Parse(mode, "Resource"));
                Check(Property(prompt, "SelectedMode").ToString() != "Resource",
                    "Retired Resource request mode has no new-request entry point");
                if (failCloseWarning)
                {
                    // Retained legacy sessions must still drain if a fixture fails during close confirmation.
                    var library = new ResourceLibraryStore(Path.Combine(root, "Workspace"));

                    var session = Program.Create("ResourceRequestSession", first, ai, library,
                        "Resource fixture", "Cleanup fixture", "Fixture instructions", "resource-0123456789abcdef0123456789abcdef", Program.Field(main, "_log"));

                    ((IDictionary)Program.Field(main, "_resources")).Add("resource-0123456789abcdef0123456789abcdef", session);
                    Call(Property(first, "Activities"), "BeginForAgent", "resource-0123456789abcdef0123456789abcdef", "Resource fixture", "First", "Cleanup fixture", agent);
                    Call(session, "Start");
                    VerifyCloseWarning(main, "Retained resource session", true);
                }
                VerifySavedManagement(main, root);
            }
            catch (Exception error)
            {
                Console.Error.WriteLine("Resource workflow failure before cleanup: " + error);

                throw;
            }
            finally
            {
                foreach (var owned in main.OwnedWindows.Where(window => AutomationProperties.GetAutomationId(window) == "ApplicationCloseDialog").ToArray())
                    owned.Close(false);
                Program.Pump(Task.Delay(40));
                foreach (var project in ((IList)Program.Field(main, "_projects")).Cast<object>().ToArray())
                    foreach (var requestId in ((IDictionary)Property(project, "Requests")).Keys.Cast<string>().ToArray())
                        Call(main, "CancelProjectRequest", project, requestId);

                main.Close();
                Program.Pump(Task.Delay(40));
                foreach (var owned in main.OwnedWindows.Where(window => AutomationProperties.GetAutomationId(window) == "ApplicationCloseDialog").ToArray())
                    owned.GetVisualDescendants().OfType<Button>().Single(button => Avalonia.Automation.AutomationProperties.GetName(button) == "Close app")
                        .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                // Let the real shutdown path finish saving drafts before it releases the workspace.
                var closeDeadline = DateTime.UtcNow.AddSeconds(30);
                while (main.IsVisible && DateTime.UtcNow < closeDeadline)
                    Program.Pump(Task.Delay(40));
                if (main.IsVisible)
                    throw new InvalidOperationException(
                        "Resource fixture cleanup did not close its main window.");

                if (Path.GetFullPath(root).StartsWith(Path.GetFullPath(AppContext.BaseDirectory), StringComparison.OrdinalIgnoreCase) == false)
                    throw new InvalidOperationException(
                        "Main resource test cleanup escaped its owned directory.");
                FixtureFolders.Delete(root);
            }
        }

        private static void VerifyGameCopy(Window main, object first, string root)
        {
            var opening = (Task)Call(main, "HandleNativeGameActionAsync", "new", (string)Property(first, "Id"))!;
            Until(() => main.OwnedWindows.Any(window => window.Title == "New game"));
            var dialog = main.OwnedWindows.Single(window => window.Title == "New game");

            T Find<T>(string id) where T : Control
                => dialog.GetVisualDescendants().OfType<T>().Single(control => AutomationProperties.GetAutomationId(control) == id);

            void Click(string id)
                => Find<Button>(id).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

            Until(() => dialog.GetVisualDescendants().OfType<Button>().Any(button => AutomationProperties.GetAutomationId(button) == "OpenGameItem-First"));
            Check(Find<Button>("OpenGameItem-First").IsEnabled == false && Find<Button>("OpenGameItem-Second").IsEnabled == false,
                "Open base-game tabs remain visible but cannot be selected");
            Check(Find<Button>("OpenGameItem-First").GetVisualDescendants().OfType<TextBlock>().Any(text => text.Text?.StartsWith("Close this game first", StringComparison.Ordinal) == true),
                "Unavailable base-game card explains that it must be closed first");
            var filter = Find<Border>("NewGameRoute-1").GetVisualDescendants().OfType<TextBox>().Single();
            filter.Text = "base";
            Click("OpenGameItem-Closed base");
            var create = Find<Button>("NativeNewGameCreate");
            var name = Find<TextBox>("NativeNewGameName");
            var include = Find<CheckBox>("NewGameIncludeProgress");
            Until(() => create.IsEnabled);
            Check(name.Text == "Closed base (2)" && include.IsVisible && include.IsChecked == true,
                "Closed game selection suggests a free name and defaults Include saved progress to checked");
            name.Text = "My independent game";
            include.IsChecked = false;
            Click("NewGameBack");
            Check(Find<Grid>("NewGameStartingPoint").IsVisible && name.Text == "My independent game" && filter.Text == "base",
                "Back preserves the copy name and search filter and returns to starting points");
            Click("OpenGameItem-Closed base");
            Check(include.IsChecked == false && name.Text == "My independent game" && create.IsEnabled,
                "Reselecting the same game preserves the unchecked progress choice and name");
            Click("NewGameBack");
            Click("OpenGameItem-Empty base");
            Until(() => create.IsEnabled && include.IsVisible == false);
            Check(name.Text == "My independent game", "Changing the base preserves the user's own destination name");
            Click("NewGameBack");
            Click("OpenGameItem-Closed base");
            Until(() => create.IsEnabled && include.IsVisible);
            var open = (Task)Call(main, "OpenGameAsync", "Closed base")!;
            Program.Pump(open, 45);
            Until(() => Find<Button>("OpenGameItem-Closed base").IsEnabled == false);
            Check(create.IsEnabled == false && include.IsVisible == false, "Reopening a selected base invalidates selection and disables creation");
            var baseProject = Program.Field(main, "_activeProject");
            Program.Pump((Task)Call(main, "RemoveGameAsync", baseProject)!, 30);
            Program.Pump((Task)Call(main, "ActivateGameAsync", first)!, 30);
            Until(() => Find<Button>("OpenGameItem-Closed base").IsEnabled);
            Check(create.IsEnabled == false, "A closed base becomes selectable only after its original session drains");
            Click("OpenGameItem-Closed base");
            Until(() => create.IsEnabled && include.IsVisible);
            include.IsChecked = false;
            var source = Path.Combine(root, "Workspace", "games", "Closed base");
            var before = GameFiles(source);
            using (var image = new RenderTargetBitmap(new PixelSize((int)dialog.ClientSize.Width, (int)dialog.ClientSize.Height)))
            {
                image.Render(dialog);
                image.Save(Path.Combine(AppContext.BaseDirectory, "use-a-game.png"));
            }
            create.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(create.IsEnabled == false && name.IsEnabled == false, "Creation displays its busy state and blocks duplicate submission");
            Program.Pump(opening, 45);
            Check((string)Property(Program.Field(main, "_activeProject"), "Name") == "My independent game",
                "Successful Use a game opens the independent copy in its own native tab");
            var target = Path.Combine(root, "Workspace", "games", "My independent game");
            Check(File.ReadAllBytes(Path.Combine(target, "game.html")).SequenceEqual(File.ReadAllBytes(Path.Combine(source, "game.html")))
                && Directory.Exists(Path.Combine(target, "user")) == false,
                "Actual Create action copies the saved game and respects unchecked progress");
            Check(before.SequenceEqual(GameFiles(source)), "Actual native creation leaves every original file unchanged");
            Check(((IList)Program.Field(main, "_projects")).Cast<object>().Count(project => (string)Property(project, "Name") is "First" or "Second") == 2,
                "Other open game tabs survive creation unchanged");
        }

        private static void VerifyCreation(Window main, object first, string root, CoreWebView2 core, ResourceBundleDto resource)
        {
            var opening = (Task)Call(main, "HandleNativeGameActionAsync", "new", (string)Property(first, "Id"))!;
            Until(() => main.OwnedWindows.Any(window => window.Title == "New game"));
            var dialog = main.OwnedWindows.Single(window => window.Title == "New game");
            var resourceButton = dialog.GetVisualDescendants().OfType<Button>().Single(button => AutomationProperties.GetAutomationId(button) == "NewGameResource-" + resource.Id);
            resourceButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Until(() => main.OwnedWindows.SelectMany(window => window.GetVisualDescendants()).Concat(dialog.GetVisualDescendants())
                .OfType<Button>().Any(button => AutomationProperties.GetAutomationId(button) == "ResourceUseStartingPoint"));

            var accept = main.OwnedWindows.SelectMany(window => window.GetVisualDescendants()).Concat(dialog.GetVisualDescendants())
                .OfType<Button>().Single(button => AutomationProperties.GetAutomationId(button) == "ResourceUseStartingPoint");

            Until(() => accept.IsEnabled);
            var selectionPreview = TopLevel.GetTopLevel(accept)!;
            Check(selectionPreview.GetVisualDescendants().OfType<Border>().Any(border => AutomationProperties.GetAutomationId(border) == "ResourceSavedDestination") == false
                && selectionPreview.GetVisualDescendants().OfType<TextBlock>().Any(text => text.Text == "Destination") == false,
                "New game starting-point selection omits the Destination heading and switch entirely");
            accept.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Until(() => dialog.GetVisualDescendants().OfType<TextBox>().Any(input => AutomationProperties.GetAutomationId(input) == "NativeNewGameName" && input.IsEffectivelyVisible));
            var name = dialog.GetVisualDescendants().OfType<TextBox>().Single(input => AutomationProperties.GetAutomationId(input) == "NativeNewGameName");
            name.Text = "Prototype game";
            dialog.GetVisualDescendants().OfType<Button>().Single(button => AutomationProperties.GetAutomationId(button) == "NativeNewGameCreate")
                .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Program.Pump(opening, 45);
            var project = Program.Field(main, "_activeProject");
            var prompt = Property(project, "Workspace");
            Check((string)Property(project, "Name") == "Prototype game" && (bool)Property(prompt, "IsCreating") && (bool)Property(prompt, "HasStartingPoint"),
                "Accepting the real resource preview creates a game with a bound Create game prompt");
            var local = (ResourceBundleDto)Property(project, "StartingPoint");
            Check(local.IsStartingPoint && local.Id != resource.Id && File.Exists(local.Files[0].Path), "New game owns an independent protected prototype");
            var pane = Property(project, "ResourcePane");
            var version = (long)Program.Field(pane, "_version");
            var viewing = (Task)Call(main, "ShowResourcePreviewAsync", local)!;
            Until(() => main.OwnedWindows.Any(window => window.Title == "Starting point"));
            var savedPreview = main.OwnedWindows.Single(window => window.Title == "Starting point");
            OverlayLoadingChecks.WaitReady(savedPreview);
            Check(savedPreview.GetVisualDescendants().OfType<Border>().Any(border => AutomationProperties.GetAutomationId(border) == "ResourceSavedDestination" && border.IsEffectivelyVisible),
                "The game's saved starting-point preview retains its read-only resource destination");

            var footerButtons = new[] { "ResourceDelete", "ResourceRename" }
                .Select(id => savedPreview.GetVisualDescendants().OfType<Button>().Single(button => AutomationProperties.GetAutomationId(button) == id))
                .ToArray();

            var footerTop = footerButtons[0].TranslatePoint(new Point(), savedPreview)!.Value.Y;
            Check(footerButtons.All(button => Math.Abs(button.Bounds.Height - 32) < 0.01),
                "Saved-resource disabled Delete and Rename render at the same regular 32-DIP height");
            Check(footerButtons.All(button => Math.Abs(button.TranslatePoint(new Point(), savedPreview)!.Value.Y - footerTop) < 0.01),
                "Saved-resource footer buttons have identical top and bottom alignment");
            Check(footerButtons[0].IsEnabled == false,
                "Regular button sizing preserves protected starting-point deletion refusal");

            using (var picture = new RenderTargetBitmap(new PixelSize((int)savedPreview.ClientSize.Width, (int)savedPreview.ClientSize.Height)))
            {
                picture.Render(savedPreview);
                picture.Save(Path.Combine(AppContext.BaseDirectory, "saved-starting-point.png"));
            }
            savedPreview.GetVisualDescendants().OfType<Button>().Single(button => AutomationProperties.GetAutomationId(button) == "ResourcePreviewClose")
                .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Program.Pump(viewing, 30);

            Check((long)Program.Field(pane, "_version") > version && ReferenceEquals(Property(project, "StartingPoint"), local) == false,
                "Closing a preview refreshes the Resource page and starting point without renaming");

            var activeAgent = Program.Field(main, "_ai");
            Program.Pump((Task)Property(activeAgent, "WhenInitialized"), 30);
            core = ((CoreWebView2Controller)Program.Field(activeAgent, "_controller")).CoreWebView2;
            core.AddWebResourceRequestedFilter("https://main-resource.invalid/*", CoreWebView2WebResourceContext.All);

            core.WebResourceRequested += (_, args) => args.Response = core.Environment.CreateWebResourceResponse(
                new MemoryStream(Encoding.UTF8.GetBytes("<!doctype html><input type='file' multiple><textarea id='prompt' style='width:500px;height:300px'>Old draft</textarea><script>window.sent=0;window.files=[];document.addEventListener('dragover',e=>e.preventDefault());document.addEventListener('drop',e=>{e.preventDefault();window.files=Array.from(e.dataTransfer.files).map(f=>f.name);});</script><button onclick='sent++'>Send</button>")),
                200, "OK", "Content-Type: text/html; charset=utf-8");

            Call(activeAgent, "Navigate", new Uri("https://main-resource.invalid/chat"));
            Until(() => Read(core, "!!document.querySelector('#prompt')") == "true");
            ((ToggleButton)Program.Field(main, "_screenshot")).IsChecked = false;
            ((TextBox)Property(prompt, "ActiveInput")).Text = "";
            Call(main, "UpdatePostControls");
            var postingBar = Program.Field(main, "_postingBar");
            var post = (Button)Program.Field(postingBar, "_project");
            Check(post.IsEnabled, "Inset Post prompt admits a blank request with a bound starting point");
            post.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Until(() => (bool)Program.Field(main, "_handoffBusy") == false && Read(core, "window.files.length") == "3");
            Check(Read(core, "window.files.length") == "3"
                && Read(core, "window.files.some(name=>/^starting-point-[0-9a-f]{12}[.]html$/.test(name))") == "true",
                "Actual Create game posting uploads instruction, target project and real prototype");
            Check(Read(core, "document.querySelector('#prompt').value.includes('No additional changes. Preserve the supplied prototype.')") == "true"
                && Read(core, "window.sent") == "0", "Blank creation changes use the preservation default and never press Send");
            var requests = (IDictionary)Property(project, "Requests");
            var request = requests.Values.Cast<object>().Single();
            Call(main, "CancelProjectRequest", project, (string)Property(Property(request, "Packet"), "ActivityId"));
            Program.Pump((Task)Property(request, "Completion"), 45);
            var engine = Property(Property(project, "Files"), "Engine");
            var session = (ProjectSession)Property(engine, "Session");
            Program.Pump(session.ApplyAsync("diff-created", "*** Begin Patch\n*** Add File: agents_docs/creation-check.txt\n+Created in a private test.\n*** End Patch\n"));
            Refresh();
            Until(() => (bool)Property(prompt, "IsCreating") == false);
            var listing = session.ReadHistoryAsync();
            Program.Pump(listing);
            var change = listing.Result.First().Name;
            Program.Pump(session.ChangeHistoryAsync(HistoryDirectionEnum.Undo, new[] { change }));
            Refresh();
            Until(() => (bool)Property(prompt, "IsCreating"));
            Check((bool)Property(prompt, "HasStartingPoint"), "Native Undo restores Create game and the same bound prototype");
            Program.Pump(session.ChangeHistoryAsync(HistoryDirectionEnum.Redo, new[] { change }));
            Refresh();
            Until(() => (bool)Property(prompt, "IsCreating") == false);
            Check(((IList)Program.Field(main, "_projects")).Cast<object>().Count(item => (string)Property(item, "Name") is "First" or "Second") == 2,
                "Creation, posting and history leave the other games untouched");

            var browsing = (Task)Call(main, "HandleNativeGameActionAsync", "open", (string)Property(project, "Id"))!;
            Until(() => main.OwnedWindows.Any(window => window.Title == "Open game"));
            var openGames = main.OwnedWindows.Single(window => window.Title == "Open game");
            Until(() => openGames.GetVisualDescendants().OfType<Button>().Any(button => AutomationProperties.GetName(button) == "Close Open game" && button.Bounds.Height > 0));
            using (var picture = new RenderTargetBitmap(new PixelSize((int)openGames.ClientSize.Width, (int)openGames.ClientSize.Height)))
            {
                picture.Render(openGames);
                picture.Save(Path.Combine(AppContext.BaseDirectory, "open-game-close.png"));
            }
            openGames.GetVisualDescendants().OfType<Button>().Single(button => AutomationProperties.GetName(button) == "Close Open game")
                .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Program.Pump(browsing);
            Check(ReferenceEquals(project, Program.Field(main, "_activeProject")), "Open game X returns without switching or changing a game");

            void Refresh()
                => Program.Pump((Task)Call(engine, "RefreshHistoryAsync", false, System.Threading.CancellationToken.None)!);
        }

        private static string[] GameFiles(string root)
            => Directory.GetFiles(root, "*", SearchOption.AllDirectories).OrderBy(path => path, StringComparer.Ordinal)
                .Select(path => Path.GetRelativePath(root, path) + "|" + ContentIdentity.Hash(File.ReadAllBytes(path)) + "|" + File.GetLastWriteTimeUtc(path).Ticks).ToArray();

        private static void Until(Func<bool> condition)
        {
            var deadline = DateTime.UtcNow.AddSeconds(20);
            while (condition() == false && DateTime.UtcNow < deadline)
                Program.Pump(Task.Delay(30));
            Check(condition(), "Native game-copy view reached its expected state");
        }

        private static byte[] UploadedSnapshot(CoreWebView2 core)
        {
            var evidence = core.CallDevToolsProtocolMethodAsync("Runtime.evaluate", JsonSerializer.Serialize(new
            {
                expression = "window.snapshotBytes",
                awaitPromise = true, returnByValue = true
            }));

            Program.Pump(evidence);
            using var parsed = JsonDocument.Parse(evidence.Result);

            if (parsed.RootElement.TryGetProperty("exceptionDetails", out var details))
                throw new InvalidOperationException("Could not read dropped PNG: " + details);

            return Convert.FromBase64String(parsed.RootElement.GetProperty("result").GetProperty("value").GetString()!);
        }

        private static void VerifySnapshotUpload(Window main, object project, CoreWebView2 core, ResourceBundleDto resource)
        {
            var browser = Property(project, "Browser");
            var readyDeadline = DateTime.UtcNow.AddSeconds(30);
            while ((bool)Property(browser, "CanCaptureGameScreenshot") == false && DateTime.UtcNow < readyDeadline)
                Program.Pump(Task.Delay(30));

            Check((bool)Property(browser, "CanCaptureGameScreenshot"), "Snapshot upload waits for actual game-preview readiness");
            Program.Pump(Task.Delay(100));
            Program.Pump(core.ExecuteScriptAsync("""
                document.addEventListener('dragover', e => e.preventDefault());
                document.addEventListener('drop', e => {
                    e.preventDefault();
                    document.querySelector('input[type=file]').files = e.dataTransfer.files;
                    window.snapshotBytes = new Promise((resolve, reject) => {
                        const reader = new FileReader();
                        reader.onload = () => resolve(reader.result.split(',')[1]);
                        reader.onerror = () => reject(reader.error);
                        reader.readAsDataURL(e.dataTransfer.files[0]);
                    });
                });
                """));

            var engine = Property(Property(project, "Files"), "Engine");
            var storage = (IProjectStorage)Property(engine, "Storage");
            var store = new ProjectSnapshotStore(storage);
            Program.Pump((Task)Call(main, "OpenSnapshotsAsync")!, 30);
            var listing = store.ListAsync();
            Program.Pump(listing);
            Check(listing.Result.Count == 0, "Browsing empty snapshot history does not capture a new image");
            var picker = Property(Program.Field(main, "_postingBar"), "SnapshotPicker");
            Call(picker, "Reset");
            var id = (string)Property(project, "Id");
            Program.Pump((Task)Call(main, "PostSnapshotAsync", id, null)!, 30);
            listing = store.ListAsync();
            Program.Pump(listing);
            Check(listing.Result.Count == 1 && Read(core, "document.querySelector('input[type=file]').files.length") == "0",
                "Snap saves one capture without touching the agent composer");
            var draft = Property(Property(project, "History"), "Draft");
            Check(((System.Collections.IEnumerable)Property(draft, "Items")).Cast<object>().Count() == 1,
                "The new capture appears in the Studio draft");
            var original = store.ReadAsync(listing.Result.Single());
            Program.Pump(original);
            Program.Pump((Task)Call(main, "OpenSnapshotsAsync")!, 30);
            Call(picker, "Reset");
            var replacement = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+a++sAAAAASUVORK5CYII=");
            Program.Pump(store.CaptureAsync(replacement));
            listing = store.ListAsync();
            Program.Pump(listing);
            var chosen = listing.Result.First();
            Program.Pump((Task)Call(main, "PostSnapshotAsync", "different-project", chosen)!, 30);
            Check(Read(core, "document.querySelector('input[type=file]').files.length") == "0", "A stale game identity cannot upload a snapshot");
            Call(Property(Program.Field(main, "_postingBar"), "SnapshotPicker"), "Reset");
            Program.Pump(Task.Delay(100));
            Program.Pump((Task)Call(main, "PostSnapshotAsync", id, chosen)!, 30);
            Check(Read(core, "document.querySelector('input[type=file]').files.length") == "0" &&
                ((System.Collections.IEnumerable)Property(draft, "Items")).Cast<object>().Count() == 1,
                "Selecting the same historical snap again does not duplicate or upload it");
            ((TextBox)Program.Field(main, "_prompt")).Text = "";
            Program.Pump((Task)Call(main, "PostPlainPromptAsync")!, 30);
            Check(Read(core, "document.querySelector('input[type=file]').files.length") == "1", "Ask agent uploads a snap without Studio text");
            Check(Read(core, "window.sent") == "0" && Read(core, "document.querySelector('#prompt').value") == "\"Old draft\"",
                "Files-only upload preserves the agent draft and never presses Send");

            Check(UploadedSnapshot(core).SequenceEqual(original.Result),
                "The uploaded file contains the selected historical image, not a fresh capture");
            listing = store.ListAsync();
            Program.Pump(listing);
            var history = Property(project, "History");
            Program.Pump((Task)Property(history, "Completion"));
            var recent = ((System.Collections.IEnumerable)Property(Program.Field(history, "_library"), "RecentEntries")).Cast<object>().Last();
            Check(!((System.Collections.IEnumerable)Property(draft, "Items")).Cast<object>().Any()
                && ((System.Collections.IEnumerable)Property(recent, "Attachments")).Cast<object>().Count() == 1,
                "Successful files-only posting clears the draft and records the original snap");
            var current = store.ReadAsync(listing.Result.Last());
            Program.Pump(current);
            var archive = store.ReadAsync(listing.Result.First());
            Program.Pump(archive);
            Check(current.Result.SequenceEqual(replacement) && archive.Result.SequenceEqual(original.Result) && listing.Result.Count == 2,
                "Uploading an older snap preserves the current preview and archive");
            var bar = Program.Field(main, "_postingBar");
            var direct = (CheckBox)Property(bar, "DirectAttachments");
            var editor = (TextBox)Program.Field(main, "_prompt");
            editor.Text = "Keep my unfinished draft";
            Call(draft, "Replace", Property(recent, "DraftItems"));
            var staged = Property(draft, "Items");
            direct.IsChecked = true;
            Program.Pump(core.ExecuteScriptAsync("document.querySelector('input[type=file]').value='';window.snapshotBytes=null"));
            Program.Pump((Task)Call(main, "PostSnapshotAsync", id, chosen)!, 30);
            Check(UploadedSnapshot(core).SequenceEqual(original.Result), "Direct snap uploads the chosen archive");
            Program.Pump((Task)Call(main, "AttachResourceAsync", resource)!, 30);
            Check(Read(core, "document.querySelector('input[type=file]').files[0].name.endsWith('.html')") == "true",
                "Direct resource reaches the private agent input");
            ((Button)Program.Field(bar, "_game")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Until(() => (bool)Program.Field(main, "_handoffBusy") == false);
            Check(Read(core, "document.querySelector('input[type=file]').files[0].name.startsWith('project-')") == "true",
                "Direct game attaches the project");
            Check(ReferenceEquals(staged, Property(draft, "Items")) && editor.Text == "Keep my unfinished draft"
                && Read(core, "document.querySelector('#prompt').value") == "\"Old draft\"" && Read(core, "window.sent") == "0",
                "Direct attachments leave both drafts and Send untouched");
            direct.IsChecked = false;
            Call(draft, "Clear");
            var missing = Program.Create("PromptAttachmentDto", "Resource", "resource-" + Guid.NewGuid().ToString("N"), "Missing story", "Game");
            Call(draft, "Add", missing);
            var prompt = (TextBox)Program.Field(main, "_prompt");
            prompt.Text = "Check this resource.";
            Program.Pump((Task)Call(main, "PostPlainPromptAsync")!, 30);
            Check(prompt.Text == "Check this resource." && Read(core, "document.querySelector('#prompt').value") == "\"Old draft\""
                && Read(core, "window.sent") == "0", "Missing resources block handoff and preserve both drafts");
            Call(draft, "Replace", Property(recent, "DraftItems"));
            prompt.Text = "";
            Program.Pump(core.ExecuteScriptAsync("document.querySelector('#prompt').style.display='none'"));
            Program.Pump((Task)Call(main, "PostPlainPromptAsync")!, 30);
            var afterRefusal = store.ReadAsync(listing.Result.Last());
            Program.Pump(afterRefusal);
            Check(afterRefusal.Result.SequenceEqual(replacement) && ((System.Collections.IEnumerable)Property(draft, "Items")).Cast<object>().Count() == 1 && Read(core, "window.sent") == "0",
                "Missing composer refuses upload without promoting the selected archive or pressing Send");
        }

        private static void VerifySavedManagement(Window main, string root)
        {
            var library = new ResourceLibraryStore(Path.Combine(root, "Workspace"));
            var id = "resource-" + Guid.NewGuid().ToString("N");
            Program.Pump(library.CreateStagingAsync(id, CancellationToken.None));
            File.WriteAllText(library.StagedFile(id, "index.html"), "<!doctype html><body style='background:#143423;color:white'><h1>Saved resource</h1><button>Play</button></body>");
            var completing = library.CompleteAsync(id, ResourceResponse.Parse("NAME: Saved fixture\nDESCRIPTION: Management fixture\nPAYLOAD: DOWNLOAD\nFILE: index.html\nURL: https://example.invalid/file\n"), "Resource fixture", CancellationToken.None);
            Program.Pump(completing);
            var saving = library.SaveAsync(completing.Result, "Saved fixture", null, CancellationToken.None);
            Program.Pump(saving);
            Program.Pump(library.DiscardAsync(id));
            using var icon = new RenderTargetBitmap(new PixelSize(16, 16));
            var cache = main.GetType().Assembly.GetType("GameStudio.App.ProviderFaviconCache")!;
            cache.GetMethod("Store")!.Invoke(null, new object?[] { new Uri("https://main-resource.invalid/"), null, icon });
            var payload = saving.Result.Files.Single().Path;
            File.AppendAllText(payload, new string(' ', 2048));

            var opening = (Task)Call(main, "ShowResourcePreviewAsync", saving.Result)!;

            Window Preview(string expectedName = "Saved fixture")
            {
                bool Matches(Window window)
                    => window.IsVisible && window.GetVisualDescendants().OfType<TextBlock>().Any(text =>
                        AutomationProperties.GetAutomationId(text) == "ResourceNameHeading" && text.Text == expectedName);

                for (var attempt = 0; attempt < 400 && main.OwnedWindows.Any(Matches) == false; attempt++)
                    Program.Pump(Task.Delay(25));
                var view = main.OwnedWindows.Single(Matches);
                OverlayLoadingChecks.WaitReady(view);
                Program.Pump(Task.Delay(80));

                return view;
            }

            void Click(Control view, string key)
                => view.GetVisualDescendants().OfType<Button>().Single(button => AutomationProperties.GetAutomationId(button) == key).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

            Window Action(Window view, string key)
            {
                Click(view, key);
                Program.Pump(Task.Delay(80));

                var action = view.OwnedWindows.Single();
                Check(action.SystemDecorations == SystemDecorations.None && action.ShowInTaskbar == false
                    && action.Owner == view && action.Position == view.PointToScreen(default)
                    && Math.Abs(action.ClientSize.Width - view.ClientSize.Width) < 2
                    && Math.Abs(action.ClientSize.Height - view.ClientSize.Height) < 2,
                    key + " uses a full, owned overlay above the preview");

                return action;
            }

            var preview = Preview();
            var size = preview.GetVisualDescendants().OfType<TextBlock>().Single(text => AutomationProperties.GetAutomationId(text) == "ResourcePayloadSize");

            Check(Equals(ToolTip.GetTip(size), new FileInfo(payload).Length.ToString("N0") + " bytes"), "Saved overlay uses current payload size after a stale card selection");

            var identity = preview.GetVisualDescendants().OfType<StackPanel>().Single(panel => AutomationProperties.GetAutomationId(panel) == "ResourceAgentIdentity");

            var previewArea = preview.GetVisualDescendants().OfType<Grid>().Single(grid =>
                AutomationProperties.GetAutomationId(grid) == "ResourcePreviewArea");

            var badge = identity.GetVisualParent()!;
            Check(Math.Abs(badge.TranslatePoint(default, preview)!.Value.Y - previewArea.TranslatePoint(default, preview)!.Value.Y) <= 1,
                "Resource preview starts alongside the agent and size header");
            Check(identity.Children.OfType<Image>().Any(), "Saved resource resolves the real catalog agent artwork");
            var destination = preview.GetVisualDescendants().OfType<Border>().Single(border => AutomationProperties.GetAutomationId(border) == "ResourceSavedDestination");
            Check(destination.Child!.IsHitTestVisible == false && destination.GetVisualDescendants().OfType<Button>().Any() == false
                && destination.GetVisualDescendants().OfType<TextBlock>().Single().Text == "Global",
                "Saved resource shows only its actual library with no switch");
            var resourceDelete = preview.GetVisualDescendants().OfType<Button>().Single(button => AutomationProperties.GetAutomationId(button) == "ResourceDelete");
            Check(resourceDelete.Background is SolidColorBrush deletionFill && deletionFill.Color != Color.Parse("#A62B32"), "Resource delete is quiet before hover");
            var bin = (string)main.GetType().Assembly.GetType("GameStudio.App.StudioIcons")!.GetField("Bin")!.GetRawConstantValue()!;
            Check(resourceDelete.GetVisualDescendants().OfType<Avalonia.Controls.Shapes.Path>()
                .Any(path => path.Data?.ToString() == Geometry.Parse(bin).ToString()),
                "Delete resource uses the shared trash SVG");
            Check(preview.GetVisualDescendants().OfType<Button>().All(button => AutomationProperties.GetAutomationId(button) != "ResourceBackToGame"),
                "Saved-resource preview omits the bottom-left Back action");

            var title = preview.GetVisualDescendants().OfType<TextBlock>()
                .Single(text => AutomationProperties.GetAutomationId(text) == "ResourceNameHeading");

            var divider = preview.GetVisualDescendants().OfType<Border>()
                .Single(border => AutomationProperties.GetAutomationId(border) == "ResourceNameDivider");

            Check(divider.Bounds.Height == 1 && divider.TranslatePoint(default, preview)!.Value.Y
                >= title.TranslatePoint(default, preview)!.Value.Y + title.Bounds.Height
                && divider.TranslatePoint(default, preview)!.Value.Y < destination.TranslatePoint(default, preview)!.Value.Y,
                "The themed horizontal divider sits below the resource name and before Destination");

            var browser = preview.GetVisualDescendants().OfType<Control>().Single(control => control.GetType().Name == "BrowserView");
            Program.Pump((Task)Property(browser, "WhenInitialized"), 30);
            var controller = (CoreWebView2Controller)Program.Field(browser, "_controller");
            ActivateFixture(preview);
            for (var attempt = 0; attempt < 100 && (preview.IsActive == false || Read(controller.CoreWebView2, "!!document.querySelector('iframe')") != "true"); attempt++)
                Program.Pump(Task.Delay(30));
            Check(preview.IsActive, "Preview activation completes before requesting keyboard focus");
            Program.Pump((Task)Call(browser, "FocusResourcePreviewAsync")!);
            Check(Read(controller.CoreWebView2, "document.activeElement.tagName") == "\"IFRAME\"", "Resource preview transfers keyboard focus into its game iframe");
            var rename = Action(preview, "ResourceRename");
            var input = rename.GetVisualDescendants().OfType<TextBox>().Single();
            input.Text = "Uncommitted rename";
            VerifyOverlayLifetime(main, preview, rename, input);
            rename.Close();
            Program.Pump(Task.Delay(100));
            Check(preview.IsVisible && preview.OwnedWindows.Count == 0 && Directory.Exists(saving.Result.Directory),
                "Dismissing rename returns to the same resource without committing");
            rename = Action(preview, "ResourceRename");
            input = rename.GetVisualDescendants().OfType<TextBox>().Single();
            foreach (var invalid in new[] { "../escape", "CON", "Saved fixture" })
            {
                input.Text = invalid;
                Click(rename, "ResourceActionConfirm");
                Check(rename.IsVisible && Directory.Exists(saving.Result.Directory), "Rename dialog rejects unsafe or occupied name: " + invalid);
            }
            input.Text = "Renamed fixture";
            Click(rename, "ResourceActionConfirm");
            Program.Pump(Task.Delay(100));
            preview = Preview("Renamed fixture");
            Check(Directory.Exists(saving.Result.Directory) == false && File.Exists(Path.Combine(root, "Workspace", "resource", "Renamed fixture", "index.html")), "Main window commits rename only after closing preview file handles");
            Check(preview.GetVisualDescendants().OfType<TextBlock>().Any(text => text.Text == "Renamed fixture"), "Renamed resource reopens with its updated title");
            using (var image = new RenderTargetBitmap(new PixelSize((int)preview.ClientSize.Width, (int)preview.ClientSize.Height)))
            {
                image.Render(preview);
                image.Save(Path.Combine(AppContext.BaseDirectory, "saved-resource-management.png"));
            }
            var delete = Action(preview, "ResourceDelete");
            Check(delete.GetVisualDescendants().OfType<Button>().Single(button => AutomationProperties.GetAutomationId(button) == "ResourceActionConfirm").Background
                is SolidColorBrush confirmationFill && confirmationFill.Color == Color.Parse("#A62B32"), "Permanent resource deletion confirmation uses danger red");
            Check(delete.GetVisualDescendants().OfType<Button>().Single(button => AutomationProperties.GetAutomationId(button) == "ResourceActionCancel").IsDefault, "Delete confirmation defaults to Back");
            Click(delete, "ResourceActionCancel");
            Check(File.Exists(Path.Combine(root, "Workspace", "resource", "Renamed fixture", "index.html")), "Declining deletion leaves the resource unchanged");
            delete = Action(preview, "ResourceDelete");
            Click(delete, "ResourceActionConfirm");
            Program.Pump(opening, 30);
            Check(Directory.Exists(Path.Combine(root, "Workspace", "resource", "Renamed fixture")) == false, "Confirmed deletion removes the saved resource and closes its view");
        }

        [DllImport("user32.dll")]
        private static extern IntPtr SetActiveWindow(IntPtr window);

        internal static void ActivateFixture(Window window)
        {
            // Activate on the test UI thread without taking the desktop foreground from the user.
            if (window.IsActive == false)
                SetActiveWindow(window.TryGetPlatformHandle()!.Handle);

            for (var attempt = 0; attempt < 100 && window.IsActive == false; attempt++)
                Program.Pump(Task.Delay(30));

            Check(window.IsActive, "Fixture window is active before checking focus or popups");
        }

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool IsWindowVisible(IntPtr window);

        private static void VerifyOverlayLifetime(Window main, Window preview, Window rename, TextBox input)
        {
            var previewHandle = preview.TryGetPlatformHandle()!.Handle;
            var renameHandle = rename.TryGetPlatformHandle()!.Handle;
            var other = new Window { Width = 300, Height = 150, Title = "Focus test" };

            try
            {
                other.Show();
                ActivateFixture(other);
                WaitFor(() => other.IsActive && rename.IsActive == false, "Switching away leaves focus with the other window");
                var previous = main.WindowState;
                main.WindowState = WindowState.Minimized;
                WaitFor(() => main.WindowState == WindowState.Minimized && !IsWindowVisible(previewHandle)
                    && !IsWindowVisible(renameHandle), "Minimising Studio hides the preview and its nested resource action");
                main.WindowState = previous;
                WaitFor(() => IsWindowVisible(previewHandle) && IsWindowVisible(renameHandle)
                    && preview.Position == main.PointToScreen(default) && rename.Position == preview.PointToScreen(default),
                    "Restoring Studio brings both overlays back on the same owner");
                ActivateFixture(rename);
                WaitFor(() => rename.IsActive && input.Text == "Uncommitted rename",
                    "Returning to Studio preserves the active rename draft");
            }
            finally
            {
                other.Close();
            }

            static void WaitFor(Func<bool> condition, string description)
            {
                for (var attempt = 0; attempt < 100 && condition() == false; attempt++)
                    Program.Pump(Task.Delay(30));

                Check(condition(), description);
            }
        }

        private static void VerifyMinimumLayout(Window main)
        {
            Check(main.MinWidth == 1280 && main.MinHeight == 900, "Main window enforces the new 1280 by 900 minimum");
            main.Width = main.MinWidth;
            main.Height = main.MinHeight;
            var project = Program.Field(main, "_activeProject");
            for (var dock = 0; dock < 2; dock++)
            {
                main.UpdateLayout();
                Program.Pump(Task.Delay(150));
                var providers = Program.Field(main, "_providers");
                var pages = (Control)Program.Field(providers, "_pages");
                var workspace = (Control)Property(project, "Workspace");
                var panels = (Control)Property(project, "Panels");
                var game = (Control)Property(project, "GameFrame");
                foreach (var area in new[] { pages, workspace, panels, game })
                {
                    var bottom = area.TranslatePoint(new Point(area.Bounds.Width, area.Bounds.Height), main)!.Value;
                    Check(bottom.Y <= main.ClientSize.Height + 1 && bottom.X <= main.ClientSize.Width + 1,
                        "Major view fits within the minimum window: " + area.GetType().Name + " dock " + dock);
                }
                Check(pages.Bounds.Height >= 220 && game.Bounds.Height >= 220 && workspace.Bounds.Height >= 190,
                    "Provider, game and prompt retain usable heights with fifteen agents in dock " + dock);
                using var image = new RenderTargetBitmap(new PixelSize((int)main.ClientSize.Width, (int)main.ClientSize.Height));
                image.Render(main);
                image.Save(Path.Combine(AppContext.BaseDirectory, "minimum-window-" + dock + ".png"));
                var toggle = panels.GetVisualDescendants().OfType<Button>().Single(button => AutomationProperties.GetAutomationId(button) == "ProjectPanelsDock");
                toggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            }
        }

        private static void VerifyCloseWarning(Window main, string label, bool failCloseWarning = false)
        {
            var handle = main.TryGetPlatformHandle()!.Handle;
            main.WindowState = WindowState.Minimized;
            Program.Pump(Task.Delay(50));
            PostMessage(handle, 0x0112, new IntPtr(0xF060), IntPtr.Zero);
            for (var attempt = 0; attempt < 100 && main.OwnedWindows.Any(window => AutomationProperties.GetAutomationId(window) == "ApplicationCloseDialog") == false; attempt++)
                Program.Pump(Task.Delay(20));
            var dialog = main.OwnedWindows.Single(window => AutomationProperties.GetAutomationId(window) == "ApplicationCloseDialog");
            Program.Pump(Task.Delay(60));
            Check(main.WindowState != WindowState.Minimized && dialog.Owner == main && dialog.ShowInTaskbar == false,
                label + " restores Studio and uses one owned close confirmation");
            var dialogHandle = dialog.TryGetPlatformHandle()!.Handle;
            var cursor = handle;
            var above = false;
            for (var attempt = 0; attempt < 1000 && cursor != IntPtr.Zero; attempt++)
            {
                cursor = GetWindow(cursor, 3);
                above |= cursor == dialogHandle;
            }
            Check(above, "Taskbar close confirmation is above Studio in the native Windows Z order");
            Check(dialog.GetVisualDescendants().OfType<TextBlock>().Any(text => text.Text?.Contains("unsaved resources", StringComparison.Ordinal) == true
                && text.Text.Contains("discard", StringComparison.Ordinal)),
                label + " explicitly warns that unsaved resources will be discarded");
            main.Close();
            Program.Pump(Task.Delay(40));
            Check(main.OwnedWindows.Count() == 1, "Repeated close raises the existing confirmation without creating another");
            if (failCloseWarning)
                throw new InvalidOperationException("Intentional close-warning fixture failure.");
            var no = dialog.GetVisualDescendants().OfType<Button>().Single(button => Avalonia.Automation.AutomationProperties.GetName(button) == "Keep open");
            Check(no.IsDefault, "Close confirmation defaults to keeping pending work open");
            no.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Program.Pump(Task.Delay(60));
        }

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool PostMessage(IntPtr window, uint message, IntPtr first, IntPtr second);

        [DllImport("user32.dll")]
        private static extern IntPtr GetWindow(IntPtr window, uint command);

        private static string Read(CoreWebView2 core, string expression)
        {
            var task = core.ExecuteScriptAsync(expression);
            Program.Pump(task);

            return task.Result;
        }

        private static object Property(object owner, string name)
            => owner.GetType().GetProperty(name)!.GetValue(owner)!;

        private static object? Call(object owner, string method, params object?[] arguments)
            => owner.GetType().GetMethod(method, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(owner, arguments);

        private static void Check(bool value, string message)
        {
            if (value == false)
                throw new InvalidOperationException(message);
            Console.WriteLine("PASS " + message);
        }
    }
}

