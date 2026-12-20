using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using GameStudio.App;
using GameStudio.Core.Response;
using GameStudio.Engine;
using static GameStudio.Gallery.ControlExamples;

namespace GameStudio.Gallery
{
    /// <summary>Uses real saved files and private captures to exercise resource card actions.</summary>
    internal static class ResourceExamples
    {
        internal static async Task WriteAsync(string directory, string file, string text)
        {
            var path = Path.Combine(directory, file);
            var samples = Path.Combine(AppContext.BaseDirectory, "Samples");
            switch (file)
            {
                case "jump.wav":
                case "walk.webm":
                case "island.png":
                case "ship.glb":
                case "three.html":
                    File.Copy(Path.Combine(samples, file), path);
                    break;
                case "Scenery.zip":
                    using (var archive = ZipFile.Open(path, ZipArchiveMode.Create))
                        archive.CreateEntryFromFile(Path.Combine(samples, "island.png"), "island.png");
                    break;
                case "Level map.json":
                    await File.WriteAllTextAsync(path, """{"scene":"Harbour","lights":[{"x":18,"y":4,"radius":12}]}""");
                    break;
                case "lights.js":
                    await File.WriteAllTextAsync(path, "export function glow(tide) {\n    return 0.6 + 0.25 * Math.sin(tide);\n}");
                    break;
                case "Lantern.svg":
                    await File.WriteAllTextAsync(path, """
                        <svg xmlns="http://www.w3.org/2000/svg" width="440" height="320" viewBox="0 0 440 320">
                        <rect width="440" height="320" fill="#14253c"/>
                        <circle cx="220" cy="160" r="120" fill="#f9bd62" opacity=".12"/>
                        <path d="M200 88V65a20 20 0 0 1 40 0v23" fill="none" stroke="#90cfd1" stroke-width="9"/>
                        <rect x="172" y="116" width="96" height="110" rx="12" fill="#ffdc8f"/>
                        <path d="M155 125l40-41h50l40 41zM165 222h110v20H165z" fill="#54acae"/>
                        <path d="M220 211q-39-8-8-51l5 15 12-34q37 56-9 70" fill="#ff924b"/>
                        </svg>
                        """);
                    break;
                default:
                    await File.WriteAllTextAsync(path, text);
                    break;
            }
        }

        internal static void Register(Action<string, string, Func<Window, Task>> add)
        {
            ArgumentNullException.ThrowIfNull(add);
            foreach (var file in ResourceFrames.Files)
                add("Saved · " + file, nameof(ResourcePreviewView), owner => WithFrameAsync(owner, SavedAsync(owner, Sample(file)), file));

            add("Game · protected starting point", nameof(ResourcePreviewView), owner => WithFrameAsync(owner, SavedAsync(owner, StartingPoint()), "three.html"));
            add("Global · multiple files", nameof(ResourcePreviewView), MultiFileAsync);
            add("Choose starting point", nameof(ResourcePreviewView), owner => WithFrameAsync(owner, ResourcePreviewView.SelectStartingPointAsync(owner, Sample("three.html")), "three.html"));
            add("Saved text · unsaved edits", nameof(ResourceTextEditorView), owner => EditAsync(owner, false));
            add("Markdown · unsaved edits", nameof(ResourceMarkdownView), owner => EditAsync(owner, true));
            add("Incoming · global only", nameof(ResourcePreviewView), owner => IncomingAsync(owner, "", "scene.txt"));
            add("Incoming · markdown", nameof(ResourcePreviewView), owner => IncomingAsync(owner, Games[0], "scene.md"));
            add("Incoming · image", nameof(ResourcePreviewView), owner => IncomingAsync(owner, Games[0], "island.png"));
            add("Rename · duplicate name", nameof(ResourceActionDialog), owner => RenameAsync(owner, "Lighting plan"));
            add("Rename · empty name", nameof(ResourceActionDialog), owner => RenameAsync(owner, ""));
        }

        internal static ResourceBundleDto Sample(string name)
            => Resources.Single(item => item.Files[0].Name == name);

        private static ResourceBundleDto StartingPoint()
        {
            var sample = Sample("three.html");

            return Fixture<ResourceBundleDto>(sample.Id, "Three in a row", "A small prototype for two players.", sample.Agent,
                sample.CreatedAt, sample.Directory, "Game", sample.Files, true);
        }

        private static readonly Lazy<Task<ResourceBundleDto>> Kit = new(CreateKitAsync);

        private static async Task MultiFileAsync(Window owner)
        {
            var saved = await Kit.Value;
            await WithFrameAsync(owner, SavedAsync(owner, saved), "three.html");
        }

        private static async Task<ResourceBundleDto> CreateKitAsync()
        {
            var id = "resource-" + Guid.NewGuid().ToString("N");
            var directory = await Library.CreateStagingAsync(id, default);
            var files = new[] { "three.html", "island.png", "lights.js" };
            foreach (var file in files)
                File.Copy(Sample(file).Files[0].Path, Path.Combine(directory, file));

            var reply = Fixture<ResourceReplyDto>("Prototype kit", "Game, sprite and lighting script.",
                files.Select(file => Fixture<ResourcePayloadFileDto>(file, null, null)));

            var staged = await Library.CompleteAsync(id, reply, Agents[0].Name, default);
            var saved = await Library.SaveAsync(staged, "Prototype kit", null, default);
            await Library.DiscardAsync(id);

            return saved;
        }

        private static async Task WithFrameAsync(Window owner, Task open, string file)
        {
            if (Program.Headless == false)
            {
                await open;

                return;
            }

            var area = await FindAsync<Grid>(owner, open, "ResourcePreviewArea");
            area.Classes.Add("gallery-media");
            while (open.IsCompleted == false && area.Children.OfType<BrowserView>().Any(browser => browser.IsVisible) == false)
                await Task.Delay(10);

            if (open.IsCompleted == false)
            {
                foreach (var progress in area.Children.OfType<ResourcePreviewProgressView>())
                    progress.Hide();

                using var frame = ResourceFrames.Read(file);
                area.Children.Add(new Image { Source = frame, Stretch = Avalonia.Media.Stretch.Uniform });
                await open;
            }
        }

        internal static async Task WaitForFrameAsync(Window owner, Task dialog)
        {
            var area = owner.OwnedWindows.SelectMany(window => window.GetVisualDescendants()).OfType<Grid>()
                .FirstOrDefault(grid => grid.Classes.Contains("gallery-media"));

            if (area == null)
                return;

            for (var attempt = 0; attempt < 60 && dialog.IsCompleted == false; attempt++)
            {
                if (area.Children.OfType<Image>().Any(image => image.Source != null && image.Bounds.Width > 0))
                {
                    await PreviewCache.SettleAsync(2);

                    return;
                }

                await PreviewCache.SettleAsync(1);
            }

            if (dialog.IsFaulted)
                await dialog;
            throw new InvalidOperationException("The resource preview frame did not appear.");
        }

        private static Task SavedAsync(Window owner, ResourceBundleDto item)
            => ResourcePreviewView.ShowSavedAsync(owner, item, Agents[0], Resources.Select(x => x.Name).ToArray(),
                item.Scope == "Global", Library);

        private static async Task IncomingAsync(Window owner, string game, string file)
        {
            await using var capture = new ResourceCaptureSession(Library, game, Agents[0].Name);
            var directory = await capture.CreateStagingAsync();
            await WriteAsync(directory, file, file.EndsWith(".md", StringComparison.Ordinal)
                ? "# Harbour\n\n" + Brief
                : Story);

            await capture.CompleteAsync(file, Path.GetFileNameWithoutExtension(file));

            var open = ResourcePreviewView.ShowCaptureAsync(owner, capture, Agents[0]);
            if (capture.OriginalText == null)
                await WithFrameAsync(owner, open, file);
            else
                await open;
        }

        private static async Task EditAsync(Window owner, bool markdown)
        {
            var open = SavedAsync(owner, Resources[markdown
                ? 1
                : 0]);

            var editor = await FindAsync<TextBox>(owner, open, "ResourceTextEditor");

            if (markdown)
                Click(await FindAsync<Button>(owner, open, "ResourceEditMode"));
            editor.Text = "The lantern is lit.\n\n" + editor.Text;
            await open;
        }

        private static async Task RenameAsync(Window owner, string name)
        {
            var open = ResourceActionDialog.ShowOwnedAsync(owner, ResourcePreviewOutcomeEnum.RenameRequested, "Harbour story", new[] { "Lighting plan" });
            var input = await FindAsync<TextBox>(owner, open, "ResourceRenameInput");
            input.Text = name;
            Click(await FindAsync<Button>(owner, open, "ResourceActionConfirm"));
            await open;
        }

        private static void Click(Button button)
            => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

        private static async Task<T> FindAsync<T>(Window owner, Task open, string id) where T : Control
        {
            for (var attempt = 0; attempt < 120 && open.IsCompleted == false; attempt++)
            {
                var element = owner.OwnedWindows.SelectMany(window => window.GetVisualDescendants()).OfType<T>()
                    .FirstOrDefault(control => AutomationProperties.GetAutomationId(control) == id);

                if (element != null)
                    return element;

                await Task.Delay(20);
            }

            if (open.IsCompleted)
                await open;
            throw new InvalidOperationException("Could not prepare " + id);
        }
    }
}
